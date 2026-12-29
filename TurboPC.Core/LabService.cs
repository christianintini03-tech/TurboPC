using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TurboPC.Core;

/// <summary>Risultato di un test di TurboPC: misure (la prima è quella principale) e spiegazione. Senza misure = test non riuscito.</summary>
public sealed record LabTestResult(Dictionary<string, double> Metrics, double Spread, string Note = "", string Text = "");

/// <summary>Prova in corso: tiene le condizioni iniziali e raccoglie i sensori finché non finisce.</summary>
public sealed class LabCapture : IDisposable
{
	private readonly SensorHub _hub;

	private readonly SensorSampler _sampler;

	private readonly BenchConditions? _before;

	private bool _done;

	private LabCapture(BenchConditions? before, SensorHub hub, int delayMs)
	{
		_before = before;
		_hub = hub;
		_sampler = new SensorSampler(_hub.Read);
		_sampler.Start(1000, delayMs);
	}

	/// <summary>Apre i sensori e comincia a leggerli. Da chiamare fuori dal thread della finestra.</summary>
	public static LabCapture Start(BenchConditions? before, int delayMs = 0) => new LabCapture(before, SensorHub.Open(), delayMs);

	/// <summary>Come Start, con i sensori dati da chi chiama.</summary>
	public static LabCapture StartWith(BenchConditions? before, SensorHub hub) => new LabCapture(before, hub, 0);

	/// <summary>Ferma i sensori: si chiama appena il test è finito, prima di elaborare il risultato.</summary>
	public List<SensorStat> Stop()
	{
		List<SensorStat> s = _sampler.Stop();
		Dispose();
		return s;
	}

	public LabConditions Conditions() => ConditionsOf(_before);

	public static LabConditions ConditionsOf(BenchConditions? before) => new LabConditions
	{
		Recorded = before != null,
		CpuLoadBefore = before?.CpuLoad,
		OnBattery = before?.OnBattery,
		PowerPlan = string.IsNullOrEmpty(before?.PowerPlan) ? null : before!.PowerPlan,
		GameMode = GameMode.IsActive
	};

	public void Dispose()
	{
		if (!_done)
		{
			_done = true;
			_sampler.Dispose();
			_hub.Dispose();
		}
	}
}

/// <summary>Collega i test, le fotografie del PC e l'archivio del Lab.</summary>
public static class LabService
{
	/// <summary>Una prova entro questo tempo dalla precedente dello stesso test, con il PC uguale, fa parte della stessa serie.</summary>
	private static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(30);

	public static LabStore Store => new LabStore();

	public static string MethodName => "TurboPC, metodo " + Benchmark.MethodVersion;

	/// <summary>Fotografia del PC adesso (riusa l'ultima se non è cambiato niente).</summary>
	public static async Task<MachineSnapshot> SnapshotAsync(string label = "")
	{
		MachineSnapshot s = await SnapshotReader.TakeAsync(label);
		return await Task.Run(() => Store.AddSnapshot(s));
	}

	public static LabRun FromTest(string key, LabTestResult r, List<SensorStat> sensors, LabConditions conditions, DateTime? date = null)
	{
		return new LabRun
		{
			Date = date ?? DateTime.Now,
			TestId = key,
			TestName = BenchMetrics.TestName(key),
			Method = MethodName,
			Origin = DataOrigin.Measured,
			Source = "TurboPC",
			Metrics = ToMetrics(key, r.Metrics),
			Spread = r.Spread > 0 ? r.Spread : null,
			Sensors = sensors,
			Conditions = conditions,
			Note = r.Note
		};
	}

	public static List<LabMetric> ToMetrics(string key, IReadOnlyDictionary<string, double> values) => values
		.Select((KeyValuePair<string, double> kv) => (kv, m: BenchMetrics.Find(key, kv.Key)))
		.Where(((KeyValuePair<string, double> kv, BenchMetric? m) x) => x.m != null && double.IsFinite(x.kv.Value) && x.kv.Value > 0)
		.Select(((KeyValuePair<string, double> kv, BenchMetric? m) x) => new LabMetric { Key = x.kv.Key, Name = ShortName(x.m!.Label), Unit = x.m.Unit, Value = x.kv.Value, HigherIsBetter = x.m.HigherBetter }).ToList();

