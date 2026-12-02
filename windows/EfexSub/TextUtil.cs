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

	public static string CollapseSpaces(string s) => Regex.Replace(s, @"\s+", " ").Trim();
}

/** Altyazıdaki konuşan adı ("Lucia: Arabaya bin.") */
public static class SpeakerName
{
	static readonly Regex pattern = new(@"^([A-ZÇĞİÖŞÜ][\p{L}'.\-]*(?: [A-Z0-9][\p{L}'.\-]*){0,2})\s?[:;]\s+(.+)$", RegexOptions.Compiled);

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
