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
		var two = SpeakerName.ParseAll("Lucia: My bad. Locals: Hey, kid, do we know you?");
		Check("iki konuşmacı", two.Count == 2 && two[0].Name == "Lucia" && two[1].Name == "Yerliler" && two[1].Line.StartsWith("Hey"), string.Join(" | ", two.Select(p => $"{p.Name}:{p.Line}")));
		var one = SpeakerName.ParseAll("Lucia: Okay. Listen: we go now.");
		Check("tek konuşmacı bölünmez", one.Count == 1 && one[0].Name == "Lucia");
		var nosp = SpeakerName.Parse(TextUtil.Clean("Locals:'l'm just trying to enjoy my vacation"));
		Check("bitişik ad", nosp.Name == "Yerliler", $"{nosp.Name}|{nosp.Line}");
		Check("çöp karakter temizliği", TextUtil.Clean("enjoy niy vacatioK•ÅÜfryou") == "enjoy niy vacatioK fryou", TextUtil.Clean("enjoy niy vacatioK•ÅÜfryou"));
		Check("gürültülü aynı replik", TextUtil.SameLine(TextUtil.KeyOf("Locals: I'm just trying to enjoy my vacation, if you don't mind..."), TextUtil.KeyOf("Locals: I'm just trying to enjoy vacationiLyou d.bn't mind...")));
		Check("beliren replik", TextUtil.SameLine(TextUtil.KeyOf("Lucia: I feel you"), TextUtil.KeyOf("Lucia: I feel you, all good.")));
		Check("farklı replik ayrılır", !TextUtil.SameLine(TextUtil.KeyOf("Lucia: I feel you, all good."), TextUtil.KeyOf("Locals: Are you kidding me?")));
		Check("bozuk ad düzeltme", SpeakerName.FixName("ILbcaI: In fact, I want it to be!").StartsWith("Local: In fact"), SpeakerName.FixName("ILbcaI: In fact, I want it to be!"));
		Check("iyi ad korunur", SpeakerName.FixName("Lucia: Hi there.") == "Lucia: Hi there." && SpeakerName.FixName("Lucas: Hi.") == "Lucas: Hi.", SpeakerName.FixName("Lucas: Hi."));
		Check("iki noktasız bozuk ad", SpeakerName.FixName("I ucia All good?") == "Lucia: All good?" && SpeakerName.FixName("lncia Yeah, you got it.") == "Lucia: Yeah, you got it.", SpeakerName.FixName("I ucia All good?"));
		Check("baştaki artık", SpeakerName.FixName("I Well, take it easy.") == "Well, take it easy." && SpeakerName.FixName("-r Real American right here.") == "Real American right here.", SpeakerName.FixName("-r Real American right here."));
		Check("normal cümle bozulmaz", SpeakerName.FixName("I need a ride.") == "I need a ride." && SpeakerName.FixName("Lucia, come on.") == "Lucia, come on.", SpeakerName.FixName("I need a ride."));
		Check("küçük harfli genel ad", SpeakerName.Parse(SpeakerName.FixName("worker: Don't even try it.")).Name == "İşçi");
		var spa = SpeakerName.ParseAll("Worker: Fuck outta my face. In Spanish: Fuck you!");
		Check("In Spanish ad değil", spa.Count == 1 && spa[0].Name == "İşçi", string.Join("|", spa.Select(p => p.Name)));
		var wk = SpeakerName.Parse(SpeakerName.FixName("Workers In Spanish: What? You need something?"));
		Check("iki noktasız kalabalık adı", wk.Name == "İşçiler" && wk.Line == "What? You need something?", $"{wk.Name}|{wk.Line}");
		Check("dil ibaresi atılır", SpeakerName.Parse("Workers: In Spanish: Crazy bitch.").Line == "Crazy bitch.");
		Check("başı bozuk aynı replik", TextUtil.SameLine(TextUtil.KeyOf("Morning, y'all."), TextUtil.KeyOf("I uc ia . Morning, y'all.")) && TextUtil.SameLine(TextUtil.KeyOf("wcgrker ; Not today, man."), TextUtil.KeyOf("Not today, man.")));
		Check("Windows etkinleştir yazısı okunmaz", TextUtil.IsSystemText("Windows'u etkinleştirin") && TextUtil.IsSystemText("Windows'u etkinlestirmek icin Ayarlar'a gidin.") && TextUtil.IsSystemText("Activate Windows") && TextUtil.IsSystemText("Go to Settings to activate Windows.") && !TextUtil.IsSystemText("Lucia: Close the windows, it's cold."));
		Check("sadece ad", SpeakerName.IsNameOnly("Lucia:") && !SpeakerName.IsNameOnly("Lucia: Hi."));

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

			// Karışık arka plan üstünde renkli ad + beyaz yazı: arka plan silinerek okunmalı
			using var noisy = new Bitmap(1400, 160, PixelFormat.Format32bppArgb);
			using(var g = Graphics.FromImage(noisy))
			{
				var rnd = new Random(7);
				for(int i = 0; i < 400; i++)
				{
					using var br = new SolidBrush(Color.FromArgb(rnd.Next(20, 150), rnd.Next(20, 150), rnd.Next(20, 150)));
					g.FillRectangle(br, rnd.Next(1400), rnd.Next(160), rnd.Next(10, 80), rnd.Next(5, 40));
				}
				g.TextRenderingHint = TextRenderingHint.AntiAlias;
				using var f = new Font("Segoe UI", 40, FontStyle.Bold, GraphicsUnit.Pixel);
				using var pink = new SolidBrush(Color.FromArgb(255, 90, 200));
				g.DrawString("Lucia:", f, pink, 150, 50);
				g.DrawString("I feel you, all good.", f, Brushes.White, 290, 50);
			}
			var cl = await ocr.Recognize(noisy, clean: true);
			var ct = TextUtil.Clean(string.Join(" ", cl.Select(l => l.Text)));
			Check("arka plansız okuma", ct.Contains("Lucia") && ct.Contains("feel you") && ct.Contains("good"), ct);
		}

		// Sunucu: geçersiz kod reddedilmeli (bağlantı ve uç nokta doğru)
		var st = await Api.Status("EFEX-SELF-TEST");
		if(st.Kind == "network")
			Skip("sunucu", "ağ yok: " + st.Error);
		else
			Check("sunucu geçersiz kodu reddediyor", st.Value == null && st.Kind == "rejected", $"{st.Kind}: {st.Error}");
	}
}
