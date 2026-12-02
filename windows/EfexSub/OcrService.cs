// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): Windows'un kendi metin tanıması (Windows.Media.Ocr). Ücretsiz, internetsiz, hızlı.

using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace EfexSub;

public sealed class OcrLine
{
	public string Text;
	/** Yakalanan görüntü içindeki kutu (piksel) */
	public RectangleF Box;
}

public sealed class OcrService
{
	readonly OcrEngine engine;
	public string LanguageTag { get; }
	/** İngilizce tanıma yüklü mü (değilse sistem dili ile okunur, biraz daha az doğru) */
	public bool IsEnglish => LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase);

	OcrService(OcrEngine engine)
	{
		this.engine = engine;
		LanguageTag = engine.RecognizerLanguage.LanguageTag;
	}

	/** Önce İngilizce, yoksa Windows'un dili. Hiçbiri yoksa null. */
	/** Windows'a İngilizce metin tanıma paketini kurar (yönetici izni ister, birkaç MB) */
	public static bool InstallEnglish()
	{
		try
		{
			using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe",
				"-NoProfile -ExecutionPolicy Bypass -Command \"Add-WindowsCapability -Online -Name 'Language.OCR~~~en-US~0.0.1.0'\"")
			{
				UseShellExecute = true,
				Verb = "runas",
				WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
			});
			p?.WaitForExit(5 * 60 * 1000);
			return p != null && p.ExitCode == 0;
		}
		catch(Exception e)
		{
			Log.Write("İngilizce OCR kurulamadı: " + e.Message);
			return false;
		}
	}

	public static OcrService Create()
	{
		try
		{
			OcrEngine e = null;
			var en = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l => l.LanguageTag.Equals("en-US", StringComparison.OrdinalIgnoreCase))
				?? OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
			if(en != null)
				e = OcrEngine.TryCreateFromLanguage(en);
			e ??= OcrEngine.TryCreateFromUserProfileLanguages();
			e ??= OcrEngine.AvailableRecognizerLanguages.Select(OcrEngine.TryCreateFromLanguage).FirstOrDefault(x => x != null);
			return e == null ? null : new OcrService(e);
		}
		catch(Exception ex)
		{
			Log.Write("OCR başlatılamadı: " + ex.Message);
			return null;
		}
	}

	/**
	 * clean: altyazı dışını sil — sadece parlak beyaz (yazı) ve parlak renkli (konuşan adı) pikseller siyah,
	 * gerisi beyaz olur. Arkadaki oyun görüntüsü yüzünden oluşan "•ÅÜ" gibi çöp harfleri büyük ölçüde keser.
	 */
	public async Task<List<OcrLine>> Recognize(Bitmap bmp, bool clean = false)
	{
		// Küçük yazı daha iyi okunsun: dar görüntüler büyütülür
		Bitmap work = bmp;
		float scale = 1f;
		if(bmp.Width < 1400)
		{
			scale = Math.Min(2f, 1400f / bmp.Width);
			work = new Bitmap(bmp, (int)(bmp.Width * scale), (int)(bmp.Height * scale));
		}
		try
		{
			int max = (int)OcrEngine.MaxImageDimension;
			if(work.Width > max || work.Height > max)
			{
				float s = Math.Min(max / (float)work.Width, max / (float)work.Height);
				var shrunk = new Bitmap(work, (int)(work.Width * s), (int)(work.Height * s));
				if(!ReferenceEquals(work, bmp))
					work.Dispose();
				work = shrunk;
				scale *= s;
			}
			if(clean)
			{
				if(ReferenceEquals(work, bmp))
					work = new Bitmap(bmp);
				Binarize(work);
			}
			using var soft = ToSoftwareBitmap(work);
			var result = await engine.RecognizeAsync(soft);
			var lines = new List<OcrLine>();
			foreach(var line in result.Lines)
			{
				if(line.Words.Count == 0)
					continue;
				double l = line.Words.Min(w => w.BoundingRect.X), t = line.Words.Min(w => w.BoundingRect.Y);
				double r = line.Words.Max(w => w.BoundingRect.X + w.BoundingRect.Width), b = line.Words.Max(w => w.BoundingRect.Y + w.BoundingRect.Height);
				lines.Add(new OcrLine
				{
					Text = line.Text,
					Box = new RectangleF((float)(l / scale), (float)(t / scale), (float)((r - l) / scale), (float)((b - t) / scale)),
				});
			}
			return lines;
		}
		finally
		{
			if(!ReferenceEquals(work, bmp))
				work.Dispose();
		}
	}

	public static void Binarize(Bitmap bmp)
	{
		var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
		var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
		try
		{
			int rowBytes = bmp.Width * 4;
			var row = new byte[rowBytes];
			for(int y = 0; y < bmp.Height; y++)
			{
				var ptr = data.Scan0 + y * data.Stride;
				Marshal.Copy(ptr, row, 0, rowBytes);
				for(int i = 0; i < rowBytes; i += 4)
				{
					int b = row[i], g = row[i + 1], r = row[i + 2];
					int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
					bool ink = min >= 170 || (max >= 150 && max - min >= 70); // beyaz yazı ya da renkli konuşan adı
					byte v = ink ? (byte)0 : (byte)255;
					row[i] = row[i + 1] = row[i + 2] = v;
					row[i + 3] = 255;
				}
				Marshal.Copy(row, 0, ptr, rowBytes);
			}
		}
		finally
		{
			bmp.UnlockBits(data);
		}
	}

	static SoftwareBitmap ToSoftwareBitmap(Bitmap bmp)
	{
		var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
		var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
		try
		{
			int rowBytes = bmp.Width * 4;
			var bytes = new byte[rowBytes * bmp.Height];
			for(int y = 0; y < bmp.Height; y++)
				Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * rowBytes, rowBytes);
			var buffer = CryptographicBuffer.CreateFromByteArray(bytes);
			return SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8, bmp.Width, bmp.Height, BitmapAlphaMode.Ignore);
		}
		finally
		{
			bmp.UnlockBits(data);
		}
	}
}
