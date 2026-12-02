// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): sunucu ile konuşma. Android sürümüyle aynı uç noktalar ve kodlar.

using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace EfexSub;

public sealed class AccountStatus
{
	public string Name;
	public int DailyLimit;
	public int UsedToday;
	public string ServerVersion;
	public long Ms;
	public int Remaining => Math.Max(0, DailyLimit - UsedToday);
	public int RemainingPercent => DailyLimit <= 0 ? 0 : (int)(Remaining * 100L / DailyLimit);
	public int RemainingLines => Remaining / 45;
}

public sealed class TranslationResult
{
	public List<string> Translations = new();
	/** "daily_limit", "quota" … bazı satırlar çevrilemediyse */
	public string Reason;
	public string Message;
}

public sealed class ApiResult<T>
{
	public T Value;
	public string Error;
	/** "network" (internet/sunucu yok), "rejected" (kod), "server" */
	public string Kind;
	public static ApiResult<T> Ok(T v) => new() { Value = v };
	public static ApiResult<T> Fail(string error, string kind) => new() { Error = error, Kind = kind };
}

public static class Api
{
	public const string Server = "https://efex-sub.efekan-ucan.workers.dev";
	public const string UpdateUrl = "https://github.com/efex001/efex-sub/releases/latest/download/version.json";
	public const string SourceUrl = "https://github.com/efex001/efex-sub";

	public static string VersionName => Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

	public static int VersionCode =>
		int.TryParse(Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
			.FirstOrDefault(a => a.Key == "EfexVersionCode")?.Value, out var c) ? c : 0;

	// Bağlantı açık tutulur: her replikte yeni TLS el sıkışması beklenmez
	static readonly HttpClient http = new(new SocketsHttpHandler
	{
		PooledConnectionLifetime = TimeSpan.FromMinutes(10),
		PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
		AutomaticDecompression = DecompressionMethods.All,
		ConnectTimeout = TimeSpan.FromSeconds(6),
	})
	{ Timeout = TimeSpan.FromSeconds(15) };

	static string deviceId;

	/** Bilgisayara özgü, değişmeyen kimlik (kod bu cihaza kilitlenir) */
	public static string DeviceId
	{
		get
		{
			if(deviceId != null)
				return deviceId;
			string seed = null;
			try
			{
				using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
					.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
				seed = key?.GetValue("MachineGuid") as string;
			}
			catch
			{
			}
			seed ??= Environment.MachineName + Environment.UserName;
			var hash = SHA256.HashData(Encoding.UTF8.GetBytes("efex-sub-windows:" + seed));
			deviceId = "win-" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
			return deviceId;
		}
	}

	static HttpRequestMessage Request(string path, string code, JsonObject body)
	{
		var req = new HttpRequestMessage(HttpMethod.Post, Server + path)
		{
			Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
		};
		req.Headers.Add("x-efex-code", code ?? "");
		req.Headers.Add("x-efex-device", DeviceId);
		req.Headers.UserAgent.Add(new ProductInfoHeaderValue("EfexSubWindows", VersionName));
		return req;
	}

	static async Task<(int status, JsonNode json)> Post(string path, string code, JsonObject body, CancellationToken ct = default)
	{
		using var req = Request(path, code, body);
		using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
		var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
		JsonNode json = null;
		try
		{
			json = JsonNode.Parse(text);
		}
		catch
		{
		}
		return ((int)res.StatusCode, json);
	}

	static string ErrorText(JsonNode json, int status) =>
		json?["error"]?.GetValue<string>() is { Length: > 0 } e ? e : $"HTTP {status}";

	/** Kodu, interneti ve sunucuyu yoklar (giriş ve bağlantı testi) */
	public static async Task<ApiResult<AccountStatus>> Status(string code)
	{
		if(string.IsNullOrWhiteSpace(code))
			return ApiResult<AccountStatus>.Fail("Kod girilmemiş", "rejected");
		var sw = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			var (status, json) = await Post("/api/login", code.Trim().ToUpperInvariant(), new JsonObject()).ConfigureAwait(false);
			if(status == 200 && json?["ok"]?.GetValue<bool>() == true)
				return ApiResult<AccountStatus>.Ok(new AccountStatus
				{
					Name = json["name"]?.GetValue<string>() ?? "",
					DailyLimit = json["dailyLimit"]?.GetValue<int>() ?? 0,
					UsedToday = json["usedToday"]?.GetValue<int>() ?? 0,
					ServerVersion = json["version"]?.GetValue<string>() ?? "",
					Ms = sw.ElapsedMilliseconds,
				});
			if(status is 401 or 403 or 429)
				return ApiResult<AccountStatus>.Fail(ErrorText(json, status) == $"HTTP {status}" ? "Kod geçersiz" : ErrorText(json, status), "rejected");
			return ApiResult<AccountStatus>.Fail(ErrorText(json, status), "server");
		}
		catch(Exception e)
		{
			return ApiResult<AccountStatus>.Fail(e.Message, "network");
		}
	}

	public static async Task<ApiResult<TranslationResult>> Translate(string code, IList<string> lines)
	{
		try
		{
			var body = new JsonObject { ["lines"] = new JsonArray(lines.Select(l => (JsonNode)JsonValue.Create(l)).ToArray()) };
			var (status, json) = await Post("/api/translate", code, body).ConfigureAwait(false);
			if(status != 200 || json?["ok"]?.GetValue<bool>() != true)
				return ApiResult<TranslationResult>.Fail(ErrorText(json, status), status is 401 or 403 or 429 ? "rejected" : "server");
			var r = new TranslationResult
			{
				Reason = json["reason"]?.GetValue<string>(),
				Message = json["message"]?.GetValue<string>(),
			};
			foreach(var t in json["translations"]?.AsArray() ?? new JsonArray())
				r.Translations.Add(t?.GetValue<string>());
			return ApiResult<TranslationResult>.Ok(r);
		}
		catch(Exception e)
		{
			return ApiResult<TranslationResult>.Fail(e.Message, "network");
		}
	}

	/** Yanlış çeviriyi panele bildirir */
	public static async Task<bool> Report(string code, string source)
	{
		try
		{
			var (status, json) = await Post("/api/report", code, new JsonObject { ["source"] = source }).ConfigureAwait(false);
			return status == 200 && json?["ok"]?.GetValue<bool>() == true;
		}
		catch
		{
			return false;
		}
	}

	/** Türkçe dublaj sesi: 24 kHz, 16 bit, tek kanal ham PCM akışı */
	public static async Task<HttpResponseMessage> Speak(string code, string text, string voice, string persona, string style, CancellationToken ct)
	{
		var req = Request("/api/speak", code, new JsonObject { ["text"] = text, ["voice"] = voice, ["persona"] = persona, ["style"] = style });
		return await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
	}

	public static async Task<string> GetString(string url, CancellationToken ct = default)
	{
		using var res = await http.GetAsync(url, ct).ConfigureAwait(false);
		res.EnsureSuccessStatusCode();
		return await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
	}

	public static async Task Download(string url, string path, IProgress<double> progress, CancellationToken ct = default)
	{
		using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
		res.EnsureSuccessStatusCode();
		var total = res.Content.Headers.ContentLength ?? 0;
		await using var src = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
		await using var dst = File.Create(path);
		var buf = new byte[81920];
		long done = 0;
		int n;
		while((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
		{
			await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
			done += n;
			if(total > 0)
				progress?.Report(done / (double)total);
		}
	}
}
