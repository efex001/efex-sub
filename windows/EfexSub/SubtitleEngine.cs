// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): canlı altyazı çevirisi — Android sürümündeki SubtitleEngine'in aynısı.
// PS Remote Play penceresinin altyazı bölgesini düzenli aralıklarla yakalar, okur, aynı replik iki kez
// okununca bir kez çevirir ve Türkçesini katmanda gösterir.

using System.Diagnostics;

namespace EfexSub;

/** Ekranda gösterilmiş bir replik: oyundaki İngilizce ve Türkçesi */
public sealed record RecentLine(string Source, string Target);

public sealed class SubtitleEngine : IDisposable
{
	const int IntervalMs = 150;
	const int RetryMs = 2500;
	const int NoticeCooldownMs = 60_000;
	const int ConversationMs = 15_000;
	long lastMainSpeakerAt = -ConversationMs;
	static readonly float[] ScanArea = { 0.04f, 0.45f, 0.96f, 0.99f };

	readonly SynchronizationContext ui;
	readonly OverlayWindow overlay;
	readonly OcrService ocr;
	readonly DubbingEngine dubbing;
	readonly Func<AppSettings> settings;
	readonly Action<AppSettings> onRegionFound;
	readonly CancellationTokenSource stop = new();
	readonly Stopwatch clock = Stopwatch.StartNew();

	// Çeviri önbelleği (son 500 replik)
	readonly Dictionary<string, string> cache = new();
	readonly LinkedList<string> cacheOrder = new();

	readonly LinkedList<RecentLine> recent = new();
	readonly List<float[]> candidates = new();

	string currentKey, lastSeenKey, lastSeenText, failedKey, lastLoggedText;
	int stableCount, emptyCount;
	long retryAt, lastNoticeAt = -NoticeCooldownMs;
	int intervalMs = IntervalMs;
	public volatile bool Paused;

	/** Durum satırı (tepsi menüsünde gösterilir) */
	public string Status { get; private set; } = "Başlatılıyor…";

	public SubtitleEngine(SynchronizationContext ui, OverlayWindow overlay, OcrService ocr, DubbingEngine dubbing,
		Func<AppSettings> settings, Action<AppSettings> onRegionFound)
	{
		this.ui = ui;
		this.overlay = overlay;
		this.ocr = ocr;
		this.dubbing = dubbing;
		this.settings = settings;
		this.onRegionFound = onRegionFound;
	}

	public void Start() => _ = Task.Run(Loop);

	public List<RecentLine> Recent()
	{
		lock(recent)
			return recent.ToList();
	}

	long Now => clock.ElapsedMilliseconds;

	void Post(Action a) => ui.Post(_ => a(), null);

	async Task Loop()
	{
		while(!stop.IsCancellationRequested)
		{
			int wait = intervalMs;
			try
			{
				wait = await Tick();
			}
			catch(Exception e)
			{
				Log.Write("Döngü hatası: " + e);
			}
			try
			{
				await Task.Delay(wait, stop.Token);
			}
			catch(OperationCanceledException)
			{
				break;
			}
		}
	}

