// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): sistem tepsisinde (saatin yanında) çalışır. PS Remote Play açılınca kendiliğinden altyazıya başlar.

namespace EfexSub;

public sealed class TrayApp : ApplicationContext
{
	public static TrayApp Instance { get; private set; }

	AppSettings settings;
	readonly NotifyIcon tray;
	readonly OverlayWindow overlay;
	readonly DubbingEngine dubbing;
	SubtitleEngine engine;
	readonly HotkeyWindow hotkeys;
	readonly System.Windows.Forms.Timer statusTimer = new() { Interval = 2000 };
	SettingsForm settingsForm;
	ToolStripMenuItem subtitleItem, dubItem, statusItem;
	public OcrService Ocr { get; }

	public TrayApp()
	{
		Instance = this;
		settings = AppSettings.Load();

		// Kod yoksa (ya da artık geçersizse) önce giriş
		if(string.IsNullOrWhiteSpace(settings.Code) && !Login())
		{
			Environment.Exit(0);
			return;
		}

		Ocr = OcrService.Create();
		overlay = new OverlayWindow(settings);
		_ = overlay.Handle; // pencereyi oluştur (gizli); WinForms eşitleme bağlamı da böylece kurulur
		dubbing = new DubbingEngine(() => settings, s => s.Save());
		dubbing.Refresh();

		tray = new NotifyIcon { Icon = Ui.AppIcon, Text = "Efex Sub", Visible = true, ContextMenuStrip = BuildMenu() };
		tray.DoubleClick += (_, _) => OpenSettings();

		hotkeys = new HotkeyWindow();
		hotkeys.Register(1, Native.MOD_CONTROL | Native.MOD_ALT, Keys.S, ToggleSubtitles);
		hotkeys.Register(2, Native.MOD_CONTROL | Native.MOD_ALT, Keys.D, ToggleDub);
		hotkeys.Register(3, Native.MOD_CONTROL | Native.MOD_ALT, Keys.A, OpenSettings);

		engine = new SubtitleEngine(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext(), overlay, Ocr, dubbing,
			() => settings, OnRegionFound);
		engine.Start();

		statusTimer.Tick += (_, _) =>
		{
			var status = engine?.Status ?? "";
			statusItem.Text = status;
			var tip = $"Efex Sub · {status}";
			tray.Text = tip.Length > 63 ? tip[..63] : tip;
		};
		statusTimer.Start();
		Application.ApplicationExit += (_, _) => Shutdown();

		if(Ocr == null)
			MessageBox.Show("Windows'un metin tanıma özelliği bu bilgisayarda kullanılamıyor.\n\nAyarlar → Saat ve dil → Dil bölümünden İngilizce (ABD) dilini ekle, sonra Efex Sub'ı yeniden aç.",
				"Efex Sub", MessageBoxButtons.OK, MessageBoxIcon.Warning);
		else if(!Ocr.IsEnglish)
			Log.Write("İngilizce OCR yok, kullanılan: " + Ocr.LanguageTag);

		tray.ShowBalloonTip(5000, "Efex Sub çalışıyor",
			"PS Remote Play'i açıp PS5'e bağlan, Türkçe altyazı kendiliğinden başlar. Ayarlar için saatin yanındaki Efex Sub simgesine sağ tıkla.", ToolTipIcon.Info);

		_ = CheckUpdateLater();
	}

	async Task CheckUpdateLater()
	{
		await Task.Delay(4000);
		await UpdateChecker.CheckAndPrompt(quiet: true);
	}

	bool Login()
	{
		using var f = new LoginForm(settings.Code);
		if(f.ShowDialog() != DialogResult.OK)
			return false;
		settings.Code = f.Code;
		settings.Save();
		return true;
	}

	ContextMenuStrip BuildMenu()
	{
		var menu = new ContextMenuStrip { Font = Ui.Font(10f) };
		var title = new ToolStripMenuItem($"Efex Sub {Api.VersionName}") { Enabled = false };
		statusItem = new ToolStripMenuItem("Başlatılıyor…") { Enabled = false };
		subtitleItem = new ToolStripMenuItem("Türkçe altyazı", null, (_, _) => ToggleSubtitles()) { Checked = settings.Enabled, ShortcutKeyDisplayString = "Ctrl+Alt+S" };
		dubItem = new ToolStripMenuItem("Türkçe dublaj (beta)", null, (_, _) => ToggleDub()) { Checked = settings.DubEnabled, ShortcutKeyDisplayString = "Ctrl+Alt+D" };
		menu.Items.Add(title);
		menu.Items.Add(statusItem);
		menu.Items.Add(new ToolStripSeparator());
		menu.Items.Add(subtitleItem);
		menu.Items.Add(dubItem);
		menu.Items.Add(new ToolStripMenuItem("Ayarlar…", null, (_, _) => OpenSettings()) { ShortcutKeyDisplayString = "Ctrl+Alt+A" });
		menu.Items.Add(new ToolStripMenuItem("Yanlış çeviri bildir…", null, (_, _) => OpenReport()));
		menu.Items.Add(new ToolStripSeparator());
		menu.Items.Add(new ToolStripMenuItem("Güncellemeleri denetle", null, async (_, _) => await UpdateChecker.CheckAndPrompt(quiet: false)));
		menu.Items.Add(new ToolStripMenuItem("Sorun kaydını aç", null, (_, _) => OpenLogFolder()));
		menu.Items.Add(new ToolStripMenuItem("Çıkış", null, (_, _) => Application.Exit()));
		return menu;
	}

