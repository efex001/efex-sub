// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): ortak koyu tema ve küçük arayüz yardımcıları.

using System.Reflection;

namespace EfexSub;

public static class Ui
{
	public static readonly Color Bg = Color.FromArgb(20, 22, 27);
	public static readonly Color Card = Color.FromArgb(30, 33, 40);
	public static readonly Color Text = Color.FromArgb(232, 236, 241);
	public static readonly Color Dim = Color.FromArgb(139, 149, 163);
	public static readonly Color Accent = Color.FromArgb(255, 176, 32);
	public static readonly Color Good = Color.FromArgb(110, 207, 140);
	public static readonly Color Bad = Color.FromArgb(240, 110, 100);

	public static Font Font(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style);

	static Icon icon;

	public static Icon AppIcon
	{
		get
		{
			if(icon != null)
				return icon;
			try
			{
				using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("efex.ico");
				icon = s != null ? new Icon(s) : SystemIcons.Application;
			}
			catch
			{
				icon = SystemIcons.Application;
			}
			return icon;
		}
	}

	public static void Style(Form f, string title)
	{
		f.Text = title;
		f.BackColor = Bg;
		f.ForeColor = Text;
		f.Font = Font(10f);
		f.Icon = AppIcon;
		f.StartPosition = FormStartPosition.CenterScreen;
		f.AutoScaleMode = AutoScaleMode.Dpi;
		// Ayar penceresi oyunun üstündeyken Efex Sub kendi yazısını okuyup çevirmesin
		f.HandleCreated += (_, _) => Native.SetWindowDisplayAffinity(f.Handle, Native.WDA_EXCLUDEFROMCAPTURE);
	}

	public static Label Label(string text, float size = 10f, Color? color = null, FontStyle style = FontStyle.Regular) => new()
	{
		Text = text,
		AutoSize = true,
		MaximumSize = new Size(560, 0),
		ForeColor = color ?? Text,
		Font = Font(size, style),
		Margin = new Padding(0, 4, 0, 4),
	};

	public static Button Button(string text, bool primary = false)
	{
		var b = new Button
		{
			Text = text,
			AutoSize = true,
			FlatStyle = FlatStyle.Flat,
			BackColor = primary ? Accent : Card,
			ForeColor = primary ? Color.Black : Text,
			Font = Font(10f, primary ? FontStyle.Bold : FontStyle.Regular),
			Padding = new Padding(10, 4, 10, 4),
			Margin = new Padding(0, 6, 8, 6),
			Cursor = Cursors.Hand,
		};
		b.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(58, 63, 71);
		return b;
	}

	public static CheckBox Check(string text, bool value) => new()
	{
		Text = text,
		Checked = value,
		AutoSize = true,
		ForeColor = Text,
		Font = Font(10.5f),
		Margin = new Padding(0, 6, 0, 2),
	};

	public static Label Header(string text) => new()
	{
		Text = text,
		AutoSize = true,
		ForeColor = Accent,
		Font = Font(12f, FontStyle.Bold),
		Margin = new Padding(0, 16, 0, 2),
	};

	/** Başlık + değer etiketi + kaydırıcı */
	public static (Control row, TrackBar bar) Slider(string title, int min, int max, int value, Func<int, string> fmt, Action<int> onChange)
	{
		var panel = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, MinimumSize = new Size(540, 0), Margin = new Padding(0, 4, 0, 0) };
		panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		var label = Label(title, 10f, Dim);
		var val = Label(fmt(value), 10f, Text, FontStyle.Bold);
		var bar = new TrackBar
		{
			Minimum = min,
			Maximum = max,
			Value = Math.Clamp(value, min, max),
			TickStyle = TickStyle.None,
			Dock = DockStyle.Fill,
			Height = 30,
			BackColor = Bg,
		};
		bar.ValueChanged += (_, _) =>
		{
			val.Text = fmt(bar.Value);
			onChange(bar.Value);
		};
		panel.Controls.Add(label, 0, 0);
		panel.Controls.Add(val, 1, 0);
		panel.Controls.Add(bar, 0, 1);
		panel.SetColumnSpan(bar, 2);
		return (panel, bar);
	}

	public static FlowLayoutPanel Row(params Control[] controls)
	{
		var p = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0), Dock = DockStyle.Top };
		p.Controls.AddRange(controls);
		return p;
	}
}
