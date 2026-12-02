// SPDX-License-Identifier: LicenseRef-AGPL-3.0-only-OpenSSL
// Efex Sub: OCR okumalarını karşılaştırma ve temizleme (Windows sürümündeki TextUtil'in aynısı).
// Android'e bağlı değil: birim testlerle denenir.

package com.metallic.chiaki.efex

import kotlin.math.max
import kotlin.math.min

object TextUtil
{
	const val SAME_TEXT_RATIO = 0.82

	/** Karşılaştırma anahtarı: küçük harf, harf/rakam/boşluk */
	fun keyOf(s: String): String =
		s.lowercase().filter { it.isLetterOrDigit() || it == ' ' }.replace(Regex(" +"), " ").trim()

	fun letterCount(s: String) = s.count { it.isLetter() }

	fun collapseSpaces(s: String) = s.replace(Regex("\\s+"), " ").trim()

	/** OCR okumaları arasında küçük farklar olur: %82 benzerse aynı replik */
	fun similar(a: String, b: String): Boolean
	{
		if(a == b) return true
		val longer = max(a.length, b.length)
		if(longer == 0) return true
		if(min(a.length, b.length).toDouble() / longer < SAME_TEXT_RATIO - 0.2) return false
		return 1.0 - levenshtein(a, b).toDouble() / longer >= SAME_TEXT_RATIO
	}

	fun levenshtein(a: String, b: String): Int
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

	private const val KEEP_UNICODE = "…—–’‘“”"

	/** Oyun altyazısında olmayan karakterler (•ÅÜ…) OCR çöpüdür: atılır */
	fun clean(s: String): String
	{
		val sb = StringBuilder(s.length)
		for(ch in s)
		{
			val keep = if(ch.code < 128) !ch.isISOControl() else KEEP_UNICODE.indexOf(ch) >= 0
			sb.append(if(keep) ch else ' ')
		}
		return collapseSpaces(sb.toString().replace('’', '\'').replace('‘', '\'').replace(" '", " ").replace(":'", ": "))
	}

	/** Okumanın temizliği (0..1): harf/boşluk/olağan noktalama oranı */
	fun quality(s: String): Double
	{
		if(s.isEmpty()) return 0.0
		val good = s.count { (it.isLetter() && it.code < 128) || it == ' ' || ",.!?'-:".indexOf(it) >= 0 }
		return good.toDouble() / s.length
	}

	/** Cümle bitmiş gibi mi (. ! ? … ile biter) */
	fun looksFinished(s: String): Boolean
	{
		val t = s.trimEnd(' ', '"', '\'', ')')
		return t.isNotEmpty() && ".!?…".indexOf(t.last()) >= 0
	}

	/**
	 * Aynı replik mi: gürültülü okumalar için daha gevşek (%70), biri ötekinin başı (yazı beliriyor)
	 * ya da sonu (başına bozuk okunmuş bir ad eklenmiş) ise de aynı.
	 */
	fun sameLine(a: String, b: String): Boolean
	{
		if(similar(a, b)) return true
		val longer = max(a.length, b.length)
		if(longer == 0) return true
		val shortS = if(a.length <= b.length) a else b
		val longS = if(a.length <= b.length) b else a
		if(shortS.length >= 8 && similar(shortS, longS.substring(0, shortS.length))) return true
		if(shortS.length >= 6 && longS.length - shortS.length <= 14 && similar(shortS, longS.substring(longS.length - shortS.length))) return true
		if(min(a.length, b.length).toDouble() / longer < 0.5) return false
		return 1.0 - levenshtein(a, b).toDouble() / longer >= 0.7
	}

	fun wordCount(s: String) = s.split(' ').count { it.isNotBlank() }
}
