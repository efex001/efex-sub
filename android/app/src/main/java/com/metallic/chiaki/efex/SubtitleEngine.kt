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
		private const val INTERVAL_MS = 150L
		private const val MAX_BITMAP_WIDTH = 1280
		private const val NOTICE_COOLDOWN_MS = 60_000L
		/** Otomatik bulma sırasında okunan alan */
		private const val SCAN_LEFT = 0.04f
		private const val SCAN_TOP = 0.45f
		private const val SCAN_BOTTOM = 0.99f
		private const val RETRY_MS = 2500L
		/** Lucia/Jason bu kadar süre önce konuştuysa karşısındaki kalabalık da seslendirilir (sohbet) */
		private const val CONVERSATION_MS = 15_000L

		/**
		 * Altyazı dışını siler: sadece parlak beyaz (yazı) ve parlak renkli (konuşan adı) pikseller siyah, gerisi beyaz.
		 * Arkadaki oyun görüntüsü yüzünden oluşan çöp harfleri büyük ölçüde keser.
		 */
		private var pixels = IntArray(0)

		fun binarize(src: Bitmap, dst: Bitmap)
		{
			val w = src.width
			val h = src.height
			if(pixels.size < w * h)
				pixels = IntArray(w * h)
			val px = pixels
			// Tek seferde okuyup yazmak satır satırdan çok daha hızlı (zayıf TV işlemcileri için)
			src.getPixels(px, 0, w, 0, 0, w, h)
			for(i in 0 until w * h)
			{
				val c = px[i]
				val r = (c shr 16) and 0xff
				val g = (c shr 8) and 0xff
				val b = c and 0xff
				val mx = if(r > g) (if(r > b) r else b) else (if(g > b) g else b)
				val mn = if(r < g) (if(r < b) r else b) else (if(g < b) g else b)
				px[i] = if(mn >= 170 || (mx >= 150 && mx - mn >= 70)) -0x1000000 else -0x1
			}
			dst.setPixels(px, 0, w, 0, 0, w, h)
		}

		/** Okuma sırası: aynı satırdaki parçalar (renkli ad + yazı) soldan sağa, satırlar yukarıdan aşağı */
		fun readingOrder(lines: List<Text.Line>): List<Text.Line>
		{
			val rows = ArrayList<ArrayList<Text.Line>>()
			for(l in lines.sortedBy { it.boundingBox!!.exactCenterY() })
			{
				val b = l.boundingBox!!
				val row = rows.lastOrNull()
				if(row != null && kotlin.math.abs(row.map { it.boundingBox!!.exactCenterY() }.average() - b.exactCenterY()) <
					max(b.height(), row.maxOf { it.boundingBox!!.height() }) * 0.6)
					row.add(l)
				else
					rows.add(arrayListOf(l))
			}
			return rows.flatMap { r -> r.sortedBy { it.boundingBox!!.left } }
		}
	}

	private val appContext = context.applicationContext
	private val main = Handler(Looper.getMainLooper())
	private val copyThread = HandlerThread("EfexSubCopy").apply { start() }
	private val copyHandler = Handler(copyThread.looper)
	private val ocrExecutor = Executors.newSingleThreadExecutor()
	// İki çeviri aynı anda gidebilsin: biri yavaş kalırsa sıradaki replik onu beklemesin
	private val netExecutor = Executors.newFixedThreadPool(2)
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
	private var cleanBitmap: Bitmap? = null
	@Volatile private var lastMainSpeakerAt = -CONVERSATION_MS
	private var emptyCleanReads = 0
	private var rawHitAt = -100_000L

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
		// Önce arka planı silinmiş görüntüyle oku (daha temiz), bir şey çıkmazsa ham görüntüyle
		val clean = cleanBitmap?.takeIf { it.width == bmp.width && it.height == bmp.height }
			?: Bitmap.createBitmap(bmp.width, bmp.height, Bitmap.Config.ARGB_8888).also { cleanBitmap = it }
		try
		{
			binarize(bmp, clean)
		}
		catch(e: Exception)
		{
			Log.w(TAG, "binarize failed", e)
			process(bmp, started, scanArea, raw = true)
			return
		}
		process(clean, started, scanArea, raw = false, fallback = bmp)
	}

	private fun process(image: Bitmap, started: Long, scanArea: FloatArray?, raw: Boolean, fallback: Bitmap? = null)
	{
		recognizer.process(InputImage.fromBitmap(image, 0))
			.addOnSuccessListener(ocrExecutor) { text ->
				var next = false
				try
				{
					val found = TextUtil.clean(if(scanArea != null) scanSubtitle(text, image, scanArea) else extractSubtitle(text, image.width))
					// Ham görüntüyle ikinci okuma TV'de zaman alır: sadece arada bir (her 3 boş okumada bir)
					// ya da son 10 saniyede ham okuma işe yaradıysa yapılır
					if(!raw && fallback != null && TextUtil.letterCount(found) < 2)
						emptyCleanReads++
					else if(!raw)
						emptyCleanReads = 0
					val tryRaw = emptyCleanReads % 3 == 1 || SystemClock.elapsedRealtime() - rawHitAt < 10_000
					if(raw && TextUtil.letterCount(found) >= 4)
						rawHitAt = SystemClock.elapsedRealtime()
					if(!raw && fallback != null && TextUtil.letterCount(found) < 2 && tryRaw)
					{
						next = true
						process(fallback, started, scanArea, raw = true)
						return@addOnSuccessListener
					}
					val ms = SystemClock.elapsedRealtime() - started
					intervalMs = (intervalMs * 0.8 + (ms * 1.5).coerceIn(INTERVAL_MS.toDouble(), 600.0) * 0.2).toLong()
					handleText(found, ms)
				}
				finally
				{
					if(!next)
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
		}
		return readingOrder(lines).joinToString(" ") { it.text.trim() }.replace(Regex("\\s+"), " ").trim()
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
		return readingOrder(group).joinToString(" ") { it.text.trim() }.replace(Regex("\\s+"), " ").trim()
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
		// Üstte iki konuşmacılı / iki satırlık altyazıya da yer kalsın, uzun replikler kenardan kesilmesin
		st.regionBottom = (bottom + lineHeight * 0.8f + 0.02f).coerceAtMost(1f)
		st.regionTop = (minOf(top, st.regionBottom - lineHeight * 4f) - 0.04f).coerceIn(0.3f, st.regionBottom - 0.1f)
		st.regionWidth = (half * 2f + 0.2f).coerceIn(0.9f, 1f)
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

	private fun handleText(input: String, ms: Long)
	{
		val raw = SpeakerName.fixName(input)
		if(SpeakerName.isNameOnly(raw))
			return // sadece "Lucia:" okundu: yazı daha belirmedi ya da okunamadı, bekle
		val letters = TextUtil.letterCount(raw)
		// Kısa replikler ("Hey.", "Yup.") de çevrilsin: noktalamayla biten 2+ harf yeter
		val shortLine = letters >= 2 && TextUtil.looksFinished(raw) && TextUtil.quality(raw) >= 0.9
		if(letters < 4 && !shortLine)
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
		val key = TextUtil.keyOf(raw)
		val prev = lastSeenKey
		if(prev != null && TextUtil.sameLine(prev, key))
		{
			stableCount++
			// Okumalar arasından en temizini (eşitse en uzununu) tut
			val q = TextUtil.quality(raw)
			val bestQ = TextUtil.quality(lastSeenText ?: "")
			if(q > bestQ + 0.01 || (q >= bestQ - 0.01 && raw.length > (lastSeenText?.length ?: 0)))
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
		if(cur != null && TextUtil.sameLine(cur, key))
			return // bu replik zaten çevrildi/çevriliyor
		if(failedKey?.let { TextUtil.sameLine(it, key) } == true && SystemClock.elapsedRealtime() < retryAt)
			return
		// Tek kelimelik okuma (oyunun "Yanıtla" gibi tuş ipuçları) cümle değilse çevrilmez
		if(TextUtil.wordCount(raw) < 2 && !TextUtil.looksFinished(raw))
			return
		// Temiz okunmuş bir replik beklemeden çevrilir; değilse ikinci okuma beklenir
		val clean = letters >= 2 && ((TextUtil.quality(raw) >= 0.97 && TextUtil.looksFinished(raw))
			|| (TextUtil.quality(raw) >= 0.95 && TextUtil.wordCount(raw) >= 3))
		if(stableCount >= 2 || clean)
		{
			currentKey = key
			val text = lastSeenText ?: raw
			// Dublaj açıksa konuşanın sesini tam şimdi ölç (İngilizce replik şu an konuşuluyor)
			val sample = dubbing?.takeIf { it.enabled }?.sampleVoice()
			// "Lucia: …" → ad ayrı tutulur, sadece replik çevrilir; iki konuşmacı ayrı ayrı
			translate(key, SpeakerName.splitAll(text), sample)
		}
	}

	private fun deliver(key: String, allParts: List<SpeakerName.Split>, allTrs: List<String>, sample: VoiceSample?)
	{
		// Çevrilemeyen (okunamamış, olduğu gibi dönen) parçalar gösterilmez
		var keep = allParts.indices.filter { TextUtil.keyOf(allTrs[it]) != TextUtil.keyOf(allParts[it].line) || TextUtil.quality(allParts[it].line) >= 0.95 }
		if(!settings.showCrowd)
			keep = keep.filter { !allParts[it].generic }
		if(keep.isEmpty())
			return
		val parts = keep.map { allParts[it] }
		val trs = keep.map { allTrs[it] }
		main.post {
			if(currentKey != key)
				return@post
			val source = parts.joinToString(" ") { p -> if(p.name == null) p.line else "${p.name}: ${p.line}" }
			synchronized(recentLines) {
				if(recentLines.firstOrNull()?.source != source)
					recentLines.addFirst(RecentLine(source, trs.joinToString(" ")))
				while(recentLines.size > 5)
					recentLines.removeLast()
			}
			if(settings.enabled)
				showSubtitle(withNames(parts, trs))
			// Lucia/Jason az önce konuştuysa karşısındaki (Workers, Locals…) da seslendirilir: o bir sohbettir.
			// Ana karakter yokken konuşan kalabalık (sokaktaki laf atmalar) sessiz kalır.
			val now = SystemClock.elapsedRealtime()
			if(parts.any { it.name != null && !it.generic })
				lastMainSpeakerAt = now
			val conversation = now - lastMainSpeakerAt < CONVERSATION_MS
			val dub = parts.indices.filter { settings.dubCrowd || conversation || !parts[it].generic }
				.map { DubbingEngine.Line(trs[it], parts[it].name, parts[it].generic) }
			if(dub.isNotEmpty())
				dubbing?.speakAll(dub, sample)
		}
	}

	/** Konuşanın adı turuncu ve kalın, sonra Türkçe replik; iki konuşmacı ayrı satırda */
	private fun withNames(parts: List<SpeakerName.Split>, trs: List<String>): CharSequence
	{
		val sb = android.text.SpannableStringBuilder()
		for(i in parts.indices)
		{
			if(i > 0)
				sb.append("\n")
			val name = parts[i].name
			if(name != null)
			{
				val start = sb.length
				sb.append("$name:")
				sb.setSpan(android.text.style.ForegroundColorSpan(android.graphics.Color.parseColor("#FFB020")), start, sb.length, android.text.Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
				sb.setSpan(android.text.style.StyleSpan(android.graphics.Typeface.BOLD), start, sb.length, android.text.Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
				sb.append(" ")
			}
			sb.append(trs[i])
		}
		return sb
	}

	private fun translate(key: String, parts: List<SpeakerName.Split>, sample: VoiceSample?)
	{
		val results = arrayOfNulls<String>(parts.size)
		val missing = parts.indices.filter { i ->
			cache.get(TextUtil.keyOf(parts[i].line))?.also { results[i] = it } == null
		}
		if(missing.isEmpty())
		{
			deliver(key, parts, results.map { it!! }, sample)
			return
		}
		netExecutor.execute {
			val t0 = SystemClock.elapsedRealtime()
			val r = EfexClient.translate(appContext, missing.map { parts[it].line })
			debug("Sunucu ${SystemClock.elapsedRealtime() - t0} ms")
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
			val trs = result.translations
			if(trs.size >= missing.size && trs.all { !it.isNullOrBlank() })
			{
				missing.forEachIndexed { j, i ->
					results[i] = trs[j]
					cache.put(TextUtil.keyOf(parts[i].line), trs[j]!!)
				}
				failedKey = null
				deliver(key, parts, results.map { it!! }, sample)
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

	// ---- arayüz (ana iş parçacığı)

	private fun showSubtitle(text: CharSequence)
	{
		// Beklemeden göster (eskiden 120 ms'lik yumuşak geçiş vardı)
		subtitleView.animate().cancel()
		subtitleView.alpha = 1f
		subtitleView.text = text
		subtitleView.visibility = View.VISIBLE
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
