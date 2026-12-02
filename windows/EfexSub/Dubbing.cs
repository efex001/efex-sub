// SPDX-License-Identifier: AGPL-3.0-only
// Efex Sub (Windows): Türkçe dublaj (beta).
// - Bilgisayarın sesini dinler (loopback) ve konuşanın ses kalınlığını/yüksekliğini ölçer.
// - Her karaktere uygun Türkçe sesi seçer (adı varsa hep aynı ses), sunucudan sesi akış olarak çalar.
// - Türkçe konuşurken PS Remote Play'in sesini kısar.

using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace EfexSub;

public sealed record VoiceSample(float Db, float PitchHz, float Voiced);

/** Ses analizi: Android'deki efex-audio.cpp ile aynı yöntem (8 kHz, otokorelasyon) */
public sealed class AudioAnalyzer : IDisposable
{
	const int TargetRate = 8000;
	const int RingSeconds = 2;
	const int RingSize = TargetRate * RingSeconds;

	readonly float[] ring = new float[RingSize];
	int ringPos, ringFilled;
	readonly object gate = new();
	WasapiLoopbackCapture capture;
	int decimStep = 6, decimCounter;
	float decimAcc;
	/** Kendi Türkçe sesimiz çalarken dinleme durur (kendi sesimizi ölçmeyelim) */
	public volatile bool Paused;

	public void Start()
	{
		try
		{
			capture = new WasapiLoopbackCapture();
			capture.DataAvailable += OnData;
			capture.StartRecording();
		}
		catch(Exception e)
		{
			Log.Write("Ses dinlenemiyor: " + e.Message);
			capture = null;
		}
	}

	void OnData(object sender, WaveInEventArgs e)
	{
		if(Paused || capture == null)
			return;
		var fmt = capture.WaveFormat;
		int ch = fmt.Channels;
		int step = Math.Max(1, fmt.SampleRate / TargetRate);
		bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat || (fmt.Encoding == WaveFormatEncoding.Extensible && fmt.BitsPerSample == 32);
		int bytesPerSample = fmt.BitsPerSample / 8;
		int frames = e.BytesRecorded / (bytesPerSample * ch);
		lock(gate)
		{
			if(step != decimStep)
			{
				decimStep = step;
				decimCounter = 0;
				decimAcc = 0;
			}
			for(int f = 0; f < frames; f++)
			{
				float mono = 0;
				for(int c = 0; c < ch; c++)
				{
					int o = (f * ch + c) * bytesPerSample;
					mono += isFloat ? BitConverter.ToSingle(e.Buffer, o) : BitConverter.ToInt16(e.Buffer, o) / 32768f;
				}
				decimAcc += mono / ch;
				if(++decimCounter >= decimStep)
				{
					ring[ringPos] = decimAcc / decimStep;
					ringPos = (ringPos + 1) % RingSize;
					ringFilled = Math.Min(ringFilled + 1, RingSize);
					decimCounter = 0;
					decimAcc = 0;
				}
			}
		}
	}

	/** Son window_ms'lik sesin [dB, temel frekans, sesli oranı] */
	public VoiceSample Analyze(int windowMs = 1200)
	{
		float[] x;
		lock(gate)
		{
			int n = Math.Min(Math.Clamp(windowMs, 200, RingSeconds * 1000) * TargetRate / 1000, ringFilled);
			x = new float[n];
			for(int i = 0; i < n; i++)
				x[i] = ring[(ringPos + RingSize - n + i) % RingSize];
		}
		return AnalyzeSamples(x);
	}

