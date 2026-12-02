// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): derlemeden sonra GitHub'daki Windows makinesinde çalışan öz-test.
// EfexSub.exe --selftest sonuc.txt

using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace EfexSub;

static class SelfTest
{
	static readonly List<string> report = new();
	static int failures;

	static void Check(string name, bool ok, string detail = "")
	{
		report.Add($"{(ok ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? " — " + detail : "")}");
		if(!ok)
			failures++;
	}

	static void Skip(string name, string why) => report.Add($"SKIP {name} — {why}");

	public static int Run(string outPath)
	{
		try
		{
			RunAll().GetAwaiter().GetResult();
		}
		catch(Exception e)
		{
			Check("beklenmeyen hata", false, e.ToString());
		}
		report.Add(failures == 0 ? "SONUÇ: hepsi geçti" : $"SONUÇ: {failures} hata");
		File.WriteAllLines(outPath, report);
		return failures == 0 ? 0 : 1;
	}

	static async Task RunAll()
	{
		Check("sürüm gömülü", Api.VersionCode > 0 && Api.VersionName != "0.0.0", $"{Api.VersionName} ({Api.VersionCode})");
		Check("cihaz kimliği", Api.DeviceId.StartsWith("win-") && Api.DeviceId.Length == 20, Api.DeviceId);

		// Metin
		Check("KeyOf", TextUtil.KeyOf("Get in, NOW!") == "get in now");
		Check("Similar: OCR farkı", TextUtil.Similar(TextUtil.KeyOf("Get in the car, we need to go."), TextUtil.KeyOf("Get in the car. we need to qo")));
		Check("Similar: farklı replik", !TextUtil.Similar(TextUtil.KeyOf("Get in the car."), TextUtil.KeyOf("Where is the money?")));
		var a = SpeakerName.Parse("LUCIA: Get in the car.");
		Check("konuşan adı", a.Name == "Lucia" && a.Line == "Get in the car." && !a.Generic, $"{a.Name}|{a.Line}");
		var b = SpeakerName.Parse("Cop: Hands up!");
		Check("genel ad Türkçe", b.Name == "Polis" && b.Generic, $"{b.Name}");
		var c = SpeakerName.Parse("Listen: we need to go.");
		Check("ad sanılmayan kelime", c.Name == null);

		// Görüntü alanı
		var fit = ScreenCapture.Fit16x9(new Rectangle(0, 0, 1920, 1200));
		Check("16:9 alan", fit == new Rectangle(0, 60, 1920, 1080), fit.ToString());

		// Ses analizi: 120 Hz sesli işaret
		var x = new float[8000];
		for(int i = 0; i < x.Length; i++)
		{
			double t = i / 8000.0;
			x[i] = (float)(0.3 * Math.Sin(2 * Math.PI * 120 * t) + 0.15 * Math.Sin(2 * Math.PI * 240 * t) + 0.08 * Math.Sin(2 * Math.PI * 360 * t));
		}
		var v = AudioAnalyzer.AnalyzeSamples(x);
		Check("ses kalınlığı ölçümü", Math.Abs(v.PitchHz - 120) < 8 && v.Voiced > 0.8f, $"{v.PitchHz:F1} Hz, sesli {v.Voiced:P0}");
		Check("ses grubu", DubbingEngine.PersonaFor(120) == "man_mid" && DubbingEngine.PersonaFor(210) == "woman_mid");

		// Ayarlar
		var s = new AppSettings { Code = "EFEX-TEST-0000", TextSize = 99 };
		s.Sanitize();
		Check("ayar sınırları", s.TextSize == 60);

		// Katman çizimi
		using(var prev = OverlayWindow.RenderPreview(new AppSettings(), 1280, 720, "Lucia", "Arabaya bin, hemen gitmemiz lazım!"))
		{
			var p = prev.GetPixel(640, 720 - 60);
			prev.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath("x")) ?? ".", "selftest-overlay.png"), ImageFormat.Png);
			Check("altyazı çizimi", p.ToArgb() != Color.FromArgb(255, 40, 60, 80).ToArgb(), p.ToString());
		}

		// Metin tanıma
		var ocr = OcrService.Create();
		if(ocr == null)
			Skip("metin tanıma", "bu Windows'ta OCR dili yok (sunucu sürümü olabilir)");
		else
		{
			using var bmp = new Bitmap(1400, 160, PixelFormat.Format32bppArgb);
			using(var g = Graphics.FromImage(bmp))
			{
				g.Clear(Color.FromArgb(30, 40, 50));
				g.TextRenderingHint = TextRenderingHint.AntiAlias;
				g.SmoothingMode = SmoothingMode.AntiAlias;
				using var f = new Font("Segoe UI", 40, FontStyle.Bold, GraphicsUnit.Pixel);
				g.DrawString("Get in the car, we need to go.", f, Brushes.White, 200, 50);
			}
			var lines = await ocr.Recognize(bmp);
			var text = string.Join(" ", lines.Select(l => l.Text));
			Check($"metin tanıma ({ocr.LanguageTag})", text.Contains("car", StringComparison.OrdinalIgnoreCase) && text.Contains("need", StringComparison.OrdinalIgnoreCase), text);
			var box = lines.FirstOrDefault()?.Box ?? RectangleF.Empty;
			Check("satır kutusu", box.X > 150 && box.X < 260 && box.Y > 30 && box.Y < 80, box.ToString());
		}

		// Sunucu: geçersiz kod reddedilmeli (bağlantı ve uç nokta doğru)
		var st = await Api.Status("EFEX-SELF-TEST");
		if(st.Kind == "network")
			Skip("sunucu", "ağ yok: " + st.Error);
		else
			Check("sunucu geçersiz kodu reddediyor", st.Value == null && st.Kind == "rejected", $"{st.Kind}: {st.Error}");
	}
}
