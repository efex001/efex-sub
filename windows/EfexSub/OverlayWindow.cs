// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): oyun görüntüsünün üstünde duran şeffaf, tıklanmaz katman.
// Türkçe altyazıyı, kısa bildirimleri ve ayar sırasında turuncu okuma çerçevesini çizer.
// Ekran yakalamaya girmez (kendi yazdığımızı tekrar okumayalım).

using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace EfexSub;

public sealed class OverlayWindow : Form
{
	static readonly Color Accent = Color.FromArgb(255, 176, 32);

	AppSettings settings;
	Rectangle target = Rectangle.Empty;
	string subName, subText, notice;
	/** Ayar penceresi açıkken okunan bölge (görüntüye oranla) */
	float[] frame;
	readonly System.Windows.Forms.Timer noticeTimer = new() { Interval = 4500 };

	public OverlayWindow(AppSettings settings)
	{
		this.settings = settings;
		FormBorderStyle = FormBorderStyle.None;
		ShowInTaskbar = false;
		StartPosition = FormStartPosition.Manual;
		Text = "Efex Sub";
		noticeTimer.Tick += (_, _) =>
		{
			noticeTimer.Stop();
			notice = null;
			Render();
		};
	}

	protected override CreateParams CreateParams
	{
		get
		{
			var cp = base.CreateParams;
			cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
			return cp;
		}
	}

