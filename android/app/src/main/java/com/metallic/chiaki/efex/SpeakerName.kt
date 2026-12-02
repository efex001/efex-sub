// SPDX-License-Identifier: LicenseRef-AGPL-3.0-only-OpenSSL
// Efex Sub: altyazıdaki konuşan adı ("Lucia: Arabaya bin.") ve karakter–ses eşleşmeleri.

package com.metallic.chiaki.efex

import android.content.Context

object SpeakerName
{
	/** "Ad: replik" — ad en fazla 3 kelime, büyük harfle başlar (iki noktadan sonra boşluk okunmamış olabilir) */
	private val PATTERN = Regex("^([A-ZÇĞİÖŞÜ][\\p{L}'.\\-]*(?: [A-Z0-9][\\p{L}'.\\-]*){0,2})\\s?[:;]\\s*(\\S.*)$")

	/** Tek bir kişi olmayan genel adlar: adları Türkçeye çevrilir */
	private val GENERIC = mapOf(
		"man" to "Adam", "woman" to "Kadın", "guy" to "Adam", "girl" to "Kız", "boy" to "Çocuk", "kid" to "Çocuk",
		"cop" to "Polis", "police" to "Polis", "officer" to "Memur", "guard" to "Gardiyan", "security" to "Güvenlik",
		"driver" to "Şoför", "pedestrian" to "Yaya", "stranger" to "Yabancı", "bystander" to "Seyirci",
		"radio" to "Radyo", "tv" to "TV", "announcer" to "Spiker", "dispatcher" to "Telsiz", "dispatch" to "Telsiz",
		"pilot" to "Pilot", "cashier" to "Kasiyer", "clerk" to "Görevli", "worker" to "İşçi", "doctor" to "Doktor",
		"nurse" to "Hemşire", "gang member" to "Çete üyesi", "gangster" to "Gangster", "thug" to "Serseri",
		"crowd" to "Kalabalık", "all" to "Hepsi", "both" to "İkisi", "voice" to "Ses", "unknown" to "Bilinmeyen",
		"caller" to "Arayan", "operator" to "Operatör", "reporter" to "Muhabir", "host" to "Sunucu", "dj" to "DJ",
		"bartender" to "Barmen", "waiter" to "Garson", "customer" to "Müşteri", "shopkeeper" to "Dükkâncı",
		"locals" to "Yerliler", "local" to "Yerli", "workers" to "İşçiler", "people" to "İnsanlar", "guys" to "Adamlar",
		"cops" to "Polisler", "everyone" to "Herkes", "men" to "Adamlar", "women" to "Kadınlar", "kids" to "Çocuklar",
		"girls" to "Kızlar", "boys" to "Çocuklar", "friends" to "Arkadaşlar", "gang" to "Çete", "tourist" to "Turist",
		"tourists" to "Turistler", "shopper" to "Müşteri", "fan" to "Hayran", "fans" to "Hayranlar",
		"vagrant" to "Evsiz", "homeless" to "Evsiz", "hobo" to "Evsiz", "dealer" to "Satıcı", "bouncer" to "Fedai",
		"mechanic" to "Tamirci", "employee" to "Çalışan", "manager" to "Müdür", "vendor" to "Satıcı", "passenger" to "Yolcu",
		"soldier" to "Asker", "agent" to "Ajan", "fbi agent" to "FBI ajanı", "biker" to "Motorcu", "hooker" to "Hayat kadını")

	/** Ad değil, cümlenin parçası olan kelimeler ("Listen: …", "In Spanish: …") */
	private val NOT_NAMES = setOf("listen", "look", "note", "okay", "ok", "yes", "no", "well", "hey", "so", "and", "but",
		"rule", "tip", "hint", "warning", "objective", "mission", "goal", "reward", "bonus", "time", "step", "now", "remember",
		"first", "second", "then", "next", "fine", "sure", "right", "wait", "see", "the thing is", "point is",
		"in spanish", "in french", "in russian", "in portuguese", "in chinese", "translated", "subtitle")

	/** İki noktası okunamamış kalabalık adları ("Workers In Spanish: …", "Locals. Hey") */
	private val CROWD_NAMES = setOf("local", "locals", "worker", "workers", "vagrant", "cop", "cops", "tourists", "bystander")

	private val LANGUAGE_TAG = Regex("^(?:\\(?In (?:Spanish|French|Russian|Portuguese|Chinese|Italian|German|Creole|Japanese|Korean)\\)?[:.]?\\s*)+", RegexOption.IGNORE_CASE)
	private val NEXT_SPEAKER = Regex("(?<=[.!?…])\\s+(?=[A-Z][\\p{L}'.\\-]*(?: [A-Z][\\p{L}'.\\-]*){0,2}\\s?:)")
	private val LEADING_JUNK = Regex("^(?:[^\\p{L}\\d\$\"'(]+|[a-z]{1,2}(?=\\s)|I(?=\\s+[A-Z]))\\s*")
	private val PROPER_NAME = Regex("^(?:[A-Z][a-z'\\-]+|[A-Z][A-Z'\\-]+)(?: (?:[A-Z][a-z'\\-]+|[A-Z][A-Z'\\-]+|[0-9]+)){0,2}$")

	class Split(val name: String?, val line: String, val generic: Boolean)

	/** "In Spanish: Fuck you!" → "Fuck you!" (oyun yabancı dildeki sözün başına dili yazıyor) */
	fun stripLanguage(line: String): String
	{
		val s = LANGUAGE_TAG.replace(line, "").trim()
		return if(s.isNotEmpty()) s else line
	}

