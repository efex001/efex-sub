// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): metin yardımcıları — Android sürümündeki (SubtitleEngine, SpeakerName) mantığın aynısı.

using System.Text;
using System.Text.RegularExpressions;

namespace EfexSub;

public static class TextUtil
{
	public const double SameTextRatio = 0.82;

	/** Karşılaştırma anahtarı: küçük harf, harf/rakam/boşluk */
	public static string KeyOf(string s)
	{
		var sb = new StringBuilder(s.Length);
		foreach(var ch in s.ToLowerInvariant())
			if(char.IsLetterOrDigit(ch) || ch == ' ')
				sb.Append(ch);
		return Regex.Replace(sb.ToString(), " +", " ").Trim();
	}

	public static int LetterCount(string s) => s.Count(char.IsLetter);

	/** OCR okumaları arasında küçük farklar olur: %82 benzerse aynı replik */
	public static bool Similar(string a, string b)
	{
		if(a == b)
			return true;
		int longer = Math.Max(a.Length, b.Length);
		if(longer == 0)
			return true;
		if(Math.Min(a.Length, b.Length) / (double)longer < SameTextRatio - 0.2)
			return false;
		return 1.0 - Levenshtein(a, b) / (double)longer >= SameTextRatio;
	}

	public static int Levenshtein(string a, string b)
	{
		var prev = new int[b.Length + 1];
		var cur = new int[b.Length + 1];
		for(int j = 0; j <= b.Length; j++)
			prev[j] = j;
		for(int i = 1; i <= a.Length; i++)
		{
			cur[0] = i;
			for(int j = 1; j <= b.Length; j++)
				cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
			(prev, cur) = (cur, prev);
		}
		return prev[b.Length];
	}

	/** Oyun altyazısında olmayan karakterler (•ÅÜ…) OCR çöpüdür: atılır */
	public static string Clean(string s)
	{
		var sb = new StringBuilder(s.Length);
		foreach(var ch in s)
		{
			if(ch < 128 ? !char.IsControl(ch) : "…—–’‘“”".IndexOf(ch) >= 0)
				sb.Append(ch);
			else
				sb.Append(' ');
		}
		return CollapseSpaces(sb.ToString().Replace('’', '\'').Replace('‘', '\'').Replace(" '", " ").Replace(":'", ": "));
	}

	/** Okumanın temizliği (0..1): harf/boşluk/olağan noktalama oranı, garip karakter arttıkça düşer */
	public static double Quality(string s)
	{
		if(s.Length == 0)
			return 0;
		int good = s.Count(ch => char.IsLetter(ch) && ch < 128 || ch == ' ' || ",.!?'-:".IndexOf(ch) >= 0);
		return good / (double)s.Length;
	}

	/** Cümle bitmiş gibi mi (. ! ? … ile biter) */
	public static bool LooksFinished(string s)
	{
		s = s.TrimEnd(' ', '"', '\'', ')');
		return s.Length > 0 && ".!?…".IndexOf(s[^1]) >= 0;
	}

	/** Aynı replik mi: gürültülü okumalar için daha gevşek (%70) ya da biri ötekinin başı (yazı beliriyorsa) */
	public static bool SameLine(string a, string b)
	{
		if(Similar(a, b))
			return true;
		int longer = Math.Max(a.Length, b.Length);
		if(longer == 0)
			return true;
		string shortS = a.Length <= b.Length ? a : b, longS = a.Length <= b.Length ? b : a;
		// Yazı beliriyor: kısa okuma uzun okumanın başı ile neredeyse aynıysa aynı replik
		if(shortS.Length >= 8 && Similar(shortS, longS[..shortS.Length]))
			return true;
		if(Math.Min(a.Length, b.Length) / (double)longer < 0.5)
			return false;
		return 1.0 - Levenshtein(a, b) / (double)longer >= 0.7;
	}

	public static string CollapseSpaces(string s) => Regex.Replace(s, @"\s+", " ").Trim();
}

/** Altyazıdaki konuşan adı ("Lucia: Arabaya bin.") */
public static class SpeakerName
{
	static readonly Regex pattern = new(@"^([A-ZÇĞİÖŞÜ][\p{L}'.\-]*(?: [A-Z0-9][\p{L}'.\-]*){0,2})\s?[:;]\s*(\S.*)$", RegexOptions.Compiled);

	/** Tek bir kişi olmayan genel adlar: sesleri kilitlenmez, adları Türkçeye çevrilir */
	static readonly Dictionary<string, string> generic = new()
	{
		["man"] = "Adam", ["woman"] = "Kadın", ["guy"] = "Adam", ["girl"] = "Kız", ["boy"] = "Çocuk", ["kid"] = "Çocuk",
		["cop"] = "Polis", ["police"] = "Polis", ["officer"] = "Memur", ["guard"] = "Gardiyan", ["security"] = "Güvenlik",
		["driver"] = "Şoför", ["pedestrian"] = "Yaya", ["stranger"] = "Yabancı", ["bystander"] = "Seyirci",
		["radio"] = "Radyo", ["tv"] = "TV", ["announcer"] = "Spiker", ["dispatcher"] = "Telsiz", ["dispatch"] = "Telsiz",
		["pilot"] = "Pilot", ["cashier"] = "Kasiyer", ["clerk"] = "Görevli", ["worker"] = "İşçi", ["doctor"] = "Doktor",
		["nurse"] = "Hemşire", ["gang member"] = "Çete üyesi", ["gangster"] = "Gangster", ["thug"] = "Serseri",
		["crowd"] = "Kalabalık", ["all"] = "Hepsi", ["both"] = "İkisi", ["voice"] = "Ses", ["unknown"] = "Bilinmeyen",
		["caller"] = "Arayan", ["operator"] = "Operatör", ["reporter"] = "Muhabir", ["host"] = "Sunucu", ["dj"] = "DJ",
		["bartender"] = "Barmen", ["waiter"] = "Garson", ["customer"] = "Müşteri", ["shopkeeper"] = "Dükkâncı",
		["locals"] = "Yerliler", ["local"] = "Yerli", ["workers"] = "İşçiler", ["people"] = "İnsanlar", ["guys"] = "Adamlar",
		["cops"] = "Polisler", ["everyone"] = "Herkes", ["men"] = "Adamlar", ["women"] = "Kadınlar", ["kids"] = "Çocuklar",
		["girls"] = "Kızlar", ["boys"] = "Çocuklar", ["friends"] = "Arkadaşlar", ["gang"] = "Çete", ["tourist"] = "Turist",
		["tourists"] = "Turistler", ["shopper"] = "Müşteri", ["fan"] = "Hayran", ["fans"] = "Hayranlar",
		["soldier"] = "Asker", ["agent"] = "Ajan", ["fbi agent"] = "FBI ajanı", ["biker"] = "Motorcu", ["hooker"] = "Hayat kadını",
	};

