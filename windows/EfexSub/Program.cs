// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows) — PS5 oyunlarında anlık Türkçe altyazı. prod. by Efekan Uçan

namespace EfexSub;

static class Program
{
	[STAThread]
	static int Main(string[] args)
	{
		if(args.Length > 0 && args[0] == "--selftest")
			return SelfTest.Run(args.Length > 1 ? args[1] : "selftest.txt");

		using var single = new Mutex(true, "EfexSub-Windows-Tek", out bool first);
		if(!first)
		{
			MessageBox.Show("Efex Sub zaten çalışıyor. Saatin yanındaki Efex Sub simgesine sağ tıklayabilirsin.", "Efex Sub", MessageBoxButtons.OK, MessageBoxIcon.Information);
			return 0;
		}

		Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(false);
		Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
		Application.ThreadException += (_, e) => Log.Write("Beklenmeyen hata: " + e.Exception);
		AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Beklenmeyen hata: " + e.ExceptionObject);
		TaskScheduler.UnobservedTaskException += (_, e) =>
		{
			Log.Write("Arka plan hatası: " + e.Exception);
			e.SetObserved();
		};
		Log.Write($"Efex Sub {Api.VersionName} (Windows) açıldı");
		Application.Run(new TrayApp());
		return 0;
	}
}
