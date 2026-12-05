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

	// Windows'un ekrana yazdığı ve oyunun altyazısı olmayan yazılar: "Windows'u etkinleştir / Ayarlar'a gidin",
	// "Activate Windows / Go to Settings to activate Windows" (etkinleştirilmemiş Windows'un köşe yazısı)
	static readonly Regex systemText = new(
		@"activate\s*windows|go\s*to\s*settings|windows'?\s*[uü]\s*etkin|etkinle[sş]tir|ayarlar'?\s*a\s*gid|to\s*activate",
		RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	public static bool IsSystemText(string line) => systemText.IsMatch(line);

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
		// Başına bozuk okunmuş bir ad eklenmiş aynı replik ("l uc ia Morning, y'all" ~ "Morning, y'all")
		if(shortS.Length >= 6 && longS.Length - shortS.Length <= 14 && Similar(shortS, longS[^shortS.Length..]))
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
		["vagrant"] = "Evsiz", ["homeless"] = "Evsiz", ["hobo"] = "Evsiz", ["dealer"] = "Satıcı", ["bouncer"] = "Fedai",
		["mechanic"] = "Tamirci", ["employee"] = "Çalışan", ["manager"] = "Müdür", ["vendor"] = "Satıcı", ["passenger"] = "Yolcu",
		["soldier"] = "Asker", ["agent"] = "Ajan", ["fbi agent"] = "FBI ajanı", ["biker"] = "Motorcu", ["hooker"] = "Hayat kadını",
	};

	/** Ad değil, cümlenin parçası olan kelimeler ("Listen: …", "Objective: …") */
	static readonly HashSet<string> notNames = new()
	{
		"listen", "look", "note", "okay", "ok", "yes", "no", "well", "hey", "so", "and", "but",
		"rule", "tip", "hint", "warning", "objective", "mission", "goal", "reward", "bonus", "time", "step", "now", "remember",
		"first", "second", "then", "next", "fine", "sure", "right", "wait", "see", "the thing is", "point is",
		"in spanish", "in french", "in russian", "in portuguese", "in chinese", "translated", "subtitle",
	};

	public sealed record Split(string Name, string Line, bool Generic);

	static readonly Regex languageTag = new(@"^(?:\(?In (?:Spanish|French|Russian|Portuguese|Chinese|Italian|German|Creole|Japanese|Korean)\)?[:.]?\s*)+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

	/** "In Spanish: Fuck you!" → "Fuck you!" (oyun yabancı dildeki sözü İngilizce yazıp başına dili ekliyor) */
	public static string StripLanguage(string line)
	{
		var s = languageTag.Replace(line, "").Trim();
		return s.Length > 0 ? s : line;
	}

	/** İki noktası okunamamış kalabalık adları ("Workers In Spanish: …", "Locals. Hey") */
	static readonly HashSet<string> crowdNames = new() { "local", "locals", "worker", "workers", "vagrant", "cop", "cops", "tourists", "bystander" };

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

	static readonly Regex leadingJunk = new(@"^(?:[^\p{L}\d$""'(]+|[a-z]{1,2}(?=\s)|I(?=\s+[A-Z]))\s*", RegexOptions.Compiled);

	public static string FixName(string text)
	{
		text = text.Trim();
		// Baştaki okuma artıkları: ". ", "-r ", "t ", adın kalıntısı olan tek "I" ("I Well, take it easy.")
		for(int i = 0; i < 3; i++)
		{
			var m0 = leadingJunk.Match(text);
			if(!m0.Success || m0.Length == 0 || m0.Length >= text.Length)
				break;
			text = text[m0.Length..];
		}
		int colon = text.IndexOf(':');
		if(colon < 0 || colon > 14)
			return FixNameWithoutColon(text);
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
		// Küçük harfle okunmuş genel ad ("worker: …")
		if(generic.ContainsKey(head.ToLowerInvariant()))
			return char.ToUpperInvariant(head[0]) + head[1..] + ": " + text[(colon + 1)..].TrimStart();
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

	/** İki nokta okunamamış bozuk ad ("I ucia All good?", "lncia Yeah") */
	static string FixNameWithoutColon(string text)
	{
		var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		if(words.Length < 2)
			return text;
		var first = words[0].TrimEnd('.', ',', ';').ToLowerInvariant();
		if(crowdNames.Contains(first) && char.IsUpper(words[1].FirstOrDefault()))
			return char.ToUpperInvariant(first[0]) + first[1..] + ": " + string.Join(" ", words.Skip(1));
		List<string> pool;
		lock(knownNames)
			pool = knownNames.ToList();
		pool.AddRange(new[] { "Lucia", "Jason" });
		for(int take = 2; take >= 1; take--)
		{
			if(words.Length <= take || !char.IsUpper(words[take].TrimStart('"', '\'', '¿', '¡').FirstOrDefault()))
				continue;
			var cand = TextUtil.KeyOf(string.Concat(words.Take(take)));
			if(cand.Length < 3 || cand.Length > 9)
				continue;
			foreach(var n in pool)
			{
				var nk = n.ToLowerInvariant().Replace(" ", "");
				if(nk.Length >= 4 && TextUtil.Levenshtein(cand, nk) <= 2)
					return n + ": " + string.Join(" ", words.Skip(take));
			}
		}
		return text;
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
		var line = StripLanguage(m.Groups[2].Value.Trim());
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
