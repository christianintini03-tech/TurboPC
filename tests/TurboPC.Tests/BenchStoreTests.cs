using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Un solo motore per le prove: ultimi risultati, punteggio e storico, senza perdere quello delle versioni precedenti.</summary>
public class BenchStoreTests
{
	private static readonly BenchConditions Quiet = new BenchConditions(2, false, "Bilanciato", new List<string>());

	private static LabTestResult Cpu(double single = 1000, double multi = 12000) => new LabTestResult(new Dictionary<string, double> { ["single"] = single, ["multi"] = multi }, 1, Text: "testo CPU");

	private static LabTestResult Ram() => new LabTestResult(new Dictionary<string, double> { ["read"] = 70, ["write"] = 60, ["copy"] = 50, ["latency"] = 72 }, 1);

	private static LabTestResult Gpu() => new LabTestResult(new Dictionary<string, double> { ["tflops"] = 28, ["bandwidth"] = 740 }, 1);

	private static LabTestResult Disk() => LabRunner.Disk(new DiskBenchResult("C", 7000, 6000, 80, 19000, 1100, 280000, 250, 64000, 2));

	[Fact]
	public void Il_disco_di_Windows_vale_anche_per_punteggio_e_confronto_tra_pc()
	{
		using var dir = new TempDir();
		var store = new BenchStore(dir.Path, "C:\\");
		store.Record("disk3_D", Disk(), Quiet);
		Assert.False(store.Saved.ContainsKey(BenchMetrics.SysDiskKey));
		store.Record("disk3_C", Disk(), Quiet);
		Assert.Equal(7000, store.Saved[BenchMetrics.SysDiskKey].Metrics["seqread"]);
		// Rileggendo dal file c'è tutto, con la forma che leggono anche le versioni precedenti.
		Assert.Equal(new[] { "disk3_C", "disk3_D", "disk3_sys" }, new BenchStore(dir.Path).Saved.Keys.OrderBy((string k) => k));
		using JsonDocument j = JsonDocument.Parse(File.ReadAllText(dir.File("benchmark.json")));
		Assert.Equal(new[] { "Text", "Value", "Date", "Metrics", "Spread", "Warnings" }, j.RootElement.GetProperty("disk3_C").EnumerateObject().Select((JsonProperty p) => p.Name));
	}

	[Fact]
	public void Il_punteggio_entra_nello_storico_solo_completo_e_una_volta_per_sessione()
	{
		using var dir = new TempDir();
		DateTime t = new DateTime(2026, 12, 20, 10, 0, 0);
		var old = new BenchHistoryEntry { Date = t.AddDays(-30), Key = "cpu3", Metrics = { ["single"] = 990 } };
		File.WriteAllText(dir.File("benchmark-storico.json"), JsonSerializer.Serialize(new[] { old }));
		var store = new BenchStore(dir.Path, "C:");
		store.Record("cpu3", Cpu(), Quiet, t);
		store.Record("ram3", Ram(), Quiet, t);
		store.Record("gpu3", Gpu(), Quiet, t);
		Assert.Single(store.LoadHistory());
		store.Record("disk3_C", Disk(), Quiet, t);
		store.Record("cpu3", Cpu(1100), Quiet, t.AddMinutes(10));
		List<BenchHistoryEntry> h = store.LoadHistory();
		Assert.Equal(new[] { "cpu3", "score" }, h.Select((BenchHistoryEntry e) => e.Key)); // la prova vecchia resta, le nuove stanno nel Lab
		Assert.Equal(BenchScore.Compute(store.Saved)!.Score, h[1].Metrics["score"]);
		store.Record("cpu3", Cpu(), Quiet, t.AddHours(2));
		Assert.Equal(3, store.LoadHistory().Count);
	}

	[Fact]
	public void Un_test_non_riuscito_non_cancella_il_risultato_di_prima()
	{
		using var dir = new TempDir();
		var store = new BenchStore(dir.Path, "C:");
		store.Record("gpu3", Gpu(), Quiet);
		LabTestResult failed = LabRunner.Gpu(new[] { new GpuResult("Scheda", 0, 0, "driver non risponde") });
		Assert.Contains("driver non risponde", failed.Text);
		store.Record("gpu3", failed, Quiet);
		Assert.Equal(28, store.Saved["gpu3"].Metrics["tflops"]);
	}

	[Fact]
	public void Un_file_illeggibile_viene_messo_da_parte()
	{
		using var dir = new TempDir();
		File.WriteAllText(dir.File("benchmark.json"), "{ rotto");
		var store = new BenchStore(dir.Path, "C:");
		store.Record("cpu3", Cpu(), Quiet);
		Assert.Equal("{ rotto", File.ReadAllText(Assert.Single(Directory.GetFiles(dir.Path, "benchmark.json.illeggibile-*"))));
	}

