// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): ayarlar. Değişiklikler oyunun üstünde hemen görünür (turuncu çerçeve + örnek altyazı).

namespace EfexSub;

public sealed class SettingsForm : Form
{
	readonly AppSettings original;
	readonly AppSettings current;
	readonly Action<AppSettings> onPreview;
	readonly Action<AppSettings> onSave;
	readonly Action onLogout;
	readonly List<Action> refreshers = new();
	bool loading = true;
	bool saved;

	Label autoInfo, quota, testResult, voicesInfo;
	CheckBox autoCheck;

	public SettingsForm(AppSettings settings, Action<AppSettings> onPreview, Action<AppSettings> onSave, Action onLogout)
	{
		original = settings.Clone();
		current = settings.Clone();
		this.onPreview = onPreview;
		this.onSave = onSave;
		this.onLogout = onLogout;

		Ui.Style(this, "Efex Sub · Ayarlar");
		FormBorderStyle = FormBorderStyle.Sizable;
		MinimizeBox = true;
		MaximizeBox = false;
		Size = new Size(620, 820);
		MinimumSize = new Size(520, 500);
		TopMost = true;

		var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(24, 12, 24, 12) };
		var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Top };
		scroll.Controls.Add(col);
		void Add(Control c) => col.Controls.Add(c);

		// ---- Türkçe altyazı
		Add(Ui.Header("Türkçe altyazı"));
		Add(Ui.Label("Turuncu çerçeve okunan bölge: oyunun İngilizce altyazısı çerçevenin içinde kalmalı. Ayarlar oyunun üstünde anında görünür.", 9.5f, Ui.Dim));
		Add(Check("Türkçe altyazı açık", () => current.Enabled, v => current.Enabled = v));
		Add(Check("Yoldan geçenlerin (Local, Locals…) altyazısını da göster", () => current.ShowCrowd, v => current.ShowCrowd = v));

		autoCheck = Check("Altyazının yerini otomatik bul", () => current.AutoRegion, v =>
		{
			current.AutoRegion = v;
			if(v)
				current.RegionLocked = false;
		});
		Add(autoCheck);
		autoInfo = Ui.Label("", 9.5f, Ui.Dim);
		refreshers.Add(() => autoInfo.Text =
			!current.AutoRegion ? "Kapalı: aşağıdaki çerçeve ayarları kullanılır."
			: current.RegionLocked ? "Altyazının yeri bulundu ve ayarlandı. Başka oyuna geçtiysen \"Yeniden bul\"a bas."
			: "Oyunda ilk altyazılar çıkınca yeri kendiliğinden bulunur, sonra çerçeve ona göre ayarlanır.");
		var refind = Ui.Button("Yeniden bul");
		refind.Click += (_, _) =>
		{
			current.AutoRegion = true;
			current.RegionLocked = false;
			Changed();
		};
		Add(Ui.Row(refind, autoInfo));

		Add(Slider("Okunan bölgenin üstü (ekranın üstünden)", 0, 95, () => (int)Math.Round(current.RegionTop * 100), v =>
		{
			current.RegionTop = v / 100f;
			if(current.RegionBottom < current.RegionTop + 0.05f)
				current.RegionBottom = current.RegionTop + 0.05f;
		}, manualRegion: true));
		Add(Slider("Okunan bölgenin altı", 5, 100, () => (int)Math.Round(current.RegionBottom * 100), v =>
		{
			current.RegionBottom = v / 100f;
			if(current.RegionTop > current.RegionBottom - 0.05f)
				current.RegionTop = current.RegionBottom - 0.05f;
		}, manualRegion: true));
		Add(Slider("Okunan bölgenin genişliği", 30, 100, () => (int)Math.Round(current.RegionWidth * 100), v => current.RegionWidth = v / 100f, manualRegion: true));
		Add(Slider("Türkçe altyazının alttan yüksekliği", 0, 60, () => (int)Math.Round(current.SubtitleBottom * 100), v => current.SubtitleBottom = v / 100f));
		Add(Slider("Yazı boyutu", 14, 60, () => current.TextSize, v => current.TextSize = v, fmt: v => v.ToString()));
		Add(Slider("Arka plan koyuluğu", 0, 100, () => (int)Math.Round(current.BackgroundAlpha * 100), v => current.BackgroundAlpha = v / 100f));
		var standard = Ui.Button("Standart ayarlar");
		standard.Click += (_, _) =>
		{
			var d = new AppSettings();
			current.RegionTop = d.RegionTop;
			current.RegionBottom = d.RegionBottom;
			current.RegionWidth = d.RegionWidth;
			current.SubtitleBottom = d.SubtitleBottom;
			current.TextSize = d.TextSize;
			current.BackgroundAlpha = d.BackgroundAlpha;
			current.AutoRegion = true;
			current.RegionLocked = false;
			Changed();
		};
		Add(standard);

		// ---- Dublaj
		var dubHeader = Ui.Row(Ui.Header("Türkçe dublaj"), new Label
		{
			Text = "BETA",
			AutoSize = true,
			BackColor = Ui.Accent,
			ForeColor = Color.Black,
			Font = Ui.Font(8f, FontStyle.Bold),
			Padding = new Padding(5, 1, 5, 1),
			Margin = new Padding(8, 20, 0, 0),
		});
		Add(dubHeader);
		Add(Ui.Label("Karakterler, orijinal seslerine benzeyen Türkçe seslerle konuşur. Konuşurken PS Remote Play'in sesi kısılır.", 9.5f, Ui.Dim));
		Add(Check("Dublajı aç", () => current.DubEnabled, v => current.DubEnabled = v));
		Add(Check("Yoldan geçenleri her zaman seslendir (Lucia/Jason ile konuşanlar zaten seslendirilir)", () => current.DubCrowd, v => current.DubCrowd = v));
		Add(Slider("Dublaj sırasında oyun sesi", 0, 100, () => (int)Math.Round(current.DubGameVolume * 100), v => current.DubGameVolume = v / 100f));
		voicesInfo = Ui.Label("", 9.5f, Ui.Dim);
		refreshers.Add(() => voicesInfo.Text = $"Ses verilen karakter: {current.Voices.Count}");
		var resetVoices = Ui.Button("Karakter seslerini sıfırla");
		resetVoices.Click += (_, _) =>
		{
			current.Voices.Clear();
			Changed();
		};
		Add(Ui.Row(resetVoices, voicesInfo));

		// ---- Hesap
		Add(Ui.Header("Hesap ve bağlantı"));
		quota = Ui.Label("Bugün kalan çeviri hakkı: yükleniyor…", 10f);
		Add(quota);
		var test = Ui.Button("Bağlantıyı test et");
		test.Click += async (_, _) => await RunTest(test);
		var logout = Ui.Button("Kodu değiştir");
		logout.Click += (_, _) =>
		{
			if(MessageBox.Show(this, "Bu bilgisayardaki kod silinsin ve yeni kod istensin mi?", "Efex Sub", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
			{
				Close();
				onLogout();
			}
		};
		Add(Ui.Row(test, logout));
		testResult = Ui.Label("", 10f);
		testResult.Visible = false;
		Add(testResult);
		if(TrayApp.Instance?.Ocr is { IsEnglish: false })
		{
			Add(Ui.Label("Metin tanıma şu an Windows'un diliyle çalışıyor. İngilizce paketi kurulursa oyun altyazıları daha doğru okunur.", 9.5f, Ui.Accent));
			// Düğme kapatılmaz (koyu temada kapalı düğmenin yazısı okunmuyordu); durum yanındaki yazıda
			var install = Ui.Button("İngilizce metin tanımayı kur", primary: true);
			var installState = Ui.Label("", 9.5f, Ui.Dim);
			bool installing = false;
			install.Click += async (_, _) =>
			{
				if(installing)
					return;
				installing = true;
				installState.ForeColor = Ui.Text;
				installState.Text = "Kuruluyor… Windows \"Evet\" diye sorarsa onayla. Birkaç dakika sürebilir.";
				bool ok = await Task.Run(OcrService.InstallEnglish);
				installing = false;
				installState.ForeColor = ok ? Ui.Good : Ui.Bad;
				installState.Text = ok ? "Kuruldu ✓ Efex Sub'dan çıkıp yeniden aç." : "Kurulamadı: izin verilmedi ya da internet yok. Tekrar dene.";
			};
			Add(Ui.Row(install, installState));
		}

		Add(Ui.Label("Kısayollar: Ctrl+Alt+S altyazı aç/kapat · Ctrl+Alt+D dublaj aç/kapat · Ctrl+Alt+A bu pencere", 9f, Ui.Dim));
		Add(Ui.Label($"Efex Sub {Api.VersionName} (Windows) · prod. by Efekan Uçan · Momiji/chiaki tabanlı Efex Sub'ın kardeşi · AGPL-3.0", 8.5f, Ui.Dim));

		// ---- Alt düğmeler
		var save = Ui.Button("Kaydet", primary: true);
		save.Click += (_, _) =>
		{
			saved = true;
			current.Sanitize();
			onSave(current.Clone());
			Close();
		};
		var cancel = Ui.Button("İptal");
		cancel.Click += (_, _) => Close();
		var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(20, 8, 20, 12), BackColor = Ui.Card };
		bottom.Controls.Add(save);
		bottom.Controls.Add(cancel);

		Controls.Add(scroll);
		Controls.Add(bottom);
		AcceptButton = save;
		CancelButton = cancel;

		loading = false;
		Changed();
		_ = LoadQuota();
	}

	protected override void OnFormClosed(FormClosedEventArgs e)
	{
		base.OnFormClosed(e);
		if(!saved)
			onPreview(original); // iptal: eski hâline dön
	}

	void Changed()
	{
		loading = true;
		foreach(var r in refreshers)
			r();
		loading = false;
		onPreview(current.Clone());
	}

	CheckBox Check(string text, Func<bool> get, Action<bool> set)
	{
		var c = Ui.Check(text, get());
		c.CheckedChanged += (_, _) =>
		{
			if(loading)
				return;
			set(c.Checked);
			Changed();
		};
		refreshers.Add(() => c.Checked = get());
		return c;
	}

	Control Slider(string title, int min, int max, Func<int> get, Action<int> set, bool manualRegion = false, Func<int, string> fmt = null)
	{
		var (row, bar) = Ui.Slider(title, min, max, get(), fmt ?? (v => "%" + v), v =>
		{
			if(loading)
				return;
			set(v);
			// Çerçeveyi elle ayarlamak otomatik bulmayı kapatır
			if(manualRegion)
				current.AutoRegion = false;
			Changed();
		});
		refreshers.Add(() =>
		{
			int v = Math.Clamp(get(), min, max);
			if(bar.Value != v)
				bar.Value = v;
		});
		return row;
	}

	static string QuotaText(AccountStatus s) =>
		$"Bugün kalan çeviri hakkı: %{s.RemainingPercent} (yaklaşık {s.RemainingLines:N0} replik) · gece yarısı yenilenir";

	async Task LoadQuota()
	{
		var r = await Api.Status(current.Code);
		if(IsDisposed)
			return;
		quota.Text = r.Value != null ? QuotaText(r.Value) : "Bugün kalan çeviri hakkı: öğrenilemedi (bağlantıyı test et)";
	}

	async Task RunTest(Button button)
	{
		button.Enabled = false;
		testResult.Visible = true;
		testResult.ForeColor = Ui.Text;
		testResult.Text = "Test ediliyor…";
		var lines = new List<string>();
		var st = await Api.Status(current.Code);
		var s = st.Value;
		if(s != null)
		{
			lines.Add($"✓ İnternet ve sunucu çalışıyor ({s.Ms} ms)");
			lines.Add($"✓ Kod geçerli: {s.Name}");
			var tr = await Api.Translate(current.Code, new[] { "Get in the car, we need to go." });
			var t = tr.Value?.Translations.FirstOrDefault();
			lines.Add(t != null ? $"✓ Çeviri çalışıyor: \"{t}\""
				: tr.Value?.Reason == "daily_limit" ? "✗ Bugünkü çeviri hakkı dolmuş, gece yarısı yenilenir"
				: $"✗ Çeviri yapılamadı: {tr.Value?.Message ?? tr.Error ?? "bilinmeyen hata"}");
			quota.Text = QuotaText(s);
		}
		else if(st.Kind == "network")
			lines.Add("✗ Sunucuya ulaşılamadı. Bilgisayarın internete bağlı olduğunu kontrol et.");
		else if(st.Kind == "rejected")
		{
			lines.Add("✓ İnternet ve sunucu çalışıyor");
			lines.Add("✗ Kod: " + st.Error);
		}
		else
			lines.Add("✗ Sunucu hata verdi: " + st.Error);

		var game = ScreenCapture.FindGame();
		lines.Add(game != null ? $"✓ PS Remote Play bulundu ({game.Video.Width}×{game.Video.Height})" : "✗ PS Remote Play penceresi bulunamadı: uygulamayı aç ve PS5'e bağlan");
		var ocr = TrayApp.Instance?.Ocr;
		lines.Add(ocr == null ? "✗ Windows metin tanıma kullanılamıyor"
			: ocr.IsEnglish ? "✓ Metin tanıma: İngilizce" : $"! Metin tanıma: {ocr.LanguageTag} (İngilizce paketi yüklenirse daha doğru okur)");
		lines.Add($"Efex Sub {Api.VersionName} (Windows)" + (s != null ? $" · sunucu {s.ServerVersion}" : ""));
		if(!IsDisposed)
		{
			testResult.Text = string.Join(Environment.NewLine, lines);
			button.Enabled = true;
		}
	}
}