	void ApplySettings(AppSettings s)
	{
		settings = s;
		overlay.ApplySettings(s);
		subtitleItem.Checked = s.Enabled;
		dubItem.Checked = s.DubEnabled;
		dubbing.Refresh();
		if(!s.Enabled)
			overlay.HideSubtitle();
	}

	void ToggleSubtitles()
	{
		var s = settings.Clone();
		s.Enabled = !s.Enabled;
		s.Save();
		ApplySettings(s);
		overlay.ShowNotice(s.Enabled ? "Türkçe altyazı açık" : "Türkçe altyazı kapalı");
	}

	void ToggleDub()
	{
		var s = settings.Clone();
		s.DubEnabled = !s.DubEnabled;
		s.Save();
		ApplySettings(s);
		overlay.ShowNotice(s.DubEnabled ? "Türkçe dublaj (beta) açık" : "Türkçe dublaj kapalı");
	}

	void OnRegionFound(AppSettings found)
	{
		// Ayar penceresi açıkken kullanıcının ayarını ezme
		if(settingsForm != null && !settingsForm.IsDisposed)
			return;
		var s = settings.Clone();
		s.RegionTop = found.RegionTop;
		s.RegionBottom = found.RegionBottom;
		s.RegionWidth = found.RegionWidth;
		s.RegionLocked = true;
		s.Save();
		ApplySettings(s);
	}

	void OpenSettings()
	{
		if(settingsForm != null && !settingsForm.IsDisposed)
		{
			settingsForm.Activate();
			return;
		}
		settingsForm = new SettingsForm(settings,
			onPreview: s =>
			{
				overlay.ApplySettings(s);
				overlay.SetFrame(s.Scanning ? new[] { 0.04f, 0.45f, 0.96f, 0.99f } : new[] { s.RegionLeft, s.RegionTop, s.RegionRight, s.RegionBottom });
			},
			onSave: s =>
			{
				// Pencere açıkken dublajın yeni öğrendiği karakter sesleri kaybolmasın
				// (sıfırla'ya basıldıysa liste boş gelir ve boş kalır)
				if(s.Voices.Count > 0)
					foreach(var kv in settings.Voices)
						s.Voices.TryAdd(kv.Key, kv.Value);
				s.Code = settings.Code;
				s.Save();
				ApplySettings(s);
				engine.ResetScan();
			},
			onLogout: Logout);
		settingsForm.FormClosed += (_, _) =>
		{
			overlay.SetFrame(null);
			overlay.ApplySettings(settings);
		};
		settingsForm.Show();
		settingsForm.Activate();
	}

	void OpenReport()
	{
		using var f = new ReportForm(settings.Code, engine.Recent());
		f.ShowDialog();
	}

	void Logout()
	{
		engine.Paused = true;
		var s = settings.Clone();
		s.Code = null;
		s.Save();
		settings = s;
		if(!Login())
		{
			Application.Exit();
			return;
		}
		engine.Paused = false;
	}

	static void OpenLogFolder()
	{
		Directory.CreateDirectory(AppSettings.Folder);
		System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppSettings.Folder) { UseShellExecute = true });
	}

	bool shutDown;

	void Shutdown()
	{
		if(shutDown)
			return;
		shutDown = true;
		statusTimer.Stop();
		engine?.Dispose();
		dubbing?.Dispose();
		hotkeys?.Dispose();
		if(tray != null)
		{
			tray.Visible = false;
			tray.Dispose();
		}
	}
}

/** Ctrl+Alt+… kısayolları: oyun öndeyken de çalışır */
sealed class HotkeyWindow : NativeWindow, IDisposable
{
	readonly Dictionary<int, Action> actions = new();

	public HotkeyWindow() => CreateHandle(new CreateParams());

	public void Register(int id, uint modifiers, Keys key, Action action)
	{
		if(Native.RegisterHotKey(Handle, id, modifiers | Native.MOD_NOREPEAT, (uint)key))
			actions[id] = action;
		else
			Log.Write($"Kısayol kaydedilemedi: {key} (başka bir uygulama kullanıyor olabilir)");
	}

	protected override void WndProc(ref Message m)
	{
		if(m.Msg == Native.WM_HOTKEY && actions.TryGetValue(m.WParam.ToInt32(), out var a))
			a();
		base.WndProc(ref m);
	}

	public void Dispose()
	{
		foreach(var id in actions.Keys)
			Native.UnregisterHotKey(Handle, id);
		DestroyHandle();
	}
}
