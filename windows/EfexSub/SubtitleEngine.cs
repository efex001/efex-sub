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
	const int IntervalMs = 350;
	const int RetryMs = 2500;
	const int NoticeCooldownMs = 60_000;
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
		var lines = await ocr.Recognize(bmp);
		long ms = Now - started;
		intervalMs = (int)(intervalMs * 0.8 + Math.Clamp(ms * 1.5, IntervalMs, 900) * 0.2);
		var text = scanning ? ScanSubtitle(lines, bmp.Width, bmp.Height, area) : Extract(lines, bmp.Width);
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
			return cx is >= 0.15f and <= 0.85f && TextUtil.LetterCount(l.Text) >= 2;
		}).OrderBy(l => l.Box.Y);
		return TextUtil.CollapseSpaces(string.Join(" ", picked.Select(l => l.Text.Trim())));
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
			return cx is >= 0.3f and <= 0.7f && TextUtil.LetterCount(l.Text) >= 2;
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
		return TextUtil.CollapseSpaces(string.Join(" ", group.OrderBy(l => l.Box.Top).Select(l => l.Text.Trim())));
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
		st.RegionWidth = Math.Clamp(half * 2f, 0.6f, 1f);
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
		if(TextUtil.LetterCount(raw) < 4)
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
		if(lastSeenKey != null && TextUtil.Similar(lastSeenKey, key))
		{
			stableCount++;
			// Okumalar arasından en uzun olanı (genelde en eksiksiz) tut
			if(raw.Length > (lastSeenText?.Length ?? 0))
				lastSeenText = raw;
		}
		else
		{
			stableCount = 1;
			lastSeenText = raw;
		}
		lastSeenKey = key;

		bool waitRetry = failedKey != null && TextUtil.Similar(failedKey, key) && Now < retryAt;
		if(stableCount >= 2 && !waitRetry && (currentKey == null || !TextUtil.Similar(currentKey, key)))
		{
			currentKey = key;
			var text = lastSeenText ?? raw;
			// Dublaj açıksa konuşanın sesini tam şimdi ölç (İngilizce replik şu an konuşuluyor)
			var sample = dubbing.SampleVoice();
			_ = Translate(key, SpeakerName.Parse(text), sample);
		}
	}

	async Task Translate(string key, SpeakerName.Split speaker, VoiceSample sample)
	{
		var lineKey = TextUtil.KeyOf(speaker.Line);
		string cached;
		lock(cache)
			cache.TryGetValue(lineKey, out cached);
		if(cached != null)
		{
			Deliver(key, cached, speaker, sample);
			return;
		}
		var r = await Api.Translate(settings().Code, new[] { speaker.Line });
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
		var tr = r.Value.Translations.FirstOrDefault();
		if(tr != null)
		{
			lock(cache)
			{
				if(!cache.ContainsKey(lineKey))
				{
					cache[lineKey] = tr;
					cacheOrder.AddLast(lineKey);
					if(cacheOrder.Count > 500)
					{
						cache.Remove(cacheOrder.First!.Value);
						cacheOrder.RemoveFirst();
					}
				}
			}
			failedKey = null;
			Deliver(key, tr, speaker, sample);
		}
		else
			Notice(r.Value.Reason == "daily_limit" ? "Bugünkü çeviri hakkın doldu" : r.Value.Message ?? "Çeviri şu an yapılamıyor");
	}

	void Notice(string text)
	{
		if(Now - lastNoticeAt < NoticeCooldownMs)
			return;
		lastNoticeAt = Now;
		Post(() => overlay.ShowNotice(text));
	}

	void Deliver(string key, string tr, SpeakerName.Split speaker, VoiceSample sample)
	{
		Log.Write($"Çevrildi: {speaker.Line} → {tr}");
		Post(() =>
		{
			if(currentKey != key)
				return;
			lock(recent)
			{
				if(recent.First?.Value.Source != speaker.Line)
					recent.AddFirst(new RecentLine(speaker.Line, tr));
				while(recent.Count > 5)
					recent.RemoveLast();
			}
			if(settings().Enabled)
				overlay.ShowSubtitle(speaker.Name, tr);
			dubbing.Speak(tr, sample, speaker.Name, speaker.Generic);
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