	public static VoiceSample AnalyzeSamples(float[] x)
	{
		int n = x.Length;
		if(n == 0)
			return new VoiceSample(-120f, 0f, 0f);
		double sum = 0;
		foreach(var v in x)
			sum += v * v;
		float db = 10f * MathF.Log10((float)(sum / n) + 1e-12f);
		int win = TargetRate * 40 / 1000, hop = TargetRate * 20 / 1000;
		var pitches = new List<float>();
		int windows = 0;
		for(int start = 0; start + win <= n; start += hop)
		{
			double e = 0;
			for(int i = 0; i < win; i++)
				e += x[start + i] * x[start + i];
			float wdb = 10f * MathF.Log10((float)(e / win) + 1e-12f);
			if(wdb < db - 6f || wdb < -50f)
				continue;
			windows++;
			float p = PitchOf(x, start, win);
			if(p > 0)
				pitches.Add(p);
		}
		float pitch = 0;
		if(pitches.Count > 0)
		{
			pitches.Sort();
			pitch = pitches[pitches.Count / 2];
		}
		return new VoiceSample(db, pitch, windows > 0 ? pitches.Count / (float)windows : 0f);
	}

	/** Bir pencerenin temel frekansı (Hz), sesli değilse 0 — oktav hatasına düşmemek için en yükseğe yakın en kısa gecikme */
	static float PitchOf(float[] x, int off, int n)
	{
		int minLag = TargetRate / 400, maxLag = TargetRate / 70;
		if(n <= maxLag * 2)
			return 0;
		var norms = new double[maxLag + 1];
		double best = 0;
		for(int lag = minLag; lag <= maxLag; lag++)
		{
			double acc = 0, e1 = 0, e2 = 0;
			for(int i = 0; i + lag < n; i++)
			{
				float a = x[off + i], b = x[off + i + lag];
				acc += a * b;
				e1 += a * a;
				e2 += b * b;
			}
			norms[lag] = acc / Math.Sqrt(e1 * e2 + 1e-12);
			best = Math.Max(best, norms[lag]);
		}
		int bestLag = 0;
		for(int lag = minLag + 1; lag < maxLag; lag++)
		{
			if(norms[lag] >= 0.9 * best && norms[lag] >= norms[lag - 1] && norms[lag] >= norms[lag + 1])
			{
				bestLag = lag;
				best = norms[lag];
				break;
			}
		}
		return best > 0.6 && bestLag > 0 ? TargetRate / (float)bestLag : 0f;
	}

	public void Dispose()
	{
		try
		{
			capture?.StopRecording();
			capture?.Dispose();
		}
		catch
		{
		}
		capture = null;
	}
}

public sealed class DubbingEngine : IDisposable
{
	/** Sunucuyla aynı liste (server/src/core.js VOICES) */
	public static readonly Dictionary<string, string[]> Voices = new()
	{
		["man_low"] = new[] { "Charon", "Algenib", "Alnilam" },
		["man_mid"] = new[] { "Iapetus", "Schedar", "Achird" },
		["man_high"] = new[] { "Puck", "Enceladus", "Sadachbia" },
		["woman_low"] = new[] { "Gacrux", "Kore", "Vindemiatrix" },
		["woman_mid"] = new[] { "Aoede", "Despina", "Erinome", "Pulcherrima", "Sulafat" },
		["woman_high"] = new[] { "Leda", "Zephyr", "Laomedeia", "Achernar", "Autonoe", "Callirrhoe" },
	};

	public static string PersonaFor(float hz) => hz switch
	{
		<= 0f => "man_mid",
		< 105f => "man_low",
		< 135f => "man_mid",
		< 165f => "man_high",
		< 195f => "woman_low",
		< 235f => "woman_mid",
		_ => "woman_high",
	};

	sealed class Speaker { public float Pitch; public string Persona, Voice; }

	readonly Func<AppSettings> settings;
	readonly Action<AppSettings> saveSettings;
	readonly AudioAnalyzer analyzer = new();
	readonly List<Speaker> speakers = new();
	float loudnessAvg = float.NaN;
	int generation;
	WaveOutEvent output;
	BufferedWaveProvider buffer;
	CancellationTokenSource cts;
	readonly object playGate = new();
	readonly Dictionary<int, float> duckedVolumes = new();

	public DubbingEngine(Func<AppSettings> settings, Action<AppSettings> saveSettings)
	{
		this.settings = settings;
		this.saveSettings = saveSettings;
	}

