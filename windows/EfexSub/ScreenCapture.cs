// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): PS Remote Play penceresini bulur ve görüntüsünden bir bölgeyi yakalar.

using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace EfexSub;

/** Oyunun göründüğü pencere ve içindeki 16:9 görüntü alanı (ekran pikseli) */
public sealed record GameTarget(IntPtr Hwnd, int Pid, string ProcessName, Rectangle Video);

public static class ScreenCapture
{
	/** Desteklenen yayın uygulamaları: Sony PS Remote Play, chiaki / chiaki-ng */
	static readonly string[] processNames = { "RemotePlay", "chiaki", "chiaki-ng" };

	public static GameTarget FindGame()
	{
		// Önce öndeki pencere: PS Remote Play tam ekranda ana penceresinden farklı bir pencere kullanabilir
		var fg = Native.GetForegroundWindow();
		if(fg != IntPtr.Zero)
		{
			Native.GetWindowThreadProcessId(fg, out uint fgPid);
			try
			{
				using var p = Process.GetProcessById((int)fgPid);
				if(processNames.Any(n => n.Equals(p.ProcessName, StringComparison.OrdinalIgnoreCase)) && !Native.IsIconic(fg))
				{
					var client = ClientRect(fg);
					if(client.Width >= 320 && client.Height >= 180)
						return new GameTarget(fg, (int)fgPid, p.ProcessName, Fit16x9(client));
				}
			}
			catch
			{
			}
		}
		foreach(var name in processNames)
		{
			Process[] list;
			try
			{
				list = Process.GetProcessesByName(name);
			}
			catch
			{
				continue;
			}
			foreach(var p in list)
			{
				using(p)
				{
					var hwnd = p.MainWindowHandle;
					if(hwnd == IntPtr.Zero || !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd))
						continue;
					var client = ClientRect(hwnd);
					if(client.Width < 320 || client.Height < 180)
						continue;
					return new GameTarget(hwnd, p.Id, name, Fit16x9(client));
				}
			}
		}
		return null;
	}

	/** Pencerenin kenarlıksız iç alanı (ekran koordinatı, gerçek piksel) */
	static Rectangle ClientRect(IntPtr hwnd)
	{
		Native.GetClientRect(hwnd, out var rc);
		var pt = new Native.POINT { X = 0, Y = 0 };
		Native.ClientToScreen(hwnd, ref pt);
		return new Rectangle(pt.X, pt.Y, rc.Right - rc.Left, rc.Bottom - rc.Top);
	}

	/** Oyun görüntüsü 16:9: pencere başka orandaysa kenarlardaki siyah boşluklar hariç tutulur */
	public static Rectangle Fit16x9(Rectangle r)
	{
		double want = 16.0 / 9.0;
		double have = r.Width / (double)r.Height;
		if(Math.Abs(have - want) < 0.01)
			return r;
		if(have > want)
		{
			int w = (int)Math.Round(r.Height * want);
			return new Rectangle(r.X + (r.Width - w) / 2, r.Y, w, r.Height);
		}
		int h = (int)Math.Round(r.Width / want);
		return new Rectangle(r.X, r.Y + (r.Height - h) / 2, r.Width, h);
	}

	/** Görüntünün [l,t,r,b] oranlı bölgesini yakalar. Efex Sub'ın kendi katmanı yakalamaya girmez. */
	public static Bitmap Capture(Rectangle video, float[] area)
	{
		var rect = Rectangle.FromLTRB(
			video.X + (int)(video.Width * area[0]), video.Y + (int)(video.Height * area[1]),
			video.X + (int)(video.Width * area[2]), video.Y + (int)(video.Height * area[3]));
		if(rect.Width < 8 || rect.Height < 8)
			return null;
		var bmp = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
		try
		{
			using var g = Graphics.FromImage(bmp);
			g.CopyFromScreen(rect.Location, Point.Empty, rect.Size, CopyPixelOperation.SourceCopy);
			return bmp;
		}
		catch(Exception e)
		{
			// Ekran kilitliyken ya da UAC ekranındayken yakalama başarısız olur
			Log.Write("Yakalama hatası: " + e.Message);
			bmp.Dispose();
			return null;
		}
	}
}

static class Native
{
	[StructLayout(LayoutKind.Sequential)]
	public struct RECT { public int Left, Top, Right, Bottom; }

	[StructLayout(LayoutKind.Sequential)]
	public struct POINT { public int X, Y; }

	[StructLayout(LayoutKind.Sequential)]
	public struct SIZE { public int CX, CY; }

	[StructLayout(LayoutKind.Sequential, Pack = 1)]
	public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

	[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
	[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
	[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
	[DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT pt);
	[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
	[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
	[DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
	[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
	[DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
	[DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
	[DllImport("user32.dll", SetLastError = true)]
	public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
	[DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
	[DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
	[DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
	[DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
	[DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
	[DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);

	public const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
	public static readonly IntPtr HWND_TOPMOST = new(-1);
	public const uint SWP_NOACTIVATE = 0x0010;
	public const uint SWP_SHOWWINDOW = 0x0040;
	public const int ULW_ALPHA = 2;
	public const byte AC_SRC_OVER = 0;
	public const byte AC_SRC_ALPHA = 1;
	public const int WS_EX_LAYERED = 0x80000;
	public const int WS_EX_TRANSPARENT = 0x20;
	public const int WS_EX_TOOLWINDOW = 0x80;
	public const int WS_EX_NOACTIVATE = 0x08000000;
	public const int WS_EX_TOPMOST = 0x8;
	public const int WM_HOTKEY = 0x0312;
	public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;
}