	private static string ShortName(string label)
	{
		int i = label.IndexOf(": ", StringComparison.Ordinal);
		return i < 0 ? label : char.ToUpper(label[i + 2]) + label.Substring(i + 3);
	}

	/// <summary>Salva una prova con la fotografia del PC. Una prova senza misure non si salva.</summary>
	public static async Task<LabRun?> SaveAsync(LabRun run)
	{
		if (run.Metrics.Count == 0)
		{
			return null;
		}
		run.SnapshotId = (await SnapshotAsync()).Id;
		await Task.Run(() =>
		{
			LabStore store = Store;
			if (run.Session.Length == 0)
			{
				run.Session = SessionFor(run, store.Runs());
			}
			store.Add(run);
		});
		return run;
	}

	public static string SessionFor(LabRun run, IEnumerable<LabRun> existing)
	{
		LabRun? last = existing.Where((LabRun r) => r.TestId == run.TestId && r.Method == run.Method && r.Origin == run.Origin && r.Date <= run.Date).OrderByDescending((LabRun r) => r.Date).FirstOrDefault();
		return last != null && last.Session.Length > 0 && last.SnapshotId == run.SnapshotId && last.Label == run.Label && run.Date - last.Date < SessionGap ? last.Session : Guid.NewGuid().ToString("N");
	}

	/// <summary>Prova di un gioco dalla registrazione dei fotogrammi.</summary>
	public static LabRun FromFrames(FrameCapture c, DataOrigin origin, List<SensorStat> sensors, LabConditions conditions, DateTime date)
	{
		LabRun r = FromStats(c.Application, c.Info, c.Stats, c.Format, c.SourceFile, origin, conditions, date);
		r.Sensors = sensors;
		r.Note = string.Join(" ", c.Warnings);
		return r;
	}

	private static LabRun FromStats(string application, CaptureInfo info, FrameStats stats, string format, string file, DataOrigin origin, LabConditions conditions, DateTime date)
	{
		string game = application.Length > 0 ? application : info.Game;
		string id = game.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? game.Substring(0, game.Length - 4) : game;
		conditions.Resolution = string.IsNullOrWhiteSpace(info.Resolution) ? conditions.Resolution : info.Resolution;
		conditions.Preset = string.IsNullOrWhiteSpace(info.Preset) ? conditions.Preset : info.Preset;
		conditions.DurationSeconds = stats.DurationSeconds;
		var m = new List<LabMetric>
		{
			new LabMetric { Key = "avg", Name = "FPS medi", Unit = "FPS", Value = stats.AverageFps },
			new LabMetric { Key = "low1", Name = "1% low", Unit = "FPS", Value = stats.OnePercentLowFps }
		};
		if (stats.PointOnePercentLowFps is double p)
		{
			m.Add(new LabMetric { Key = "low01", Name = "0,1% low", Unit = "FPS", Value = p });
		}
		m.Add(new LabMetric { Key = "ftmed", Name = "Frametime mediano", Unit = "ms", Value = stats.MedianFrameMs, HigherIsBetter = false });
		m.Add(new LabMetric { Key = "ft99", Name = "Frametime 99° percentile", Unit = "ms", Value = stats.P99FrameMs, HigherIsBetter = false });
		return new LabRun
		{
			Date = date,
			TestId = "fps:" + id.ToLowerInvariant(),
			TestName = "FPS: " + (id.Length > 0 ? id : "gioco non indicato"),
			Method = format,
			Origin = origin,
			Source = origin == DataOrigin.Measured ? "PresentMon avviato da TurboPC" : file,
			Metrics = m,
			Conditions = conditions
		};
	}