	bool started;

	public bool Enabled
	{
		get => settings().DubEnabled;
	}

	/** Dublaj açılınca dinlemeye başlar */
	public void Refresh()
	{
		if(Enabled && !started)
		{
			analyzer.Start();
			started = true;
		}
		if(!Enabled)
			Stop();
	}

	long askedAt;

	public VoiceSample SampleVoice() => Enabled ? analyzer.Analyze() : null;

	public void Speak(string turkish, VoiceSample sample, string speaker, bool generic) =>
		SpeakAll(new[] { (turkish, speaker, generic) }, sample);

	/** Birden çok konuşmacılı altyazı: replikler sırayla, her biri kendi sesiyle okunur */
	public void SpeakAll(IList<(string Turkish, string Speaker, bool Generic)> parts, VoiceSample sample)
	{
		if(!Enabled || parts.All(p => string.IsNullOrWhiteSpace(p.Turkish)))
			return;
		var style = StyleFor(sample);
		var picked = parts.Where(p => !string.IsNullOrWhiteSpace(p.Turkish))
			.Select(p => (p.Turkish, Voice: PickStable(parts.Count == 1 ? sample : null, p.Speaker, p.Generic))).ToList();
		int gen = Interlocked.Increment(ref generation);
		// Eski replik çok uzun kaldıysa kes
		if(RemainingMs() > 700)
			Stop();
		long asked = Environment.TickCount64;
		_ = Task.Run(async () =>
		{
			askedAt = asked;
			foreach(var p in picked)
			{
				if(gen != generation)
					return;
				await Play(gen, p.Turkish, p.Voice.Item2, p.Voice.Item1, style);
			}
		});
	}

	double RemainingMs()
	{
		lock(playGate)
			return buffer?.BufferedDuration.TotalMilliseconds ?? 0;
	}

	async Task Play(int gen, string text, string voice, string persona, string style)
	{
		// Önceki replik bitene kadar bekle (en fazla 0,7 sn kaldıysa)
		for(int i = 0; i < 40 && RemainingMs() > 0 && gen == generation; i++)
			await Task.Delay(25);
		if(gen != generation || !Enabled)
			return;
		var code = settings().Code;
		CancellationTokenSource my;
		lock(playGate)
		{
			cts?.Cancel();
			cts = my = new CancellationTokenSource();
		}
		try
		{
			using var res = await Api.Speak(code, text, voice, persona, style, my.Token);
			if(!res.IsSuccessStatusCode)
			{
				Log.Write($"Dublaj sesi alınamadı: HTTP {(int)res.StatusCode}");
				return;
			}
			await using var stream = await res.Content.ReadAsStreamAsync(my.Token);
			var fmt = new WaveFormat(24000, 16, 1);
			BufferedWaveProvider buf;
			WaveOutEvent wo;
			lock(playGate)
			{
				StopOutputLocked();
				// ReadFully: ağ yavaşlarsa sessizlik çalar, çalma durmaz
				buffer = buf = new BufferedWaveProvider(fmt) { BufferDuration = TimeSpan.FromSeconds(60), DiscardOnBufferOverflow = true, ReadFully = true };
				output = wo = new WaveOutEvent { DesiredLatency = 120 };
				wo.Init(buf);
			}
			var chunk = new byte[4801];
			bool playing = false;
			int pending = 0;
			int carry = 0;
			int n;
			while((n = await stream.ReadAsync(chunk.AsMemory(carry, 4800), my.Token)) > 0)
			{
				if(gen != generation)
					return;
				// 16 bit örnekler ikişer bayt: yarım örnek gelirse sonraki parçaya bırak
				int total = carry + n;
				int even = total & ~1;
				buf.AddSamples(chunk, 0, even);
				carry = total - even;
				if(carry == 1)
					chunk[0] = chunk[even];
				pending += even;
				if(!playing && pending >= 4800)
				{
					Log.Write($"Dublaj sesi başladı: {Environment.TickCount64 - askedAt} ms");
					playing = true;
					Duck(true);
					analyzer.Paused = true;
					wo.Play();
				}
			}
			if(!playing && buf.BufferedBytes > 0)
			{
				Duck(true);
				analyzer.Paused = true;
				wo.Play();
			}
			// Çalma bitene kadar bekle
			while(gen == generation && buf.BufferedBytes > 0 && !my.IsCancellationRequested)
				await Task.Delay(40);
			await Task.Delay(150);
			lock(playGate)
			{
				if(ReferenceEquals(output, wo))
					StopOutputLocked();
			}
		}
		catch(OperationCanceledException)
		{
		}
		catch(Exception e)
		{
			Log.Write("Dublaj hatası: " + e.Message);
		}
		finally
		{
			if(gen == generation)
			{
				analyzer.Paused = false;
				Duck(false);
			}
		}
	}

