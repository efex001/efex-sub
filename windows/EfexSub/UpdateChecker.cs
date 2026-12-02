// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): yeni sürüm varsa sorar, indirir ve kendini değiştirip yeniden açılır.

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace EfexSub;

public static class UpdateChecker
{
	public sealed record Info(int VersionCode, string VersionName, string Url, string Notes);

	public static async Task<Info> FetchNewer()
	{
		try
		{
			var json = JsonNode.Parse(await Api.GetString(Api.UpdateUrl));
			var code = json?["versionCode"]?.GetValue<int>() ?? 0;
			var url = json?["windows"]?.GetValue<string>();
			if(code <= Api.VersionCode || string.IsNullOrEmpty(url))
				return null;
			return new Info(code, json["versionName"]?.GetValue<string>() ?? "", url, json["notes"]?.GetValue<string>() ?? "");
		}
		catch(Exception e)
		{
			Log.Write("Güncelleme kontrolü yapılamadı: " + e.Message);
			return null;
		}
	}

	/** quiet: güncelleme yoksa bir şey söyleme */
	public static async Task CheckAndPrompt(bool quiet)
	{
		var info = await FetchNewer();
		if(info == null)
		{
			if(!quiet)
				MessageBox.Show($"Efex Sub güncel ({Api.VersionName}).", "Efex Sub", MessageBoxButtons.OK, MessageBoxIcon.Information);
			return;
		}
		var msg = $"Efex Sub {info.VersionName} hazır. Şu an {Api.VersionName} kullanıyorsun.";
		if(!string.IsNullOrWhiteSpace(info.Notes))
			msg += "\n\nYenilikler:\n" + info.Notes.Trim();
		msg += "\n\nŞimdi güncellensin mi? Kodun ve ayarların silinmez.";
		if(MessageBox.Show(msg, "Yeni sürüm var", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
			return;
		await Install(info);
	}

	static async Task Install(Info info)
	{
		var current = Environment.ProcessPath;
		var temp = Path.Combine(Path.GetTempPath(), $"EfexSub-{info.VersionName}.exe");
		using var progress = new Form
		{
			Text = "Efex Sub güncelleniyor",
			FormBorderStyle = FormBorderStyle.FixedDialog,
			ControlBox = false,
			StartPosition = FormStartPosition.CenterScreen,
			Size = new Size(420, 130),
			TopMost = true,
			BackColor = Ui.Bg,
			ForeColor = Ui.Text,
			Icon = Ui.AppIcon,
		};
		var bar = new ProgressBar { Dock = DockStyle.Bottom, Height = 22, Maximum = 1000 };
		var label = new Label { Dock = DockStyle.Fill, Text = $"Efex Sub {info.VersionName} indiriliyor…", TextAlign = ContentAlignment.MiddleCenter, Font = Ui.Font(10f) };
		progress.HandleCreated += (_, _) => Native.SetWindowDisplayAffinity(progress.Handle, Native.WDA_EXCLUDEFROMCAPTURE);
		progress.Controls.Add(label);
		progress.Controls.Add(bar);
		progress.Show();
		try
		{
			await Api.Download(info.Url, temp, new Progress<double>(p => bar.Value = (int)(Math.Clamp(p, 0, 1) * 1000)));
		}
		catch(Exception e)
		{
			progress.Close();
			Log.Write("Güncelleme indirilemedi: " + e.Message);
			MessageBox.Show("Güncelleme indirilemedi. İnternet bağlantını kontrol edip sonra tekrar dene.", "Efex Sub", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}
		progress.Close();
		if(string.IsNullOrEmpty(current) || !current.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			Process.Start(new ProcessStartInfo(temp) { UseShellExecute = true });
			Application.Exit();
			return;
		}
		// Bu uygulama kapanınca eski dosyanın yerine yenisini koy ve aç. Yazılamazsa yeni dosyayı doğrudan aç.
		var script = Path.Combine(Path.GetTempPath(), "efex-sub-update.cmd");
		File.WriteAllText(script,
			"@echo off\r\n" +
			":wait\r\n" +
			$"tasklist /FI \"PID eq {Environment.ProcessId}\" | find \"{Environment.ProcessId}\" >nul && (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
			$"move /y \"{temp}\" \"{current}\" >nul && (start \"\" \"{current}\") || (start \"\" \"{temp}\")\r\n" +
			"del \"%~f0\"\r\n");
		Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
		Application.Exit();
	}
}