	/// <summary>Inizio dell'identificativo delle prove che non stanno nell'archivio del Lab: si vedono ma non si modificano.</summary>
	public const string HistoryId = "storico:";

	/// <summary>Le registrazioni dei confronti FPS salvati, solo da mostrare. Quelle già presenti nel Lab si saltano.</summary>
	public static List<LabRun> FromComparisons(IEnumerable<SavedComparison> saved, IReadOnlyList<LabRun> lab)
	{
		var list = new List<LabRun>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (SavedComparison c in saved)
		{
			// Hanno la stessa data: «dopo» va per primo, come la serie più recente nell'elenco e nel confronto.
			foreach ((SavedCapture s, string label) in new[] { (c.After, "dopo"), (c.Before, "prima") })
			{
				LabRun r = FromStats(s.Application, s.Info, s.Stats, s.Format, s.File, DataOrigin.Imported, new LabConditions(), c.Date);
				r.Id = HistoryId + "fps:" + c.Date.Ticks + ":" + label;
				r.Label = label == "dopo" && s.Info.Note.Length > 0 ? s.Info.Note : label;
				r.Note = "Registrazione di un confronto salvato: condizioni e stato del PC non registrati.";
				// La stessa registrazione può stare in più confronti, o già nel Lab: i numeri dei fotogrammi la riconoscono.
				bool known = lab.Any((LabRun l) => l.TestId == r.TestId && SameValues(l, r));
				if (s.Stats.AverageFps > 0 && !known && seen.Add(r.TestId + "|" + string.Join("|", r.Metrics.Select((LabMetric m) => m.Value))))
				{
					list.Add(r);
				}
			}
		}
		return list;
	}

	private static bool SameValues(LabRun a, LabRun b) => b.Metrics.All((LabMetric m) => a.Metrics.Any((LabMetric x) => x.Key == m.Key && x.Value == m.Value));

	/// <summary>
	/// Le prove dello storico precedente (senza condizioni né fotografia), solo da mostrare: si possono guardare ma non danno un giudizio.
	/// Quelle già presenti nel Lab si saltano.
	/// </summary>
	public static List<LabRun> FromHistory(IEnumerable<BenchHistoryEntry> history, IReadOnlyList<LabRun> lab)
	{
		var list = new List<LabRun>();
		foreach (BenchHistoryEntry h in history)
		{
			// Nello storico il disco di Windows ha una chiave sua; nel Lab ogni disco si chiama con la sua lettera.
			string test = h.Key == BenchMetrics.SysDiskKey ? BenchMetrics.DiskPrefix + SystemInfo.SystemDrive.TrimEnd(':', '\\') : h.Key;
			List<LabMetric> m = ToMetrics(h.Key, h.Metrics);
			if (m.Count == 0 || lab.Any((LabRun r) => r.TestId == test && Math.Abs((r.Date - h.Date).TotalMinutes) < 5 && r.Metrics.Count > 0 && r.Metrics[0].Value == m[0].Value))
			{
				continue;
			}
			list.Add(new LabRun
			{
				Id = HistoryId + h.Key + ":" + h.Date.Ticks,
				Date = h.Date,
				TestId = test,
				TestName = BenchMetrics.TestName(test),
				Method = MethodName,
				Origin = DataOrigin.Measured,
				Source = h.Key == BenchStore.ScoreKey ? "calcolato dai test" : "storico delle versioni precedenti",
				Metrics = m,
				Note = h.Key == BenchStore.ScoreKey ? "Media pesata dell'ultimo risultato di ogni test." : "Fatta prima del Benchmark Lab: condizioni e stato del PC non registrati."
			});
		}
		return list;
	}

	// ---------- Prima e dopo un aggiornamento ----------

	/// <summary>Un aggiornamento è in corso: la fotografia «dopo» non si scatta finché non finisce.</summary>
	private static volatile bool _installing;