	protected override bool ShowWithoutActivation => true;

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		// Windows 10 2004+: katman ekran yakalamaya görünmez
		if(!Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE))
			Log.Write("Katman yakalamadan hariç tutulamadı (eski Windows?)");
	}

	public void ApplySettings(AppSettings s)
	{
		settings = s;
		Render();
	}

	/** Oyun görüntüsünün ekrandaki yeri; boşsa katman gizlenir */
	public void SetTarget(Rectangle video)
	{
		if(video == target)
		{
			// Başka pencere öne geçmiş olabilir: en üstte kal
			if(!video.IsEmpty && Visible)
				Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | Native.SWP_NOACTIVATE);
			return;
		}
		target = video;
		if(video.IsEmpty)
		{
			Hide();
			return;
		}
		if(!Visible)
			Show();
		Render();
	}

	public void ShowSubtitle(string name, string text)
	{
		subName = name;
		subText = text;
		Render();
	}

	public void HideSubtitle()
	{
		if(subText == null)
			return;
		subName = subText = null;
		Render();
	}

	public void ShowNotice(string text)
	{
		notice = text;
		noticeTimer.Stop();
		noticeTimer.Start();
		Render();
	}

	public void SetFrame(float[] area)
	{
		frame = area;
		Render();
	}

	void Render()
	{
		if(!IsHandleCreated || target.IsEmpty)
			return;
		int w = target.Width, h = target.Height;
		using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
		using(var g = Graphics.FromImage(bmp))
		{
			g.Clear(Color.Transparent);
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.TextRenderingHint = TextRenderingHint.AntiAlias;
			float k = h / 1080f; // 1080p'ye göre ölçek

			if(frame != null)
			{
				using var pen = new Pen(Accent, Math.Max(2f, 4f * k));
				g.DrawRectangle(pen, w * frame[0], h * frame[1], w * (frame[2] - frame[0]), h * (frame[3] - frame[1]));
			}
			if(settings.Enabled && !string.IsNullOrEmpty(subText))
				DrawSubtitle(g, w, h, k);
			else if(frame != null)
			{
				// Ayar sırasında örnek altyazı
				var (n, t) = (subName, subText);
				subName = null;
				subText = "Örnek: Arabaya bin, hemen gitmemiz lazım!";
				DrawSubtitle(g, w, h, k);
				(subName, subText) = (n, t);
			}
			if(!string.IsNullOrEmpty(notice))
				DrawBox(g, notice, null, w / 2f, 40f * k, w * 0.7f, 20f * k, 0.85f, top: true);
		}
		Push(bmp);
	}

	void DrawSubtitle(Graphics g, int w, int h, float k)
	{
		float size = settings.TextSize * 1.33f * k; // pt → px, 1080p ölçeğinde
		float bottom = h - h * settings.SubtitleBottom;
		DrawBox(g, subText, subName, w / 2f, bottom, w * 0.8f, size, settings.BackgroundAlpha, top: false);
	}

	/** Ortalanmış, kenarlıklı yazı kutusu. top: y kutunun üstü; değilse altı. */
	static void DrawBox(Graphics g, string text, string name, float cx, float y, float maxWidth, float px, float bgAlpha, bool top)
	{
		using var family = new FontFamily("Segoe UI");
		var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near };
		float pad = px * 0.45f;

		using var namePath = new GraphicsPath();
		if(name != null)
			namePath.AddString(name, family, (int)FontStyle.Bold, px * 0.8f, new RectangleF(0, 0, maxWidth, px * 4), fmt);
		var nameBounds = name != null ? namePath.GetBounds() : RectangleF.Empty;
		float nameH = name != null ? px * 1.05f : 0f;

		using var path = new GraphicsPath();
		path.AddString(text, family, (int)FontStyle.Bold, px, new RectangleF(0, nameH, maxWidth, px * 20), fmt);
		var b = path.GetBounds();
		float textW = Math.Max(b.Width, nameBounds.Width);
		float textH = b.Bottom - Math.Min(b.Top, name != null ? nameBounds.Top : b.Top);
		float boxW = textW + pad * 2, boxH = textH + pad * 1.6f;
		float boxTop = top ? y : y - boxH;
		float originTop = name != null ? Math.Min(b.Top, nameBounds.Top) : b.Top;

		var state = g.Save();
		g.TranslateTransform(cx - maxWidth / 2f, boxTop + pad * 0.8f - originTop);
		var box = new RectangleF(maxWidth / 2f - boxW / 2f, originTop - pad * 0.8f, boxW, boxH);
		if(bgAlpha > 0.01f)
		{
			using var bg = new SolidBrush(Color.FromArgb((int)(bgAlpha * 255), 12, 14, 18));
			using var rr = Rounded(box, px * 0.35f);
			g.FillPath(bg, rr);
		}
		// Arka plan şeffafken de okunsun: siyah kenar
		using(var outline = new Pen(Color.FromArgb(230, 0, 0, 0), Math.Max(2f, px * 0.14f)) { LineJoin = LineJoin.Round })
		{
			g.DrawPath(outline, path);
			if(name != null)
				g.DrawPath(outline, namePath);
		}
		g.FillPath(Brushes.White, path);
		if(name != null)
		{
			using var accent = new SolidBrush(Accent);
			g.FillPath(accent, namePath);
		}
		g.Restore(state);
	}

	static GraphicsPath Rounded(RectangleF r, float radius)
	{
		var p = new GraphicsPath();
		float d = radius * 2;
		p.AddArc(r.X, r.Y, d, d, 180, 90);
		p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
		p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
		p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
		p.CloseFigure();
		return p;
	}

	/** Saydamlığı koruyarak pencereye bas (UpdateLayeredWindow) */
	void Push(Bitmap bmp)
	{
		IntPtr screen = Native.GetDC(IntPtr.Zero);
		IntPtr mem = Native.CreateCompatibleDC(screen);
		IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0));
		IntPtr old = Native.SelectObject(mem, hbmp);
		try
		{
			var size = new Native.SIZE { CX = bmp.Width, CY = bmp.Height };
			var src = new Native.POINT { X = 0, Y = 0 };
			var dst = new Native.POINT { X = target.X, Y = target.Y };
			var blend = new Native.BLENDFUNCTION { BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = Native.AC_SRC_ALPHA };
			Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, Native.ULW_ALPHA);
			Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | Native.SWP_NOACTIVATE);
		}
		finally
		{
			Native.SelectObject(mem, old);
			Native.DeleteObject(hbmp);
			Native.DeleteDC(mem);
			Native.ReleaseDC(IntPtr.Zero, screen);
		}
	}

	/** Öz-test için: katmanın çizdiğini dosyaya kaydeder */
	public static Bitmap RenderPreview(AppSettings s, int w, int h, string name, string text)
	{
		var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
		using var g = Graphics.FromImage(bmp);
		g.Clear(Color.FromArgb(255, 40, 60, 80));
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.TextRenderingHint = TextRenderingHint.AntiAlias;
		float k = h / 1080f;
		DrawBox(g, text, name, w / 2f, h - h * s.SubtitleBottom, w * 0.8f, s.TextSize * 1.33f * k, s.BackgroundAlpha, top: false);
		return bmp;
	}
}