	async Task<int> Tick()
	{
		var game = ScreenCapture.FindGame();
		if(game == null)
		{
			Status = "PS Remote Play bekleniyor";
			Post(() => overlay.SetTarget(Rectangle.Empty));
			if(currentKey != null)
			{
				currentKey = null;
				Post(overlay.HideSubtitle);
			}
			return 1000;
		}
		// Sadece oyun penceresi öndeyken oku: başka pencere (tarayıcı, sohbet, ayarlar) oyunun üstündeyse
		// onun yazısını okuyup çevirmesin, yanlış yere kilitlenmesin
		var fg = Native.GetForegroundWindow();
		Native.GetWindowThreadProcessId(fg, out uint fgPid);
		bool gameInFront = fgPid == (uint)game.Pid;
		if(!gameInFront && !IsOwnWindow(fg))
		{
			Status = "Oyun penceresi önde değil (PS Remote Play'e tıkla)";
			Post(() => overlay.SetTarget(Rectangle.Empty));
			if(currentKey != null)
			{
				currentKey = null;
				Post(overlay.HideSubtitle);
			}
			stableCount = 0;
			lastSeenKey = null;
			return 600;
		}
		Post(() => overlay.SetTarget(game.Video));
		if(!gameInFront)
			return 600; // Efex Sub'ın kendi penceresi önde: katman görünsün ama okuma yapma
		var st = settings();
		if(Paused || ocr == null)
		{
			Status = ocr == null ? "Metin tanıma yok (ayarlara bak)" : "Duraklatıldı";
			return 500;
		}
		bool scanning = st.Scanning;
		var area = scanning ? ScanArea : new[] { st.RegionLeft, st.RegionTop, st.RegionRight, st.RegionBottom };
		long started = Now;
		using var bmp = ScreenCapture.Capture(game.Video, area);
		if(bmp == null)
			return 1000;
		// Önce arka planı silinmiş görüntüyle oku (daha temiz), bir şey çıkmazsa ham görüntüyle
		var lines = await ocr.Recognize(bmp, clean: true);
		var text = scanning ? ScanSubtitle(lines, bmp.Width, bmp.Height, area) : Extract(lines, bmp.Width);
		if(TextUtil.LetterCount(text) < 2)
		{
			lines = await ocr.Recognize(bmp);
			text = scanning ? ScanSubtitle(lines, bmp.Width, bmp.Height, area) : Extract(lines, bmp.Width);
		}
		text = TextUtil.Clean(text);
		long ms = Now - started;
		intervalMs = (int)(intervalMs * 0.8 + Math.Clamp(ms * 1.5, IntervalMs, 600) * 0.2);
		Status = scanning ? "Altyazının yeri aranıyor" : "Çalışıyor";
		if(text != lastLoggedText)
		{
			lastLoggedText = text;
			if(TextUtil.LetterCount(text) >= 4)
				Log.Write($"Okundu ({ms} ms, {(scanning ? "arama" : $"bölge {area[1]:0.00}-{area[3]:0.00}")}): {text}");
		}
		HandleText(text);
		return intervalMs;
	}

	static bool IsOwnWindow(IntPtr hwnd)
	{
		Native.GetWindowThreadProcessId(hwnd, out uint pid);
		return pid == (uint)Environment.ProcessId;
	}

	/** Bölgedeki, ortaya yakın satırlar yukarıdan aşağı */
	static string Extract(List<OcrLine> lines, int width)
	{
		var picked = lines.Where(l =>
		{
			float cx = (l.Box.X + l.Box.Width / 2) / width;
			return cx is >= 0.15f and <= 0.85f && TextUtil.LetterCount(l.Text) >= 2 && !TextUtil.IsSystemText(l.Text);
		});
		return TextUtil.CollapseSpaces(string.Join(" ", ReadingOrder(picked).Select(l => l.Text.Trim())));
	}

	/**
	 * Okuma sırası: aynı satırdaki parçalar (renkli ad + yazı ayrı okunabilir) soldan sağa, satırlar yukarıdan aşağı.
	 * Sadece Y'ye göre sıralayınca ad bazen yazının arkasına düşüyordu ("Nah, fuck off. Local:").
	 */
	static IEnumerable<OcrLine> ReadingOrder(IEnumerable<OcrLine> lines)
	{
		var rows = new List<List<OcrLine>>();
		foreach(var l in lines.OrderBy(l => l.Box.Y + l.Box.Height / 2))
		{
			float cy = l.Box.Y + l.Box.Height / 2;
			var row = rows.LastOrDefault();
			if(row != null && Math.Abs(row.Average(r => r.Box.Y + r.Box.Height / 2) - cy) < Math.Max(l.Box.Height, row.Max(r => r.Box.Height)) * 0.6f)
				row.Add(l);
			else
				rows.Add(new List<OcrLine> { l });
		}
		return rows.SelectMany(r => r.OrderBy(l => l.Box.X));
	}