	/// <summary>Da chiamare prima di installare qualcosa: salva com'era il PC. Non blocca mai l'aggiornamento.</summary>
	public static async Task<PendingUpdate?> BeforeUpdateAsync(string what)
	{
		_installing = true;
		try
		{
			MachineSnapshot s = await SnapshotAsync("Prima di: " + what);
			var p = new PendingUpdate { Date = s.Date, BeforeId = s.Id, What = what, BootTime = s.BootTime };
			await Task.Run(() => Store.SetPending(p));
			return p;
		}
		catch
		{
			_installing = false;
			return null;
		}
	}

	/// <summary>Dopo l'installazione: se non serve riavviare scatta subito la fotografia «dopo», altrimenti la rimanda al riavvio.</summary>
	public static async Task AfterUpdateAsync(PendingUpdate p, bool needsReboot, bool anythingInstalled)
	{
		_installing = false;
		try
		{
			if (!anythingInstalled && !needsReboot)
			{
				Store.SetPending(null);
				return;
			}
			p.NeedsReboot = needsReboot;
			Store.SetPending(p);
			if (!needsReboot)
			{
				await CompletePendingAsync();
			}
		}
		catch
		{
		}
	}

	public static bool ReadyForAfter(PendingUpdate p, DateTime bootNow) => !p.NeedsReboot || (bootNow - p.BootTime).Duration() > TimeSpan.FromMinutes(2);

	/// <summary>Scatta la fotografia «dopo» rimasta in sospeso, se è il momento. Restituisce cosa è cambiato, o null.</summary>
	public static async Task<List<SnapshotChange>?> CompletePendingAsync()
	{
		if (_installing)
		{
			return null;
		}
		try
		{
			LabStore store = Store;
			PendingUpdate? p = store.Pending();
			if (p == null || !ReadyForAfter(p, DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64)))
			{
				return null;
			}
			MachineSnapshot after = await SnapshotAsync("Dopo: " + p.What);
			store.SetPending(null);
			MachineSnapshot? before = store.Snapshots().FirstOrDefault((MachineSnapshot s) => s.Id == p.BeforeId);
			return before == null ? null : SnapshotDiff.Compare(before, after);
		}
		catch
		{
			return null;
		}
	}
}

/// <summary>Esegue più volte i test scelti, registrando ogni volta condizioni e sensori.</summary>
public sealed class LabRunner
{
	public delegate LabTestResult? TestBody(Action<string> progress, CancellationToken ct);

	private readonly Func<BenchConditions> _conditions;

	private readonly Func<BenchConditions, LabCapture> _capture;

	private readonly Func<LabRun, Task<LabRun?>> _save;

	/// <summary>Chiamata appena una prova finisce, prima di salvarla nel Lab (anche se non è riuscita: in quel caso è senza misure).</summary>
	public Action<string, LabTestResult, BenchConditions>? OnResult { get; init; }

	/// <summary>Perché l'ultima prova non è entrata nel Lab, o null. Il test resta comunque valido.</summary>
	public string? SaveError { get; private set; }

	/// <summary>Pausa tra una prova e l'altra, perché le temperature non si sommino.</summary>
	public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(10);

	public LabRunner(Func<BenchConditions>? conditions = null, Func<BenchConditions, LabCapture>? capture = null, Func<LabRun, Task<LabRun?>>? save = null)
	{
		_conditions = conditions ?? Benchmark.CheckConditions;
		_capture = capture ?? ((BenchConditions c) => LabCapture.Start(c));
		_save = save ?? LabService.SaveAsync;
	}

