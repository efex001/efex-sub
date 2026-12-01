// SPDX-License-Identifier: LicenseRef-AGPL-3.0-only-OpenSSL
// Efex Sub: oyun görüntüsünün altyazı bölgesini okur (cihaz içinde, ML Kit),
// sunucudan Türkçesini alır ve oyunun üstünde gösterir.

package com.metallic.chiaki.efex

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Rect
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import android.util.LruCache
import android.view.PixelCopy
import android.view.SurfaceView
import android.view.View
import android.widget.TextView
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.text.Text
import com.google.mlkit.vision.text.TextRecognition
import com.google.mlkit.vision.text.latin.TextRecognizerOptions
import java.util.concurrent.Executors
import kotlin.math.max
import kotlin.math.min

class SubtitleEngine(
	context: Context,
	/** O an görüntüyü gösteren SurfaceView (normal ya da GL) */
	private val streamView: () -> SurfaceView?,
	/** Türkçe altyazının yazıldığı kutu */
	private val subtitleView: TextView,
	/** Kısa uyarılar ("çeviri hakkı doldu") */
	private val noticeView: TextView,
	/** Okuma durumunu gösteren küçük satır (ayarlardan açılıp kapanır) */
	private val debugView: TextView?
)
{
	companion object
	{
		private const val TAG = "EfexSub"
		private const val INTERVAL_MS = 350L
		private const val MAX_BITMAP_WIDTH = 1280
		private const val SAME_TEXT_RATIO = 0.82
		private const val NOTICE_COOLDOWN_MS = 60_000L
		/** Otomatik bulma sırasında okunan alan */
		private const val SCAN_LEFT = 0.04f
		private const val SCAN_TOP = 0.45f
		private const val SCAN_BOTTOM = 0.99f
		private const val RETRY_MS = 2500L
	}

	private val appContext = context.applicationContext
	private val main = Handler(Looper.getMainLooper())
	private val copyThread = HandlerThread("EfexSubCopy").apply { start() }
	private val copyHandler = Handler(copyThread.looper)
	private val ocrExecutor = Executors.newSingleThreadExecutor()
	private val netExecutor = Executors.newSingleThreadExecutor()
	private val recognizer = TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS)
	private val cache = LruCache<String, String>(800)

	/** Ayarlar paneli değiştikçe güncellenir */
	@Volatile var settings: EfexSettings = EfexSettings.load(context)
		set(value)
		{
			field = value
			if(!value.enabled)
				main.post { hideSubtitle() }
			if(!value.showStatus)
				main.post { debugView?.visibility = View.GONE }
		}

	/** Otomatik bulma bölgeyi ayarlayınca çağrılır (ayarı kaydedip çerçeveyi güncellemek için) */
	@Volatile var onRegionFound: ((EfexSettings) -> Unit)? = null

	/** Otomatik bulma: altyazı adayı kutular (görüntü oranı olarak: sol, üst, sağ, alt) */
	private val candidates = ArrayDeque<FloatArray>()

	/** Son gösterilen replikler (hatalı çeviri bildirmek için), en yenisi başta */
	private val recentLines = ArrayDeque<RecentLine>()

	fun recent(): List<RecentLine> = synchronized(recentLines) { recentLines.toList() }

	/** Türkçe dublaj (beta); null ya da kapalıysa sadece altyazı */
	@Volatile var dubbing: DubbingEngine? = null

	@Volatile private var running = false
	@Volatile private var busy = false
	/** Zayıf TV'lerde okuma yavaşsa aralık açılır ki görüntü takılmasın (350–900 ms) */
	@Volatile private var intervalMs = INTERVAL_MS
	private var bitmap: Bitmap? = null

	// Okuma durumu (sadece ocrExecutor'da değişir)
	private var lastSeenKey: String? = null
	private var lastSeenText: String? = null
	private var stableCount = 0
	private var emptyCount = 0
	@Volatile private var currentKey: String? = null
	private var lastNoticeAt = 0L
	private var copyFailures = 0
	/** Ağ hatasıyla çevrilemeyen replik ve yeniden denenebileceği an */
	@Volatile private var failedKey: String? = null
	@Volatile private var retryAt = 0L

	fun start()
	{
		if(running)
			return
		running = true
		copyHandler.post(tick)
	}

	fun stop()
	{
		running = false
		copyHandler.removeCallbacks(tick)
		main.post { hideSubtitle() }
	}

	fun release()
	{
		stop()
		copyThread.quitSafely()
		ocrExecutor.shutdown()
		netExecutor.shutdown()
		recognizer.close()
	}

	private val tick = object : Runnable
	{
		override fun run()
		{
			if(!running)
				return
			if(!busy && (settings.enabled || dubbing?.enabled == true))
				capture()
			copyHandler.postDelayed(this, intervalMs)
		}
	}

	private fun capture()
	{
		val view = streamView() ?: return
		val surface = view.holder.surface
		if(surface == null || !surface.isValid || view.visibility != View.VISIBLE)
			return
		val frame = view.holder.surfaceFrame
		if(frame.width() <= 0 || frame.height() <= 0)
			return
		val st = settings
		// Otomatik bulma sürerken ekranın alt yarısının tamamı okunur
		val area = if(st.scanning) floatArrayOf(SCAN_LEFT, SCAN_TOP, 1f - SCAN_LEFT, SCAN_BOTTOM)
			else floatArrayOf(st.regionLeft, st.regionTop, st.regionRight, st.regionBottom)
		val src = Rect(
			(frame.width() * area[0]).toInt(),
			(frame.height() * area[1]).toInt(),
			(frame.width() * area[2]).toInt(),
			(frame.height() * area[3]).toInt())
		if(src.width() < 16 || src.height() < 16)
			return
		val scale = min(1f, MAX_BITMAP_WIDTH.toFloat() / src.width())
		val w = max(1, (src.width() * scale).toInt())
		val h = max(1, (src.height() * scale).toInt())
		val bmp = bitmap?.takeIf { it.width == w && it.height == h }
			?: Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888).also { bitmap = it }

		busy = true
		val started = SystemClock.elapsedRealtime()
		try
		{
			PixelCopy.request(view, src, bmp, { result ->
				if(result == PixelCopy.SUCCESS)
				{
					copyFailures = 0
					recognize(bmp, started, area.takeIf { st.scanning })
				}
				else
				{
					copyFailures++
					busy = false
					if(copyFailures == 10)
						debug("Görüntü okunamıyor (PixelCopy $result)")
				}
			}, copyHandler)
		}
		catch(e: Exception)
		{
			busy = false
			Log.w(TAG, "PixelCopy failed", e)
		}
	}

	private fun recognize(bmp: Bitmap, started: Long, scanArea: FloatArray?)
	{
		val image = InputImage.fromBitmap(bmp, 0)
		recognizer.process(image)
			.addOnSuccessListener(ocrExecutor) { text ->
				try
				{
					val ms = SystemClock.elapsedRealtime() - started
					intervalMs = (intervalMs * 0.8 + (ms * 1.5).coerceIn(INTERVAL_MS.toDouble(), 900.0) * 0.2).toLong()
					val found = if(scanArea != null) scanSubtitle(text, bmp, scanArea) else extractSubtitle(text, bmp.width)
					handleText(found, ms)
				}
				finally
				{
					busy = false
				}
			}
			.addOnFailureListener(ocrExecutor) { e ->
				busy = false
				Log.w(TAG, "OCR failed", e)
			}
	}

	/** Ortadaki satırları (altyazı) alır, kenardaki HUD yazılarını atar. */
	private fun extractSubtitle(text: Text, width: Int): String
	{
		val lines = text.textBlocks.flatMap { it.lines }.filter { line ->
			val box = line.boundingBox ?: return@filter false
			val cx = box.centerX().toFloat() / width
			cx in 0.15f..0.85f && line.text.count { it.isLetter() } >= 2
		}.sortedBy { it.boundingBox?.top ?: 0 }
		return lines.joinToString(" ") { it.text.trim() }.replace(Regex("\\s+"), " ").trim()
	}

	/**
	 * Otomatik bulma: alt yarıdaki ortalanmış, cümle gibi görünen en alttaki satır grubunu altyazı sayar.
	 * Aynı yerde birkaç kez görülünce okuma bölgesini oraya göre ayarlar ve kaydeder.
	 */
	private fun scanSubtitle(text: Text, bmp: Bitmap, area: FloatArray): String
	{
		val w = bmp.width.toFloat()
		val h = bmp.height.toFloat()
		// Ortalanmış satırlar (kısa replikler de: "Get in." çevrilsin)
		val lines = text.textBlocks.flatMap { it.lines }.filter { line ->
			val box = line.boundingBox ?: return@filter false
			box.centerX() / w in 0.3f..0.7f && line.text.count { it.isLetter() } >= 2
		}
		if(lines.isEmpty())
			return ""
		// En alttaki satırdan yukarı doğru, aralarında boşluk olmayan satırlar aynı altyazıdır
		val sorted = lines.sortedByDescending { it.boundingBox!!.bottom }
		val group = mutableListOf(sorted.first())
		for(line in sorted.drop(1))
		{
			val top = group.last().boundingBox!!
			val b = line.boundingBox!!
			if(top.top - b.bottom < top.height() * 1.2f) group.add(line) else break
		}
		val boxes = group.map { it.boundingBox!! }
		val fx = { x: Float -> area[0] + x / w * (area[2] - area[0]) }
		val fy = { y: Float -> area[1] + y / h * (area[3] - area[1]) }
		val box = floatArrayOf(fx(boxes.minOf { it.left }.toFloat()), fy(boxes.minOf { it.top }.toFloat()),
			fx(boxes.maxOf { it.right }.toFloat()), fy(boxes.maxOf { it.bottom }.toFloat()))
		// Yer bulmak için sadece cümle gibi görünen gruplar sayılır (en az 3 kelime, 10 harf)
		val groupText = group.joinToString(" ") { it.text }
		val words = groupText.trim().split(Regex("\\s+")).count { it.count(Char::isLetter) >= 2 }
		if(words >= 3 && groupText.count { it.isLetter() } >= 10)
			observeCandidate(box, boxes.maxOf { it.height() } / h * (area[3] - area[1]))
		return group.sortedBy { it.boundingBox!!.top }.joinToString(" ") { it.text.trim() }.replace(Regex("\\s+"), " ").trim()
	}

	private fun observeCandidate(box: FloatArray, lineHeight: Float)
	{
		candidates.addLast(box)
		while(candidates.size > 6)
			candidates.removeFirst()
		// Son görülenlerin çoğu aynı yerdeyse (alt kenar ±%4) altyazı orası
		val same = candidates.filter { kotlin.math.abs(it[3] - box[3]) < 0.04f }
		if(same.size < 3)
			return
		val st = settings.copy()
		val top = same.minOf { it[1] }
		val bottom = same.maxOf { it[3] }
		val half = max(same.maxOf { maxOf(0.5f - it[0], it[2] - 0.5f) } + 0.06f, 0.32f)
		// İki satırlık altyazıya yer kalsın
		st.regionBottom = (bottom + lineHeight * 0.8f + 0.02f).coerceAtMost(1f)
		st.regionTop = (minOf(top, st.regionBottom - lineHeight * 2.8f) - 0.03f).coerceIn(0.3f, st.regionBottom - 0.08f)
		st.regionWidth = (half * 2f).coerceIn(0.6f, 1f)
		st.regionLocked = true
		st.sanitize()
		candidates.clear()
		settings = st
		st.save(appContext)
		main.post {
			onRegionFound?.invoke(st.copy())
			showNotice("Altyazının yeri bulundu, okuma çerçevesi ayarlandı")
		}
	}

	private fun keyOf(s: String) = s.lowercase().filter { it.isLetterOrDigit() || it == ' ' }.replace(Regex(" +"), " ").trim()

	private fun handleText(raw: String, ms: Long)
	{
		val letters = raw.count { it.isLetter() }
		if(letters < 4)
		{
			emptyCount++
			stableCount = 0
			lastSeenKey = null
			if(emptyCount >= 2 && currentKey != null)
			{
				currentKey = null
				main.post { hideSubtitle() }
			}
			debug("OCR ${ms}ms · altyazı yok")
			return
		}
		emptyCount = 0
		val key = keyOf(raw)
		val prev = lastSeenKey
		if(prev != null && similar(prev, key))
		{
			stableCount++
			// Okumalar arasından en uzun olanı (genelde en eksiksiz) tut
			if(raw.length > (lastSeenText?.length ?: 0))
				lastSeenText = raw
		}
		else
		{
			stableCount = 1
			lastSeenText = raw
		}
		lastSeenKey = key
		debug("OCR ${ms}ms · ${raw.take(80)}")

		val cur = currentKey
		val waitRetry = failedKey?.let { similar(it, key) } == true && SystemClock.elapsedRealtime() < retryAt
		if(stableCount >= 2 && !waitRetry && (cur == null || !similar(cur, key)))
		{
			currentKey = key
			val text = lastSeenText ?: raw
			// Dublaj açıksa konuşanın sesini tam şimdi ölç (İngilizce replik şu an konuşuluyor)
			val sample = dubbing?.takeIf { it.enabled }?.sampleVoice()
			// "Lucia: …" → ad ayrı tutulur, sadece replik çevrilir
			translate(key, SpeakerName.split(text), sample)
		}
	}

	private fun deliver(key: String, tr: String, speaker: SpeakerName.Split, sample: VoiceSample?)
	{
		main.post {
			if(currentKey != key)
				return@post
			synchronized(recentLines) {
				if(recentLines.firstOrNull()?.source != speaker.line)
					recentLines.addFirst(RecentLine(speaker.line, tr))
				while(recentLines.size > 5)
					recentLines.removeLast()
			}
			if(settings.enabled)
				showSubtitle(withName(speaker.name, tr))
			dubbing?.speak(tr, sample, speaker.name, speaker.generic)
		}
	}

	/** Konuşanın adı turuncu ve kalın, sonra Türkçe replik */
	private fun withName(name: String?, tr: String): CharSequence
	{
		if(name == null)
			return tr
		val s = android.text.SpannableString("$name: $tr")
		val end = name.length + 1
		s.setSpan(android.text.style.ForegroundColorSpan(android.graphics.Color.parseColor("#FFB020")), 0, end, android.text.Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
		s.setSpan(android.text.style.StyleSpan(android.graphics.Typeface.BOLD), 0, end, android.text.Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
		return s
	}

	private fun translate(key: String, speaker: SpeakerName.Split, sample: VoiceSample?)
	{
		val lineKey = keyOf(speaker.line)
		cache.get(lineKey)?.let { tr ->
			deliver(key, tr, speaker, sample)
			return
		}
		netExecutor.execute {
			val r = EfexClient.translate(appContext, listOf(speaker.line))
			val result = r.value
			if(result == null)
			{
				debug("Çeviri hatası: ${r.error}")
				// Kod kapatıldı/silindi ya da başka cihaza geçti: kullanıcıya söyle
				val err = r.error ?: ""
				if(err.contains("kapatılmış") || err.contains("geçersiz") || err.contains("başka bir cihaz") || err.contains("Çok fazla"))
				{
					val now = SystemClock.elapsedRealtime()
					if(now - lastNoticeAt > NOTICE_COOLDOWN_MS)
					{
						lastNoticeAt = now
						main.post { showNotice("Efex Sub: $err") }
					}
				}
				else
				{
					// Anlık ağ kopması: eski replik ekranda yanlış kalmasın, bu replik birazdan yeniden denensin
					failedKey = key
					retryAt = SystemClock.elapsedRealtime() + RETRY_MS
					main.post {
						if(currentKey == key)
						{
							currentKey = null
							hideSubtitle()
						}
					}
				}
				return@execute
			}
			val tr = result.translations.firstOrNull()
			if(tr != null)
			{
				cache.put(lineKey, tr)
				failedKey = null
				deliver(key, tr, speaker, sample)
			}
			else
			{
				val now = SystemClock.elapsedRealtime()
				if(now - lastNoticeAt > NOTICE_COOLDOWN_MS)
				{
					lastNoticeAt = now
					val msg = when(result.reason)
					{
						"daily_limit" -> "Bugünkü çeviri hakkın doldu"
						else -> result.message ?: "Çeviri şu an yapılamıyor"
					}
					main.post { showNotice(msg) }
				}
			}
		}
	}

	private fun similar(a: String, b: String): Boolean
	{
		if(a == b) return true
		val longer = max(a.length, b.length)
		if(longer == 0) return true
		if(min(a.length, b.length).toDouble() / longer < SAME_TEXT_RATIO - 0.2) return false
		return 1.0 - levenshtein(a, b).toDouble() / longer >= SAME_TEXT_RATIO
	}

	private fun levenshtein(a: String, b: String): Int
	{
		var prev = IntArray(b.length + 1) { it }
		var cur = IntArray(b.length + 1)
		for(i in 1..a.length)
		{
			cur[0] = i
			for(j in 1..b.length)
			{
				val cost = if(a[i - 1] == b[j - 1]) 0 else 1
				cur[j] = min(min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost)
			}
			val t = prev; prev = cur; cur = t
		}
		return prev[b.length]
	}

	// ---- arayüz (ana iş parçacığı)

	private fun showSubtitle(text: CharSequence)
	{
		subtitleView.text = text
		if(subtitleView.visibility != View.VISIBLE)
		{
			subtitleView.alpha = 0f
			subtitleView.visibility = View.VISIBLE
			subtitleView.animate().alpha(1f).setDuration(120).start()
		}
	}

	private fun hideSubtitle()
	{
		subtitleView.animate().cancel()
		subtitleView.visibility = View.GONE
	}

	private fun showNotice(text: String)
	{
		noticeView.text = text
		noticeView.visibility = View.VISIBLE
		noticeView.alpha = 1f
		noticeView.animate().alpha(0f).setStartDelay(4000).setDuration(600)
			.withEndAction { noticeView.visibility = View.GONE }.start()
	}

	private fun debug(text: String)
	{
		val v = debugView ?: return
		if(!settings.showStatus)
			return
		main.post {
			v.visibility = View.VISIBLE
			v.text = "Efex Sub · $text"
		}
	}
}

/** Ekranda gösterilmiş bir replik: oyundaki İngilizce ve Türkçesi */
class RecentLine(val source: String, val target: String)