	/** Ad değil, cümlenin parçası olan kelimeler ("Listen: …", "Objective: …") */
	static readonly HashSet<string> notNames = new()
	{
		"listen", "look", "note", "okay", "ok", "yes", "no", "well", "hey", "so", "and", "but",
		"rule", "tip", "hint", "warning", "objective", "mission", "goal", "reward", "bonus", "time", "step", "now", "remember",
		"first", "second", "then", "next", "fine", "sure", "right", "wait", "see", "the thing is", "point is",
	};

	public sealed record Split(string Name, string Line, bool Generic);

	static readonly Regex nextSpeaker = new(@"(?<=[.!?…])\s+(?=[A-Z][\p{L}'.\-]*(?: [A-Z][\p{L}'.\-]*){0,2}\s?:)", RegexOptions.Compiled);

	/** İki kişinin konuştuğu altyazı ("Lucia: My bad. Locals: Hey, kid.") konuşmacılara bölünür */
	public static List<Split> ParseAll(string text)
	{
		var parts = nextSpeaker.Split(text.Trim()).Where(p => p.Trim().Length > 0).Select(Parse).ToList();
		// Sadece ilk parça adlıysa ve ikinci adsızsa bölmek yanlıştır: tek replik say
		if(parts.Count > 1 && parts.Skip(1).Any(p => p.Name == null))
			return new List<Split> { Parse(text) };
		return parts;
	}

	static readonly List<string> knownNames = new();

	/**
	 * Bozuk okunan konuşan adını düzeltir ("ILbcaI: In fact" → "Local: In fact"): daha önce görülen bir ada
	 * ya da bilinen genel adlara 2 harf farkla benziyorsa o ad yazılır.
	 */
	static readonly Regex properName = new(@"^(?:[A-Z][a-z'\-]+|[A-Z][A-Z'\-]+)(?: (?:[A-Z][a-z'\-]+|[A-Z][A-Z'\-]+|[0-9]+)){0,2}$", RegexOptions.Compiled);

	public static string FixName(string text)
	{
		int colon = text.IndexOf(':');
		if(colon < 2 || colon > 14)
			return text;
		var head = text[..colon].Trim();
		// Düzgün yazılmış ad ("Lucia", "LUCIA", "Gang Member"): aynen kalır, hatırlanır
		if(properName.IsMatch(head))
		{
			lock(knownNames)
			{
				knownNames.Remove(head);
				knownNames.Insert(0, head);
				if(knownNames.Count > 30)
					knownNames.RemoveAt(knownNames.Count - 1);
			}
			return text;
		}
		var cand = TextUtil.KeyOf(head).Replace(" ", "");
		if(cand.Length < 3)
			return text;
		List<string> pool;
		lock(knownNames)
			pool = knownNames.ToList();
		pool.AddRange(new[] { "Local", "Locals", "Lucia", "Jason" });
		string best = null;
		int bestD = int.MaxValue;
		foreach(var n in pool)
		{
			int d = TextUtil.Levenshtein(cand, n.ToLowerInvariant().Replace(" ", ""));
			if(d < bestD && d <= 3 && d <= n.Length * 0.6)
			{
				best = n;
				bestD = d;
			}
		}
		if(best == null)
			return text;
		return best + ": " + text[(colon + 1)..].TrimStart('\'', ' ');
	}

	/** Sadece "Lucia:" okunduysa (yazı daha belirmedi) */
	public static bool IsNameOnly(string text)
	{
		var t = text.Trim();
		return t.EndsWith(':') && t.Count(c => c == ' ') <= 2;
	}

	public static Split Parse(string text)
	{
		var m = pattern.Match(text.Trim());
		if(!m.Success)
			return new Split(null, text, false);
		var rawName = m.Groups[1].Value.Trim().TrimEnd('.');
		var line = m.Groups[2].Value.Trim();
		var lower = rawName.ToLowerInvariant();
		if(rawName.Length > 24 || TextUtil.LetterCount(line) < 2 || notNames.Contains(lower))
			return new Split(null, text, false);
		if(generic.TryGetValue(lower, out var g))
			return new Split(g, line, true);
		// "LUCIA" → "Lucia"
		var pretty = rawName == rawName.ToUpperInvariant()
			? string.Join(" ", lower.Split(' ').Select(w => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]))
			: rawName;
		return new Split(pretty, line, false);
	}
}