	public static TestBody Body(string key) => key switch
	{
		BenchMetrics.CpuKey => (Action<string> p, CancellationToken ct) =>
		{
			CpuResult r = Benchmark.RunCpu(p, ct);
			return new LabTestResult(new Dictionary<string, double> { ["single"] = r.Single, ["multi"] = r.Multi }, r.Spread, Text: BenchText.Cpu(r, HardwareInfo.Cached?.CpuShortName));
		},
		BenchMetrics.RamKey => (Action<string> p, CancellationToken ct) =>
		{
			RamResult r = Benchmark.RunRam(p, ct);
			return new LabTestResult(new Dictionary<string, double> { ["read"] = r.ReadGBs, ["write"] = r.WriteGBs, ["copy"] = r.CopyGBs, ["latency"] = r.LatencyNs }, r.Spread, Text: BenchText.Ram(r));
		},
		BenchMetrics.GpuKey => (Action<string> p, CancellationToken ct) => Gpu(Benchmark.RunGpus(p, ct)),
		_ => (Action<string> p, CancellationToken ct) => Disk(Benchmark.RunDisk(key.Substring(BenchMetrics.DiskPrefix.Length), p, ct))
	};

	public static LabTestResult Gpu(IReadOnlyCollection<GpuResult> list)
	{
		GpuResult? g = list.Where((GpuResult x) => x.Error == null).OrderByDescending((GpuResult x) => x.Tflops).FirstOrDefault();
		return g == null ? new LabTestResult(new Dictionary<string, double>(), 0, Text: BenchText.Gpus(list)) : new LabTestResult(new Dictionary<string, double> { ["tflops"] = g.Tflops, ["bandwidth"] = g.BandwidthGBs }, g.Spread, "Scheda provata: " + g.Name, BenchText.Gpus(list));
	}

	public static LabTestResult Disk(DiskBenchResult r) => new LabTestResult(new Dictionary<string, double>
	{
		["seqread"] = r.SeqReadMBs,
		["seqwrite"] = r.SeqWriteMBs,
		["rnd1"] = r.Rnd4kReadIops,
		["rndq16"] = r.Rnd4kQdReadIops,
		["rndw"] = r.Rnd4kWriteIops
	}, r.Spread, Text: BenchText.Disk(r));

	/// <summary>Restituisce le prove salvate. Se si annulla, la prova interrotta non viene salvata.</summary>
	public async Task<List<LabRun>> RunAsync(IReadOnlyList<(string Key, TestBody Body)> tests, int repeats, string label, Action<string> progress, CancellationToken ct)
	{
		var saved = new List<LabRun>();
		int total = tests.Count * repeats;
		int n = 0;
		for (int i = 0; i < repeats; i++)
		{
			foreach ((string key, TestBody body) in tests)
			{
				if (n > 0 && Pause > TimeSpan.Zero)
				{
					progress("Pausa di " + (int)Pause.TotalSeconds + " secondi prima della prova " + (n + 1) + " di " + total + "…");
					try
					{
						await Task.Delay(Pause, ct);
					}
					catch (OperationCanceledException)
					{
						return saved;
					}
				}
				n++;
				string head = "Prova " + n + " di " + total + " – ";
				progress(head + "controllo delle condizioni…");
				BenchConditions cond = await Task.Run(_conditions);
				if (ct.IsCancellationRequested)
				{
					return saved;
				}
				LabTestResult? result;
				List<SensorStat> sensors;
				LabConditions lc;
				// Se i sensori non partono il test si fa lo stesso: mancheranno solo le loro letture.
				using (LabCapture? cap = await Task.Run(() => TryCapture(cond)))
				{
					result = await Task.Run(() => body((string m) => progress(head + m), ct));
					sensors = cap?.Stop() ?? new List<SensorStat>();
					lc = LabCapture.ConditionsOf(cond);
				}
				if (ct.IsCancellationRequested)
				{
					return saved;
				}
				if (result == null)
				{
					continue;
				}
				OnResult?.Invoke(key, result, cond);
				LabRun run = LabService.FromTest(key, result, sensors, lc);
				run.Label = label;
				try
				{
					if (await _save(run) is LabRun ok)
					{
						saved.Add(ok);
					}
				}
				catch (Exception ex)
				{
					SaveError = ex.Message;
				}
			}
		}
		return saved;
	}

	private LabCapture? TryCapture(BenchConditions c)
	{
		try
		{
			return _capture(c);
		}
		catch
		{
			return null;
		}
	}
}
