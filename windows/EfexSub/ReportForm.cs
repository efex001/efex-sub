// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): son repliklerden yanlış çevrileni Efekan'ın paneline bildir.

namespace EfexSub;

public sealed class ReportForm : Form
{
	public ReportForm(string code, List<RecentLine> recent)
	{
		Ui.Style(this, "Efex Sub · Yanlış çeviri bildir");
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = MinimizeBox = false;
		AutoSize = true;
		AutoSizeMode = AutoSizeMode.GrowAndShrink;
		Padding = new Padding(24);
		TopMost = true;

		var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill };
		col.Controls.Add(Ui.Label("Yanlış çeviri mi gördün? Bildir, Efekan düzeltsin. Düzeltilen çeviri herkese doğru gider.", 10.5f));
		if(recent.Count == 0)
			col.Controls.Add(Ui.Label("Henüz gösterilen bir replik yok. Oyunda altyazı çıktıktan sonra tekrar aç.", 10f, Ui.Dim));
		foreach(var line in recent)
		{
			var text = Ui.Label($"{line.Target}\n{line.Source}", 10f, Ui.Text);
			text.MaximumSize = new Size(460, 0);
			text.Width = 460;
			var send = Ui.Button("Bildir");
			send.Click += async (_, _) =>
			{
				send.Enabled = false;
				send.Text = "Gönderiliyor…";
				bool ok = await Api.Report(code, line.Source);
				send.Text = ok ? "Bildirildi ✓" : "Gönderilemedi";
				send.Enabled = !ok;
			};
			var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 8, 0, 0), BackColor = Ui.Card, Padding = new Padding(10) };
			row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 470));
			row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
			row.Controls.Add(text, 0, 0);
			row.Controls.Add(send, 1, 0);
			col.Controls.Add(row);
		}
		var close = Ui.Button("Kapat");
		close.Click += (_, _) => Close();
		CancelButton = close;
		col.Controls.Add(close);
		Controls.Add(col);
	}
}