	/**
	 * Otomatik bulma: alt yarıdaki ortalanmış en alttaki satır grubu altyazıdır.
	 * Cümle gibi görünen grup aynı yerde 3 kez görülünce okuma bölgesi oraya ayarlanır.
	 */
	string ScanSubtitle(List<OcrLine> all, int w, int h, float[] area)
	{
		var lines = all.Where(l =>
		{
			float cx = (l.Box.X + l.Box.Width / 2) / w;
			return cx is >= 0.3f and <= 0.7f && TextUtil.LetterCount(l.Text) >= 2 && !TextUtil.IsSystemText(l.Text);
		}).OrderByDescending(l => l.Box.Bottom).ToList();
		if(lines.Count == 0)
			return "";
		var group = new List<OcrLine> { lines[0] };
		foreach(var l in lines.Skip(1))
		{
			var top = group[^1].Box;
			if(top.Top - l.Box.Bottom < top.Height * 1.2f)
				group.Add(l);
			else
				break;
		}
		float Fx(float x) => area[0] + x / w * (area[2] - area[0]);
		float Fy(float y) => area[1] + y / h * (area[3] - area[1]);
		var box = new[] { Fx(group.Min(l => l.Box.Left)), Fy(group.Min(l => l.Box.Top)), Fx(group.Max(l => l.Box.Right)), Fy(group.Max(l => l.Box.Bottom)) };
		var groupText = string.Join(" ", group.Select(l => l.Text));
		int words = groupText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(wd => TextUtil.LetterCount(wd) >= 2);
		if(words >= 3 && TextUtil.LetterCount(groupText) >= 10)
			ObserveCandidate(box, group.Max(l => l.Box.Height) / h * (area[3] - area[1]));
		return TextUtil.CollapseSpaces(string.Join(" ", ReadingOrder(group).Select(l => l.Text.Trim())));
	}

	void ObserveCandidate(float[] box, float lineHeight)
	{
		lock(candidates)
			ObserveLocked(box, lineHeight);
	}

	void ObserveLocked(float[] box, float lineHeight)
	{
		candidates.Add(box);
		Log.Write($"Altyazı adayı: {box[0]:0.00},{box[1]:0.00}-{box[2]:0.00},{box[3]:0.00}");
		while(candidates.Count > 6)
			candidates.RemoveAt(0);
		var same = candidates.Where(c => Math.Abs(c[3] - box[3]) < 0.04f).ToList();
		if(same.Count < 3)
			return;
		var st = settings().Clone();
		float top = same.Min(c => c[1]);
		float bottom = same.Max(c => c[3]);
		float half = Math.Max(same.Max(c => Math.Max(0.5f - c[0], c[2] - 0.5f)) + 0.06f, 0.32f);
		st.RegionBottom = Math.Min(bottom + lineHeight * 0.8f + 0.02f, 1f);
		// Üstte iki konuşmacılı/iki satırlık altyazıya da yer kalsın
		st.RegionTop = Math.Clamp(Math.Min(top, st.RegionBottom - lineHeight * 4f) - 0.04f, 0.3f, st.RegionBottom - 0.1f);
		st.RegionWidth = Math.Clamp(half * 2f + 0.2f, 0.9f, 1f); // uzun replikler kesilmesin
		st.RegionLocked = true;
		st.Sanitize();
		Log.Write($"Altyazı yeri kilitlendi: {st.RegionTop:0.00}-{st.RegionBottom:0.00}, genişlik {st.RegionWidth:0.00}");
		candidates.Clear();
		Post(() =>
		{
			onRegionFound(st);
			overlay.ShowNotice("Altyazının yeri bulundu, okuma çerçevesi ayarlandı");
		});
	}