	void StopOutputLocked()
	{
		try
		{
			output?.Stop();
			output?.Dispose();
		}
		catch
		{
		}
		output = null;
		buffer = null;
	}

	public void Stop()
	{
		lock(playGate)
		{
			cts?.Cancel();
			StopOutputLocked();
		}
		analyzer.Paused = false;
		Duck(false);
	}

	/** PS Remote Play'in sesini kısar/geri açar (sadece o uygulamanın, bilgisayarın değil) */
	void Duck(bool on)
	{
		try
		{
			using var enumerator = new MMDeviceEnumerator();
			using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
			var sessions = device.AudioSessionManager.Sessions;
			lock(duckedVolumes)
			{
				for(int i = 0; i < sessions.Count; i++)
				{
					var s = sessions[i];
					int pid = (int)s.GetProcessID;
					if(pid == 0 || pid == Environment.ProcessId)
						continue;
					string name;
					try
					{
						using var p = Process.GetProcessById(pid);
						name = p.ProcessName;
					}
					catch
					{
						continue;
					}
					if(!name.Equals("RemotePlay", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("chiaki", StringComparison.OrdinalIgnoreCase))
						continue;
					if(on)
					{
						if(!duckedVolumes.ContainsKey(pid))
							duckedVolumes[pid] = s.SimpleAudioVolume.Volume;
						s.SimpleAudioVolume.Volume = Math.Min(duckedVolumes[pid], settings().DubGameVolume);
					}
					else if(duckedVolumes.Remove(pid, out var old))
						s.SimpleAudioVolume.Volume = old;
				}
				if(!on)
					duckedVolumes.Clear();
			}
		}
		catch(Exception e)
		{
			Log.Write("Ses kısılamadı: " + e.Message);
		}
	}

	string StyleFor(VoiceSample s)
	{
		if(s == null || s.Db < -60f)
			return "normal";
		float avg = float.IsNaN(loudnessAvg) ? s.Db : loudnessAvg;
		loudnessAvg = avg * 0.9f + s.Db * 0.1f;
		return s.Db > avg + 6f ? "loud" : s.Db < avg - 8f ? "quiet" : "normal";
	}

	// Ses sabit kalsın: kalabalık adlarına (İşçiler, Yerliler…) bu oturum boyunca hep aynı ses,
	// adı okunamayan replikte bir önceki konuşanın sesi kullanılır (dublaj çalarken ölçülen ses kalınlığı güvenilmez)
	readonly Dictionary<string, (string, string)> crowdVoices = new();
	(string, string)? lastPicked;

	(string persona, string voice) PickStable(VoiceSample sample, string name, bool generic)
	{
		(string, string) r;
		lock(crowdVoices)
		{
			if(name == null && lastPicked != null)
				return lastPicked.Value;
			if(generic && name != null)
			{
				if(!crowdVoices.TryGetValue(name, out r))
				{
					var persona = sample != null && sample.Voiced >= 0.25f ? PersonaFor(sample.PitchHz) : CrowdPersona(name);
					var list = Voices[persona];
					// Farklı kalabalıklar farklı sesler alsın
					var used = crowdVoices.Values.Where(v => v.Item1 == persona).Select(v => v.Item2).ToHashSet();
					var voice = list.FirstOrDefault(v => !used.Contains(v)) ?? list[(int)((uint)StableHash(name) % (uint)list.Length)];
					r = (persona, voice);
					crowdVoices[name] = r;
				}
				lastPicked = r;
				return r;
			}
		}
		r = PickVoice(sample, name);
		lock(crowdVoices)
			lastPicked = r;
		return r;
	}

	/** Ses ölçülemediyse kalabalık adından tahmin: kadın adları kadın sesi, gerisi orta erkek sesi */
	static string CrowdPersona(string name)
	{
		var n = name.ToLowerInvariant();
		return n is "kadın" or "kadınlar" or "kız" or "kızlar" or "hemşire" ? "woman_mid" : "man_mid";
	}

	(string persona, string voice) PickVoice(VoiceSample sample, string name)
	{
		float pitch = sample != null && sample.Voiced >= 0.25f ? sample.PitchHz : 0f;
		var st = settings();
		if(name != null)
		{
			var key = name.ToLowerInvariant();
			if(st.Voices.TryGetValue(key, out var saved))
			{
				var parts = saved.Split('|');
				if(parts.Length == 2 && Voices.TryGetValue(parts[0], out var l) && l.Contains(parts[1]))
					return (parts[0], parts[1]);
			}
			if(pitch > 0)
			{
				// İlk kez: ses kalınlığına göre grup, grubun en az kullanılan sesi
				var persona = PersonaFor(pitch);
				var list = Voices[persona];
				var use = st.Voices.Values.Select(v => v.Split('|')).Where(p => p.Length == 2 && p[0] == persona)
					.GroupBy(p => p[1]).ToDictionary(g => g.Key, g => g.Count());
				int start = (int)((uint)StableHash(key) % (uint)list.Length);
				var voice = Enumerable.Range(0, list.Length).Select(i => list[(start + i) % list.Length])
					.OrderBy(v => use.GetValueOrDefault(v)).First();
				st.Voices[key] = persona + "|" + voice;
				saveSettings(st);
				return (persona, voice);
			}
		}
		lock(speakers)
		{
			if(pitch <= 0)
			{
				var last = speakers.LastOrDefault();
				return last != null ? (last.Persona, last.Voice) : ("man_mid", Voices["man_mid"][0]);
			}
			var persona = PersonaFor(pitch);
			var known = speakers.Where(s => s.Persona == persona).OrderBy(s => Math.Abs(s.Pitch - pitch)).FirstOrDefault();
			if(known != null && Math.Abs(known.Pitch - pitch) / known.Pitch < 0.07f)
			{
				known.Pitch = known.Pitch * 0.8f + pitch * 0.2f;
				speakers.Remove(known);
				speakers.Add(known);
				return (known.Persona, known.Voice);
			}
			var list = Voices[persona];
			var used = speakers.Where(s => s.Persona == persona).Select(s => s.Voice).ToHashSet();
			int idx = (int)MathF.Round(pitch / 6f) % list.Length;
			for(int i = 0; i < list.Length; i++)
			{
				var v = list[(idx + i) % list.Length];
				if(!used.Contains(v))
				{
					idx = (idx + i) % list.Length;
					break;
				}
			}
			var sp = new Speaker { Pitch = pitch, Persona = persona, Voice = list[idx] };
			speakers.Add(sp);
			if(speakers.Count > 24)
				speakers.RemoveAt(0);
			return (sp.Persona, sp.Voice);
		}
	}

	/** string.GetHashCode her açılışta değişir: kalıcı karma */
	static int StableHash(string s)
	{
		unchecked
		{
			int h = 17;
			foreach(var c in s)
				h = h * 31 + c;
			return h;
		}
	}

	public void Dispose()
	{
		Stop();
		analyzer.Dispose();
	}
}
