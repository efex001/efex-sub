// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): ayarlar %APPDATA%\EfexSub\settings.json içinde tutulur.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace EfexSub;

public sealed class AppSettings
{
	// ---- Hesap
	public string Code { get; set; }

	// ---- Okunan bölge (oyun penceresine oranla)
	public float RegionTop { get; set; } = 0.68f;
	public float RegionBottom { get; set; } = 0.97f;
	public float RegionWidth { get; set; } = 0.76f;
	/** Altyazının yerini kendisi bulsun */
	public bool AutoRegion { get; set; } = true;
	/** Otomatik bulma bitti, bölge ayarlandı */
	public bool RegionLocked { get; set; }
	/** 0.7.4'ten önce bölge başka pencerenin yazısına kilitlenebiliyordu: bir kez yeniden aranır */
	public int ScanVersion { get; set; }

	// ---- Türkçe altyazının görünümü
	/** Türkçe altyazının oyun penceresinin altından uzaklığı (pencere yüksekliğine oranla) */
	public float SubtitleBottom { get; set; } = 0.05f;
	public int TextSize { get; set; } = 26;
	public float BackgroundAlpha { get; set; } = 0.85f;
	public bool Enabled { get; set; } = true;
	/** Yoldan geçenlerin (Local, Locals, Cop…) altyazısı da gösterilsin */
	public bool ShowCrowd { get; set; } = true;

	// ---- Dublaj (beta)
	public bool DubEnabled { get; set; }
	/** Yoldan geçenler (Local, Locals, Cop…) de seslendirilsin: kalabalık sahnede çok konuştukları için kapalı */
	public bool DubCrowd { get; set; }

	public float DubGameVolume { get; set; } = 0.25f;
	/** Karakter adı → "persona|ses" (her karakter hep aynı sesle konuşsun) */
	public Dictionary<string, string> Voices { get; set; } = new();

	[JsonIgnore] public float RegionLeft => (1f - RegionWidth) / 2f;
	[JsonIgnore] public float RegionRight => 1f - RegionLeft;
	[JsonIgnore] public bool Scanning => AutoRegion && !RegionLocked;

	public void Sanitize()
	{
		RegionTop = Math.Clamp(RegionTop, 0f, 0.95f);
		RegionBottom = Math.Clamp(RegionBottom, RegionTop + 0.05f, 1f);
		RegionWidth = Math.Clamp(RegionWidth, 0.3f, 1f);
		SubtitleBottom = Math.Clamp(SubtitleBottom, 0f, 0.6f);
		TextSize = Math.Clamp(TextSize, 14, 60);
		BackgroundAlpha = Math.Clamp(BackgroundAlpha, 0f, 1f);
		DubGameVolume = Math.Clamp(DubGameVolume, 0f, 1f);
		Voices ??= new();
	}

	public AppSettings Clone()
	{
		var c = (AppSettings)MemberwiseClone();
		c.Voices = new Dictionary<string, string>(Voices ?? new());
		return c;
	}

	// ---- Kayıt

	public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EfexSub");
	static string FilePath => Path.Combine(Folder, "settings.json");
	static readonly object fileLock = new();
	static readonly JsonSerializerOptions json = new() { WriteIndented = true };

	public static AppSettings Load()
	{
		try
		{
			lock(fileLock)
			{
				if(File.Exists(FilePath))
				{
					var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
					if(s.ScanVersion < 2)
					{
						s.ScanVersion = 2;
						if(s.AutoRegion)
							s.RegionLocked = false;
					}
					if(s.ScanVersion < 3)
					{
						// GTA 6'da uzun replikler genişti, kenarları kesiliyordu
						s.ScanVersion = 3;
						if(s.AutoRegion)
							s.RegionWidth = Math.Max(s.RegionWidth, 0.9f);
					}
					s.Sanitize();
					return s;
				}
			}
		}
		catch(Exception e)
		{
			Log.Write("Ayarlar okunamadı: " + e.Message);
		}
		return new AppSettings();
	}

	public void Save()
	{
		try
		{
			Sanitize();
			lock(fileLock)
			{
				Directory.CreateDirectory(Folder);
				var tmp = FilePath + ".tmp";
				File.WriteAllText(tmp, JsonSerializer.Serialize(this, json));
				File.Move(tmp, FilePath, true);
			}
		}
		catch(Exception e)
		{
			Log.Write("Ayarlar kaydedilemedi: " + e.Message);
		}
	}
}

/** Basit günlük: %APPDATA%\EfexSub\efex.log (sorun olursa Efekan'a gönderilir) */
public static class Log
{
	static readonly object gate = new();

	public static void Write(string msg)
	{
		try
		{
			lock(gate)
			{
				Directory.CreateDirectory(AppSettings.Folder);
				var path = Path.Combine(AppSettings.Folder, "efex.log");
				if(File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
					File.Move(path, path + ".old", true);
				File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
			}
		}
		catch
		{
			// günlük yazılamazsa uygulama durmasın
		}
	}
}