	void HandleText(string raw)
	{
		raw = SpeakerName.FixName(raw);
		if(SpeakerName.IsNameOnly(raw))
			return; // sadece "Lucia:" okundu: yazının kendisi daha belirmedi ya da okunamadı, bekle
		// Kısa replikler ("Hey.", "Yup.") de çevrilsin: noktalamayla biten 2+ harf yeter
		bool shortLine = TextUtil.LetterCount(raw) >= 2 && TextUtil.LooksFinished(raw) && TextUtil.Quality(raw) >= 0.9;
		if(TextUtil.LetterCount(raw) < 4 && !shortLine)
		{
			emptyCount++;
			stableCount = 0;
			lastSeenKey = null;
			if(emptyCount >= 2 && currentKey != null)
			{
				currentKey = null;
				Post(overlay.HideSubtitle);
			}
			return;
		}
		emptyCount = 0;
		var key = TextUtil.KeyOf(raw);
		if(lastSeenKey != null && TextUtil.SameLine(lastSeenKey, key))
		{
			stableCount++;
			// Okumalar arasından en temizini (eşitse en uzununu) tut
			double q = TextUtil.Quality(raw), bestQ = TextUtil.Quality(lastSeenText ?? "");
			if(q > bestQ + 0.01 || (q >= bestQ - 0.01 && raw.Length > (lastSeenText?.Length ?? 0)))
				lastSeenText = raw;
		}
		else
		{
			stableCount = 1;
			lastSeenText = raw;
		}
		lastSeenKey = key;

		if(currentKey != null && TextUtil.SameLine(currentKey, key))
			return; // bu replik zaten çevrildi/çevriliyor
		bool waitRetry = failedKey != null && TextUtil.SameLine(failedKey, key) && Now < retryAt;
		if(waitRetry)
			return;
		// Temiz okunmuş, bitmiş bir cümleyi beklemeden çevir; değilse ikinci okumayı bekle
		// Tek kelimelik okuma (oyunun "Yanıtla" gibi tuş ipuçları) cümle değilse çevrilmez
		if(raw.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 2 && !TextUtil.LooksFinished(raw))
			return;
		bool clean = TextUtil.LetterCount(raw) >= 2 && (TextUtil.Quality(raw) >= 0.97 && TextUtil.LooksFinished(raw)
			|| TextUtil.Quality(raw) >= 0.95 && raw.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 3);
		if(stableCount >= 2 || clean)
		{
			currentKey = key;
			var text = lastSeenText ?? raw;
			// Dublaj açıksa konuşanın sesini tam şimdi ölç (İngilizce replik şu an konuşuluyor)
			var sample = dubbing.SampleVoice();
			_ = Translate(key, SpeakerName.ParseAll(text), sample);
		}
	}

	async Task Translate(string key, List<SpeakerName.Split> parts, VoiceSample sample)
	{
		var results = new string[parts.Count];
		var missing = new List<int>();
		lock(cache)
			for(int i = 0; i < parts.Count; i++)
				if(!cache.TryGetValue(TextUtil.KeyOf(parts[i].Line), out results[i]))
					missing.Add(i);
		if(missing.Count > 0)
		{
			long t0 = Now;
			var r = await Api.Translate(settings().Code, missing.Select(i => parts[i].Line).ToArray());
			Log.Write($"Sunucu yanıtı {Now - t0} ms");
			if(r.Value == null)
			{
				Log.Write("Çeviri hatası: " + r.Error);
				if(r.Kind == "rejected")
					Notice("Efex Sub: " + r.Error);
				else
				{
					// Anlık ağ kopması: eski replik ekranda yanlış kalmasın, bu replik birazdan yeniden denensin
					failedKey = key;
					retryAt = Now + RetryMs;
					Post(() =>
					{
						if(currentKey == key)
						{
							currentKey = null;
							overlay.HideSubtitle();
						}
					});
				}
				return;
			}
			var trs = r.Value.Translations;
			if(trs == null || trs.Count < missing.Count || trs.Any(string.IsNullOrWhiteSpace))
			{
				Notice(r.Value.Reason == "daily_limit" ? "Bugünkü çeviri hakkın doldu" : r.Value.Message ?? "Çeviri şu an yapılamıyor");
				return;
			}
			for(int j = 0; j < missing.Count; j++)
			{
				int i = missing[j];
				results[i] = trs[j];
				var lineKey = TextUtil.KeyOf(parts[i].Line);
				lock(cache)
				{
					if(!cache.ContainsKey(lineKey))
					{
						cache[lineKey] = trs[j];
						cacheOrder.AddLast(lineKey);
						if(cacheOrder.Count > 500)
						{
							cache.Remove(cacheOrder.First!.Value);
							cacheOrder.RemoveFirst();
						}
					}
				}
			}
			failedKey = null;
		}
		Deliver(key, parts, results, sample);
	}