	[Fact]
	public void Confronto_con_l_ultima_prova_solo_oltre_la_variazione_normale()
	{
		using var dir = new TempDir();
		var store = new BenchStore(dir.Path, "C:");
		Assert.Equal("", store.CompareWithLast("cpu3", Cpu()));
		store.Record("cpu3", Cpu(), Quiet);
		Assert.Contains("praticamente uguale", store.CompareWithLast("cpu3", Cpu(1020)));
		Assert.Contains("+10% (meglio)", store.CompareWithLast("cpu3", Cpu(1100)));
		Assert.Contains("-10% (peggio)", store.CompareWithLast("cpu3", Cpu(900)));
	}

	[Fact]
	public async Task Il_risultato_arriva_anche_se_sensori_o_archivio_non_funzionano()
	{
		var seen = new List<string>();
		var runner = new LabRunner(() => Quiet, (BenchConditions _) => throw new InvalidOperationException("sensori"), (LabRun _) => throw new IOException("disco pieno"))
		{
			Pause = TimeSpan.Zero,
			OnResult = (string key, LabTestResult r, BenchConditions c) => seen.Add(key + " " + r.Text)
		};
		List<LabRun> done = await runner.RunAsync(new (string, LabRunner.TestBody)[] { ("cpu3", (Action<string> _, CancellationToken _) => Cpu()) }, 2, "", (string _) => { }, CancellationToken.None);
		Assert.Empty(done);
		Assert.Equal(new[] { "cpu3 testo CPU", "cpu3 testo CPU" }, seen);
		Assert.Equal("disco pieno", runner.SaveError);
	}

	[Fact]
	public void Il_punteggio_nel_tempo_si_vede_nello_storico_una_volta_per_data()
	{
		var h = new[]
		{
			new BenchHistoryEntry { Date = new DateTime(2026, 11, 1), Key = "score", Metrics = { ["score"] = 980 } },
			new BenchHistoryEntry { Date = new DateTime(2026, 12, 1), Key = "score", Metrics = { ["score"] = 1040 } }
		};
		List<LabRun> r = LabService.FromHistory(h, Array.Empty<LabRun>());
		Assert.Equal(2, r.Count);
		Assert.All(r, (LabRun x) => Assert.Equal("Punteggio complessivo", x.TestName));
		Assert.All(LabSeries.Group(r), (LabSeries s) => Assert.True(s.ReadOnly));
		string trend = BenchText.Trend(h.Select((BenchHistoryEntry e) => (e.Date, e.Metrics["score"])).ToList(), higherBetter: true);
		Assert.Contains("+6% (migliorato)", trend);
		Assert.Contains("peggiorato", BenchText.Trend(new[] { (h[0].Date, 60.0), (h[1].Date, 70.0) }, higherBetter: false));
	}

	[Fact]
	public void Le_registrazioni_dei_confronti_salvati_si_vedono_senza_doppioni()
	{
		SavedCapture Cap(double fps, string note = "") => new SavedCapture
		{
			File = "x.csv", Application = "cod.exe", Format = "PresentMon 2",
			Info = new CaptureInfo { Game = "cod", Resolution = "2560x1440", Preset = "Alto", Note = note },
			Stats = new FrameStats { AverageFps = fps, OnePercentLowFps = fps / 2, MedianFrameMs = 1000 / fps, P99FrameMs = 2000 / fps, DurationSeconds = 60 }
		};
		var c = new SavedComparison { Date = new DateTime(2026, 12, 10), Before = Cap(100), After = Cap(120, "driver nuovo") };
		// Lo stesso «prima» usato in un secondo confronto non si ripete.
		var again = new SavedComparison { Date = c.Date.AddHours(1), Before = Cap(100), After = Cap(110) };
		List<LabRun> r = LabService.FromComparisons(new[] { c, again }, Array.Empty<LabRun>());
		Assert.Equal(new[] { "driver nuovo", "prima", "dopo" }, r.Select((LabRun x) => x.Label));
		Assert.Equal(new[] { "driver nuovo", "prima" }, LabSeries.Group(r.Take(2)).Select((LabSeries s) => s.Last.Label));
		Assert.All(r, (LabRun x) => Assert.Equal(("fps:cod", "2560x1440", "Alto"), (x.TestId, x.Conditions.Resolution, x.Conditions.Preset)));
		Assert.All(LabSeries.Group(r), (LabSeries s) => Assert.True(s.ReadOnly));
		Assert.Single(LabService.FromComparisons(new[] { c }, new[] { r[0] }));
	}
}
