// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): arkadaş kodu girişi.

namespace EfexSub;

public sealed class LoginForm : Form
{
	readonly TextBox codeBox;
	readonly Label error;
	readonly Button login;
	public string Code { get; private set; }
	public AccountStatus Account { get; private set; }

	public LoginForm(string current = null)
	{
		Ui.Style(this, "Efex Sub · Giriş");
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = MinimizeBox = false;
		AutoSize = true;
		AutoSizeMode = AutoSizeMode.GrowAndShrink;
		Padding = new Padding(28);

		var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
		var logo = new Label { Text = "Efex Sub", AutoSize = true, Font = Ui.Font(28f, FontStyle.Bold), ForeColor = Ui.Text, Margin = new Padding(0) };
		var by = Ui.Label("PROD. BY EFEKAN UÇAN", 8.5f, Ui.Dim);
		var info = Ui.Label("PS5 oyunlarında İngilizce konuşmaları anında Türkçe altyazıyla görürsün.\nEfekan'ın verdiği arkadaş kodunu yaz:", 10.5f, Ui.Text);
		info.Margin = new Padding(0, 18, 0, 8);
		codeBox = new TextBox
		{
			Text = current ?? "",
			PlaceholderText = "EFEX-XXXX-XXXX",
			CharacterCasing = CharacterCasing.Upper,
			Font = Ui.Font(16f, FontStyle.Bold),
			Width = 340,
			BackColor = Ui.Card,
			ForeColor = Ui.Text,
			BorderStyle = BorderStyle.FixedSingle,
		};
		error = Ui.Label("", 10f, Ui.Bad);
		login = Ui.Button("Giriş", primary: true);
		login.Click += async (_, _) => await TryLogin();
		AcceptButton = login;
		layout.Controls.AddRange(new Control[] { logo, by, info, codeBox, error, login });
		Controls.Add(layout);
	}

	async Task TryLogin()
	{
		var code = codeBox.Text.Trim().ToUpperInvariant();
		if(code.Length < 6)
		{
			error.Text = "Kodu tireleriyle birlikte tam yaz (ör. EFEX-AB12-CD34).";
			return;
		}
		login.Enabled = false;
		error.ForeColor = Ui.Dim;
		error.Text = "Kontrol ediliyor…";
		var r = await Api.Status(code);
		login.Enabled = true;
		if(r.Value != null)
		{
			Code = code;
			Account = r.Value;
			DialogResult = DialogResult.OK;
			Close();
			return;
		}
		error.ForeColor = Ui.Bad;
		error.Text = r.Kind switch
		{
			"network" => "Sunucuya ulaşılamadı. İnternet bağlantını kontrol et.",
			_ => r.Error,
		};
	}
}