	void Notice(string text)
	{
		if(Now - lastNoticeAt < NoticeCooldownMs)
			return;
		lastNoticeAt = Now;
		Post(() => overlay.ShowNotice(text));
	}

	void Deliver(string key, List<SpeakerName.Split> parts, string[] trs, VoiceSample sample)
	{
		// Çevrilemeyen (okunamamış, olduğu gibi dönen) parçalar gösterilmez
		var keep = Enumerable.Range(0, parts.Count).Where(i => TextUtil.KeyOf(trs[i]) != TextUtil.KeyOf(parts[i].Line) || TextUtil.Quality(parts[i].Line) >= 0.95).ToList();
		var st0 = settings();
		if(!st0.ShowCrowd)
			keep = keep.Where(i => !parts[i].Generic).ToList();
		if(keep.Count == 0)
		{
			Log.Write($"Gösterilmedi: {string.Join(" ", parts.Select(p => p.Line))}");
			return;
		}
		parts = keep.Select(i => parts[i]).ToList();
		trs = keep.Select(i => trs[i]).ToArray();
		var source = string.Join(" ", parts.Select(p => p.Name == null ? p.Line : p.Name + ": " + p.Line));
		var shown = parts.Count == 1 ? trs[0] : string.Join("\n", parts.Select((p, i) => p.Name == null ? trs[i] : p.Name + ": " + trs[i]));
		Log.Write($"Çevrildi: {source} → {shown.Replace("\n", " | ")}");
		Post(() =>
		{
			if(currentKey != key)
				return;
			lock(recent)
			{
				if(recent.First?.Value.Source != source)
					recent.AddFirst(new RecentLine(source, shown.Replace("\n", " ")));
				while(recent.Count > 5)
					recent.RemoveLast();
			}
			if(settings().Enabled)
				overlay.ShowSubtitle(parts.Count == 1 ? parts[0].Name : null, shown);
			// Lucia/Jason az önce konuştuysa karşısındaki (Workers, Locals…) da seslendirilir: o bir sohbettir.
			// Ana karakter yokken konuşan kalabalık (sokaktaki laf atmalar) sessiz kalır.
			if(parts.Any(p => p.Name != null && !p.Generic))
				lastMainSpeakerAt = Now;
			bool conversation = Now - lastMainSpeakerAt < ConversationMs;
			var dub = parts.Select((p, i) => (trs[i], p.Name, p.Generic)).Where(d => settings().DubCrowd || conversation || !d.Generic).ToList();
			if(dub.Count > 0)
				dubbing.SpeakAll(dub, sample);
		});
	}

	/** Ayarlar değişince: otomatik bulma yeniden başlarsa eski adaylar silinir */
	public void ResetScan()
	{
		lock(candidates)
			candidates.Clear();
	}

	public void Dispose() => stop.Cancel();
}