	fun split(text: String): Split
	{
		val m = PATTERN.find(text.trim()) ?: return Split(null, text, false)
		val rawName = m.groupValues[1].trim().trimEnd('.')
		val line = stripLanguage(m.groupValues[2].trim())
		if(rawName.length > 24 || line.count { it.isLetter() } < 2 || rawName.lowercase() in NOT_NAMES)
			return Split(null, text, false)
		val generic = GENERIC[rawName.lowercase()]
		if(generic != null)
			return Split(generic, line, true)
		// "LUCIA" → "Lucia"
		val pretty = if(rawName == rawName.uppercase())
			rawName.lowercase().split(" ").joinToString(" ") { it.replaceFirstChar { c -> c.titlecase() } }
		else rawName
		return Split(pretty, line, false)
	}

	/** İki kişinin konuştuğu altyazı ("Lucia: My bad. Locals: Hey, kid.") konuşmacılara bölünür */
	fun splitAll(text: String): List<Split>
	{
		val parts = text.trim().split(NEXT_SPEAKER).filter { it.isNotBlank() }.map { split(it) }
		// Sonraki parçalardan biri adsızsa bölmek yanlıştır: tek replik say
		if(parts.size > 1 && parts.drop(1).any { it.name == null })
			return listOf(split(text))
		return parts
	}

	/** Sadece "Lucia:" okunduysa (yazının kendisi daha belirmedi) */
	fun isNameOnly(text: String): Boolean
	{
		val t = text.trim()
		return t.endsWith(':') && t.count { it == ' ' } <= 2
	}

	private val knownNames = ArrayList<String>()

	/**
	 * Bozuk okunan konuşan adını düzeltir ("ILbcaI: In fact" → "Local: In fact", "I ucia All good?" → "Lucia: All good?")
	 * ve baştaki okuma artıklarını atar (". ", "-r ", adın kalıntısı tek "I").
	 */
	fun fixName(input: String): String
	{
		var text = input.trim()
		for(i in 0 until 3)
		{
			val m = LEADING_JUNK.find(text) ?: break
			if(m.value.isEmpty() || m.value.length >= text.length)
				break
			text = text.substring(m.value.length)
		}
		val colon = text.indexOf(':')
		if(colon < 0 || colon > 14)
			return fixNameWithoutColon(text)
		val head = text.substring(0, colon).trim()
		// Düzgün yazılmış ad ("Lucia", "LUCIA", "Gang Member"): aynen kalır, hatırlanır
		if(PROPER_NAME.matches(head))
		{
			synchronized(knownNames) {
				knownNames.remove(head)
				knownNames.add(0, head)
				if(knownNames.size > 30)
					knownNames.removeAt(knownNames.size - 1)
			}
			return text
		}
		// Küçük harfle okunmuş genel ad ("worker: …")
		if(head.lowercase() in GENERIC)
			return head.replaceFirstChar { it.uppercaseChar() } + ": " + text.substring(colon + 1).trimStart()
		val cand = TextUtil.keyOf(head).replace(" ", "")
		if(cand.length < 3)
			return text
		val pool = synchronized(knownNames) { ArrayList(knownNames) }
		pool.addAll(listOf("Local", "Locals", "Lucia", "Jason"))
		var best: String? = null
		var bestD = Int.MAX_VALUE
		for(n in pool)
		{
			val d = TextUtil.levenshtein(cand, n.lowercase().replace(" ", ""))
			if(d < bestD && d <= 3 && d <= n.length * 0.6)
			{
				best = n
				bestD = d
			}
		}
		if(best == null)
			return text
		return best + ": " + text.substring(colon + 1).trimStart('\'', ' ')
	}

	private fun fixNameWithoutColon(text: String): String
	{
		val words = text.split(' ').filter { it.isNotEmpty() }
		if(words.size < 2)
			return text
		val first = words[0].trimEnd('.', ',', ';').lowercase()
		if(first in CROWD_NAMES && words[1].firstOrNull()?.isUpperCase() == true)
			return first.replaceFirstChar { it.uppercaseChar() } + ": " + words.drop(1).joinToString(" ")
		val pool = synchronized(knownNames) { ArrayList(knownNames) }
		pool.addAll(listOf("Lucia", "Jason"))
		for(take in 2 downTo 1)
		{
			if(words.size <= take || words[take].trimStart('"', '\'', '¿', '¡').firstOrNull()?.isUpperCase() != true)
				continue
			val cand = TextUtil.keyOf(words.take(take).joinToString(""))
			if(cand.length < 3 || cand.length > 9)
				continue
			for(n in pool)
			{
				val nk = n.lowercase().replace(" ", "")
				if(nk.length >= 4 && TextUtil.levenshtein(cand, nk) <= 2)
					return n + ": " + words.drop(take).joinToString(" ")
			}
		}
		return text
	}

	// ---- Karakter → ses (TV'de saklanır, sonraki oyunlarda da aynı ses)

	private const val PREFS = "efex_voices"

	fun load(context: Context, name: String): Pair<String, String>?
	{
		val v = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(name.lowercase(), null) ?: return null
		val parts = v.split("|")
		if(parts.size != 2 || DubbingEngine.VOICES[parts[0]]?.contains(parts[1]) != true)
			return null
		return parts[0] to parts[1]
	}

	fun save(context: Context, name: String, persona: String, voice: String) =
		context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(name.lowercase(), "$persona|$voice").apply()

	/** Bu gruptaki seslerin kaç karaktere verildiği */
	fun usage(context: Context, persona: String): Map<String, Int> =
		context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).all.values
			.mapNotNull { (it as? String)?.split("|") }
			.filter { it.size == 2 && it[0] == persona }
			.groupingBy { it[1] }.eachCount()

	fun count(context: Context): Int = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).all.size

	fun reset(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().clear().apply()
}
