using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Cartella temporanea che si cancella da sola.</summary>
internal sealed class TempDir : IDisposable
{
	public string Path { get; } = Directory.CreateTempSubdirectory("turbopc-test-").FullName;

	public string File(string name) => System.IO.Path.Combine(Path, name);

	public void Dispose() => Directory.Delete(Path, recursive: true);
}

public class LabTests
{
	private static MachineSnapshot Snap(string id, params (string Key, string? Value)[] facts) => new MachineSnapshot
	{
		Id = id,
		Date = new DateTime(2026, 12, 20),
		Facts = facts.Select(((string Key, string? Value) f) => new SnapshotFact { Key = f.Key, Name = f.Key, Group = "Driver", Value = f.Value }).ToList()
	};

	private static LabRun Run(double value, string snap = "a", string test = "cpu3", Action<LabRun>? edit = null)
	{
		var r = new LabRun
		{
			Date = new DateTime(2026, 12, 20),
			TestId = test,
			TestName = test,
			Method = "m3",
			SnapshotId = snap,
			Metrics = { new LabMetric { Key = "single", Name = "Single", Unit = "punti", Value = value } },
			Conditions = new LabConditions { Recorded = true, CpuLoadBefore = 2, OnBattery = false, PowerPlan = "Bilanciato", GameMode = false }
		};
		edit?.Invoke(r);
		return r;
	}

	private static readonly MachineSnapshot[] Snaps = { Snap("a", ("driver", "1.0")), Snap("b", ("driver", "2.0")) };

	private static LabRun[] Three(double v, string snap, Action<LabRun>? edit = null) => new[] { Run(v * 0.995, snap, edit: edit), Run(v, snap, edit: edit), Run(v * 1.005, snap, edit: edit) };

	// ---------- Confronto ----------

	[Fact]
	public void Differenza_oltre_il_margine_con_tre_prove_da_un_giudizio()
	{
		LabComparison c = LabComparison.Compare(Three(1000, "a"), Three(1100, "b"), Snaps);
		Assert.Equal(Comparability.Comparable, c.Status);
		Assert.False(c.Provisional);
		LabDelta m = Assert.Single(c.Metrics);
		Assert.Equal(MetricVerdict.Better, m.Verdict);
		Assert.Equal(10.0, m.ChangePercent!.Value, 3);
		Assert.Equal("driver: 1.0 → 2.0", Assert.Single(c.Changes).Text);
		Assert.Equal("Meglio", c.Headline);
	}

	[Fact]
	public void Differenza_dentro_il_margine_non_e_un_miglioramento()
	{
		LabComparison c = LabComparison.Compare(Three(1000, "a"), Three(1020, "b"), Snaps);
		Assert.Equal(MetricVerdict.Same, c.Metrics[0].Verdict);
		Assert.Equal("Nessuna differenza misurabile", c.Headline);
	}

	[Fact]
	public void Prove_molto_variabili_allargano_il_margine()
	{
		LabRun[] before = { Run(900), Run(1000), Run(1100) };
		LabComparison c = LabComparison.Compare(before, Three(1080, "b"), Snaps);
		Assert.True(c.Metrics[0].NoisePercent > 10);
		Assert.Equal(MetricVerdict.Same, c.Metrics[0].Verdict);
	}

	[Fact]
	public void Una_sola_prova_per_parte_e_provvisoria()
	{
		LabComparison c = LabComparison.Compare(new[] { Run(1000) }, new[] { Run(1200, "b") }, Snaps);
		Assert.True(c.Provisional);
		Assert.Contains("provvisorio", c.Headline);
	}

	[Fact]
	public void Misura_dove_basso_e_meglio()
	{
		Action<LabRun> latency = (LabRun r) => r.Metrics[0].HigherIsBetter = false;
		Assert.Equal(MetricVerdict.Worse, LabComparison.Compare(Three(70, "a", latency), Three(80, "b", latency), Snaps).Metrics[0].Verdict);
	}

	[Fact]
	public void Test_o_metodo_diversi_non_sono_confrontabili()
	{
		LabComparison t = LabComparison.Compare(new[] { Run(1) }, new[] { Run(2, test: "ram3") }, Snaps);
		Assert.Equal(Comparability.NotComparable, t.Status);
		Assert.Empty(t.Metrics);
		LabComparison m = LabComparison.Compare(new[] { Run(1) }, new[] { Run(2, edit: (LabRun r) => r.Method = "m4") }, Snaps);
		Assert.Equal(Comparability.NotComparable, m.Status);
		Assert.All(m.Metrics, (LabDelta d) => Assert.Equal(MetricVerdict.NoVerdict, d.Verdict));
	}

	[Fact]
	public void Batteria_preset_e_pc_occupato_bloccano_il_confronto()
	{
		foreach (Action<LabRun> edit in new Action<LabRun>[]
		{
			(LabRun r) => r.Conditions.OnBattery = true,
			(LabRun r) => r.Conditions.CpuLoadBefore = 40
		})
		{
			Assert.Equal(Comparability.NotComparable, LabComparison.Compare(Three(1000, "a"), Three(900, "b", edit), Snaps).Status);
		}
		LabComparison p = LabComparison.Compare(Three(100, "a", (LabRun r) => r.Conditions.Preset = "Alto"), Three(120, "b", (LabRun r) => r.Conditions.Preset = "Basso"), Snaps);
		Assert.Equal(Comparability.NotComparable, p.Status);
	}

	[Fact]
	public void Senza_condizioni_senza_fotografia_o_scritti_a_mano_nessun_giudizio()
	{
		LabComparison[] all =
		{
			LabComparison.Compare(Three(1000, "a"), Three(2000, "b", (LabRun r) => r.Conditions = new LabConditions()), Snaps),
			LabComparison.Compare(Three(1000, "a"), Three(2000, "sparita"), Snaps),
			LabComparison.Compare(Three(1000, "a"), Three(2000, "b", (LabRun r) => r.Origin = DataOrigin.Imported), Snaps),
			LabComparison.Compare(Three(1000, "a", (LabRun r) => r.Origin = DataOrigin.Manual), Three(2000, "b", (LabRun r) => r.Origin = DataOrigin.Manual), Snaps)
		};
		Assert.All(all, (LabComparison c) =>
		{
			Assert.Equal(Comparability.NotVerifiable, c.Status);
			Assert.NotEmpty(c.Unverified);
			Assert.Equal(MetricVerdict.NoVerdict, c.Metrics[0].Verdict);
		});
	}

	[Fact]
	public void Piu_cambiamenti_insieme_vengono_segnalati()
	{
		MachineSnapshot[] s = { Snap("a", ("driver", "1"), ("bios", "1")), Snap("b", ("driver", "2"), ("bios", "2")) };
		Assert.Contains(LabComparison.Compare(Three(1000, "a"), Three(1100, "b"), s).Warnings, (string w) => w.Contains("2 cose"));
	}

	[Fact]
	public void Sensore_assente_resta_non_misurato_e_non_zero()
	{
		LabRun a = Run(1000, edit: (LabRun r) => r.Sensors.Add(new SensorStat { Key = "cpu_temp", Name = "Temperatura CPU", Unit = "°C", Source = "x", Average = 70, Max = 80, Samples = 9 }));
		SensorDelta d = Assert.Single(LabComparison.Compare(new[] { a }, new[] { Run(1000, "b") }, Snaps).Sensors);
		Assert.Equal(70, d.Before);
		Assert.Null(d.After);
		Assert.Contains("non misurato dopo", d.Note);
	}

	[Fact]
	public void La_stessa_prova_non_si_confronta_con_se_stessa()
	{
		LabRun r = Run(1);
		Assert.Equal(Comparability.NotComparable, LabComparison.Compare(new[] { r }, new[] { r }, Snaps).Status);
	}

	// ---------- Fotografie ----------

	[Fact]
	public void Dato_non_letto_non_e_un_cambiamento()
	{
		SnapshotChange c = Assert.Single(SnapshotDiff.Compare(Snap("a", ("ram", "32 GB")), Snap("b", ("ram", null))));
		Assert.Equal(ChangeKind.Unknown, c.Kind);
		Assert.Contains("non verificabile", c.Text);
	}

	[Fact]
	public void Dispositivi_nuovi_e_spariti()
	{
		List<SnapshotChange> c = SnapshotDiff.Compare(Snap("a", ("x", "1")), Snap("b", ("y", "2")));
		Assert.Equal(new[] { ChangeKind.Removed, ChangeKind.Added }, c.Select((SnapshotChange x) => x.Kind));
	}

	[Fact]
	public void Fotografia_dopo_solo_quando_serve()
	{
		var boot = new DateTime(2026, 12, 20, 8, 0, 0);
		Assert.True(LabService.ReadyForAfter(new PendingUpdate { BootTime = boot }, boot));
		Assert.False(LabService.ReadyForAfter(new PendingUpdate { BootTime = boot, NeedsReboot = true }, boot.AddSeconds(5)));
		Assert.True(LabService.ReadyForAfter(new PendingUpdate { BootTime = boot, NeedsReboot = true }, boot.AddHours(3)));
	}

	// ---------- Archivio ----------

	[Fact]
	public void Archivio_salva_e_rilegge()
	{
		using var dir = new TempDir();
		var store = new LabStore(dir.Path);
		LabRun r = Run(1234.5);
		store.Add(r);
		LabRun back = Assert.Single(new LabStore(dir.Path).Runs());
		Assert.Equal(1234.5, back.Metrics[0].Value);
		Assert.True(back.Conditions.Recorded);
		back.Label = "nuova";
		store.Update(back);
		Assert.Equal("nuova", store.Runs()[0].Label);
		store.DeleteRuns(new[] { back.Id });
		Assert.Empty(store.Runs());
	}

	[Fact]
	public void File_illeggibile_viene_messo_da_parte_non_sovrascritto()
	{
		using var dir = new TempDir();
		File.WriteAllText(dir.File("prove.json"), "{ rotto");
		var store = new LabStore(dir.Path);
		Assert.Empty(store.Runs());
		store.Add(Run(1));
		Assert.Equal("{ rotto", File.ReadAllText(Assert.Single(Directory.GetFiles(dir.Path, "*.illeggibile-*"))));
		Assert.Single(store.Runs());
	}

	[Fact]
	public void Fotografia_uguale_si_riusa_ma_quella_con_etichetta_si_salva()
	{
		using var dir = new TempDir();
		var store = new LabStore(dir.Path);
		MachineSnapshot a = store.AddSnapshot(Snap("a", ("d", "1")));
		Assert.Equal("a", store.AddSnapshot(Snap("b", ("d", "1"))).Id);
		MachineSnapshot labelled = Snap("c", ("d", "1"));
		labelled.Label = "Prima di: driver";
		Assert.Equal("c", store.AddSnapshot(labelled).Id);
		Assert.Equal("e", store.AddSnapshot(Snap("e", ("d", "2"))).Id);
		Assert.Equal(3, store.Snapshots().Count);
	}

	// ---------- Serie ripetute ----------

	private static LabCapture NoSensors(BenchConditions c) => LabCapture.StartWith(c, new SensorHub(Array.Empty<ISensorSource>()));

	[Fact]
	public async Task Serie_registra_condizioni_ogni_volta_e_scarta_quella_annullata()
	{
		var saved = new List<LabRun>();
		int checks = 0;
		using var cts = new CancellationTokenSource();
		int calls = 0;
		var runner = new LabRunner(() => { checks++; return new BenchConditions(checks, false, "Piano", new List<string>()); }, NoSensors, (LabRun r) => { saved.Add(r); return Task.FromResult<LabRun?>(r); }) { Pause = TimeSpan.Zero };
		LabTestResult? Body(Action<string> p, CancellationToken ct)
		{
			if (++calls == 3)
			{
				cts.Cancel();
			}
			return new LabTestResult(new Dictionary<string, double> { ["single"] = 100 + calls, ["multi"] = 0 }, 1.5);
		}
		List<LabRun> done = await runner.RunAsync(new (string, LabRunner.TestBody)[] { ("cpu3", Body) }, 5, "etichetta", (string _) => { }, cts.Token);
		Assert.Equal(2, done.Count);
		Assert.Equal(2, saved.Count);
		Assert.Equal(new double?[] { 1, 2 }, saved.Select((LabRun r) => r.Conditions.CpuLoadBefore));
		Assert.All(saved, (LabRun r) => Assert.Equal("etichetta", r.Label));
		// «multi» = 0 vuol dire non misurato: non si salva.
		Assert.Equal("single", Assert.Single(saved[0].Metrics).Key);
	}

	[Fact]
	public void Prove_ravvicinate_formano_una_serie()
	{
		LabRun a = Run(1);
		a.Session = "s1";
		LabRun b = Run(2);
		b.Date = a.Date.AddMinutes(5);
		Assert.Equal("s1", LabService.SessionFor(b, new[] { a }));
		b.SnapshotId = "altro";
		Assert.NotEqual("s1", LabService.SessionFor(b, new[] { a }));
	}

	[Fact]
	public void Storico_precedente_si_vede_ma_senza_condizioni()
	{
		var h = new BenchHistoryEntry { Date = new DateTime(2026, 11, 25), Key = "cpu3", Metrics = { ["single"] = 1000, ["multi"] = 12000 } };
		var score = new BenchHistoryEntry { Date = h.Date, Key = "score", Metrics = { ["score"] = 1000 } };
		LabRun r = LabService.FromHistory(new[] { h, score }, Array.Empty<LabRun>())[0];
		Assert.False(r.Conditions.Recorded);
		Assert.Null(r.SnapshotId);
		// Già presente nel Lab: non si mostra due volte.
		Assert.Empty(LabService.FromHistory(new[] { h }, new[] { r }));
	}

	// ---------- Sensori ----------

	private sealed class FakeSource : ISensorSource
	{
		public Func<IReadOnlyList<SensorReading>> OnRead = () => Array.Empty<SensorReading>();

		public IReadOnlyList<SensorReading> Read() => OnRead();

		public void Dispose()
		{
		}
	}

	[Fact]
	public void Riassunto_dei_sensori_conta_solo_le_letture_vere()
	{
		int n = 0;
		var ok = new FakeSource { OnRead = () => ++n == 2 ? Array.Empty<SensorReading>() : new[] { new SensorReading("t", "T", "°C", "f", n * 10) } };
		var broken = new FakeSource { OnRead = () => throw new InvalidOperationException() };
		using var hub = new SensorHub(new ISensorSource[] { broken, ok });
		var s = new SensorSampler(hub.Read);
		s.SampleOnce();
		s.SampleOnce();
		s.SampleOnce();
		SensorStat t = Assert.Single(s.Stop());
		Assert.Equal(2, t.Samples);
		Assert.Equal(20, t.Average);
		Assert.Equal(10, t.Min);
		Assert.Equal(30, t.Max);
	}

	private static byte[] Afterburner(DateTimeOffset at, params (uint Device, uint Id, float Value)[] entries)
	{
		const int header = 32;
		const int size = 1324;
		byte[] d = new byte[header + entries.Length * size];
		BitConverter.GetBytes(0x4D41484Du).CopyTo(d, 0);
		BitConverter.GetBytes((uint)header).CopyTo(d, 8);
		BitConverter.GetBytes((uint)entries.Length).CopyTo(d, 12);
		BitConverter.GetBytes((uint)size).CopyTo(d, 16);
		BitConverter.GetBytes((uint)at.ToUnixTimeSeconds()).CopyTo(d, 20);
		for (int i = 0; i < entries.Length; i++)
		{
			int o = header + i * size;
			BitConverter.GetBytes(entries[i].Value).CopyTo(d, o + 1300);
			BitConverter.GetBytes(entries[i].Device).CopyTo(d, o + 1316);
			BitConverter.GetBytes(entries[i].Id).CopyTo(d, o + 1320);
		}
		return d;
	}

	[Fact]
	public void Afterburner_solo_il_totale_del_processore_e_solo_se_recente()
	{
		DateTimeOffset now = DateTimeOffset.UtcNow;
		byte[] d = Afterburner(now, (0, 0x80, 50), (uint.MaxValue, 0x80, 61.5f), (uint.MaxValue, 0x100, 88), (0, 0x61, 65));
		IReadOnlyList<SensorReading> r = AfterburnerSource.Parse(d, now);
		Assert.Equal(new[] { ("cpu_temp", 61.5), ("cpu_power", 88.0) }, r.Select((SensorReading x) => (x.Key, x.Value)));
		// Senza la voce del processore intero vale il core più caldo, dichiarato come tale.
		Assert.Equal(new[] { ("cpu_temp_core", 57.0) }, AfterburnerSource.Parse(Afterburner(now, (0, 0x80, 50), (1, 0x80, 57), (2, 0x80, 300)), now).Select((SensorReading x) => (x.Key, x.Value)));
		Assert.Empty(AfterburnerSource.Parse(d, now.AddMinutes(5)));
		Assert.Empty(AfterburnerSource.Parse(new byte[100], now));
		Assert.Empty(AfterburnerSource.Parse(Afterburner(now, (uint.MaxValue, 0x80, float.MaxValue), (uint.MaxValue, 0x100, 0)), now));
	}

	// ---------- Importazione ----------

	private const string Cdm = "------------------------------------------------------------------------------\r\nCrystalDiskMark 8.0.6 x64 (C) 2007-2024 hiyohiyo\r\n                                  Crystal Dew World: https://crystalmark.info/\r\n------------------------------------------------------------------------------\r\n* MB/s = 1,000,000 bytes/s [SATA/600 = 600,000,000 bytes/s]\r\n* KB = 1000 bytes, KiB = 1024 bytes\r\n\r\n[Read]\r\n  SEQ    1MiB (Q=  8, T= 1):  7054.123 MB/s [   6727.3 IOPS] <  1188.45 us>\r\n  RND    4KiB (Q=  1, T= 1):    85.201 MB/s [  20800.0 IOPS] <    47.90 us>\r\n\r\n[Write]\r\n  SEQ    1MiB (Q=  8, T= 1):  6500.000 MB/s [   6198.9 IOPS] <  1289.00 us>\r\n  RND    4KiB (Q=  1, T= 1):     0.000 MB/s [      0.0 IOPS] <     0.00 us>\r\n\r\nProfile: Default\r\n   Test: 1 GiB (x5) [C: 45% (419/931GiB)]\r\n   Mode: [Admin]\r\n   Time: Measure 5 sec / Interval 5 sec \r\n   Date: 2026/12/20 18:30:05\r\n     OS: Windows 11 Pro 26H2\r\n";

	[Fact]
	public void CrystalDiskMark_salvato_in_utf16()
	{
		using var dir = new TempDir();
		File.WriteAllText(dir.File("cdm.txt"), Cdm, Encoding.Unicode);
		LabRun r = Assert.Single(LabImport.Load(dir.File("cdm.txt")));
		Assert.Equal("cdm:C", r.TestId);
		Assert.Equal(new DateTime(2026, 12, 20, 18, 30, 5), r.Date);
		Assert.Equal("CrystalDiskMark 8.0.6, 1 GiB (x5), profilo Default, Admin", r.Method);
		Assert.Equal(DataOrigin.Imported, r.Origin);
		// Tre velocità e tre latenze: la scrittura casuale a zero non è stata eseguita.
		Assert.Equal(6, r.Metrics.Count);
		Assert.Equal(7054.123, r.Metrics[0].Value);
		Assert.False(r.Metrics[1].HigherIsBetter);
		Assert.False(r.Conditions.Recorded);
	}

	[Fact]
	public void Risultati_esportati_da_turbopc()
	{
		string json = "{\"App\":\"TurboPC\",\"Version\":\"2.8.1\",\"Method\":3,\"Date\":\"2026-12-01T10:00:00\",\"Pc\":{\"Nome\":\"ALTRO\"},\"Results\":{\"cpu3\":{\"Text\":\"\",\"Value\":1,\"Date\":\"2026-12-01T09:00:00\",\"Metrics\":{\"single\":900,\"multi\":9000},\"Spread\":1.2,\"Warnings\":[]},\"disk3_C\":{\"Date\":\"2026-12-01T09:05:00\",\"Metrics\":{\"seqread\":5000}},\"disk3_sys\":{\"Date\":\"2026-12-01T09:05:00\",\"Metrics\":{\"seqread\":5000}}}}";
		List<LabRun> r = LabImport.FromTurboPc(json, "altro.json");
		Assert.Equal(new[] { "cpu3", "disk3_C" }, r.Select((LabRun x) => x.TestId));
		Assert.Contains("ALTRO", r[0].Source);
		Assert.All(r, (LabRun x) => Assert.Equal(DataOrigin.Imported, x.Origin));
		Assert.Throws<CaptureFormatException>(() => LabImport.FromTurboPc("{\"a\":1}", "x.json"));
	}

	[Fact]
	public void Csv_generico_e_suoi_errori()
	{
		LabRun r = Assert.Single(LabImport.FromCsv(LabImport.CsvExample, "c.csv"));
		Assert.Equal(2, r.Metrics.Count);
		Assert.StartsWith("ext:", r.TestId);
		foreach (string bad in new[] { "oggi;T;1;m;u;1;alto", "2026-12-20;T;1;m;u;boh;alto", "2026-12-20;T;1;m;u;1;forse", "2026-12-20;T;1" })
		{
			Assert.Contains("Riga 2", Assert.Throws<CaptureFormatException>(() => LabImport.FromCsv(LabImport.CsvHeader + "\n" + bad, "c.csv")).Message);
		}
	}

	[Fact]
	public void Cattura_dei_fotogrammi_e_file_sconosciuto()
	{
		using var dir = new TempDir();
		File.WriteAllText(dir.File("f.csv"), "Application,MsBetweenPresents\n" + string.Concat(Enumerable.Repeat("gioco.exe,10\n", 200)));
		LabRun r = Assert.Single(LabImport.Load(dir.File("f.csv")));
		Assert.Equal("fps:gioco", r.TestId);
		Assert.Equal(100, r.Metrics.First((LabMetric m) => m.Key == "avg").Value, 6);
		File.WriteAllText(dir.File("x.txt"), "3DMark 12345");
		Assert.Contains("Formato non riconosciuto", Assert.Throws<CaptureFormatException>(() => LabImport.Load(dir.File("x.txt"))).Message);
		Assert.Empty(LabImport.OnlyNew(LabImport.Load(dir.File("f.csv")), new[] { r }));
	}

	[Theory]
	[InlineData("1893", 1893)]
	[InlineData("12,5", 12.5)]
	[InlineData("12.5", 12.5)]
	[InlineData("1.234,5", 1234.5)]
	[InlineData("1,234.5", 1234.5)]
	public void Numeri_italiani_e_inglesi(string text, double expected)
	{
		Assert.True(LabImport.Number(text, out double v));
		Assert.Equal(expected, v);
	}

	[Fact]
	public void Risultato_scritto_a_mano_resta_segnato()
	{
		LabRun r = LabImport.Manual("3DMark Time Spy", "2.29", "Punteggio", "punti", "21500", true, DateTime.Now);
		Assert.Equal(DataOrigin.Manual, r.Origin);
		Assert.Throws<CaptureFormatException>(() => LabImport.Manual("x", "", "y", "", "tanto", true, DateTime.Now));
	}

	// ---------- Collaudo ----------

	[Fact]
	public void Modalita_di_collaudo_copia_i_dati_senza_toccare_gli_originali()
	{
		using var dir = new TempDir();
		string real = Directory.CreateDirectory(dir.File("vero")).FullName;
		File.WriteAllText(Path.Combine(real, "benchmark.json"), "{}");
		File.WriteAllText(Path.Combine(real, "impostazioni.json"), "{}");
		File.WriteAllText(Path.Combine(real, "modalita-gioco.json"), "{}");
		string test = dir.File("prova");
		Assert.Equal(1, TestMode.Seed(real, test));
		Assert.Equal(new[] { "benchmark.json" }, Directory.GetFiles(test).Select(Path.GetFileName));
		Assert.Equal(3, Directory.GetFiles(real).Length);
		Assert.Equal(0, TestMode.Seed(real, test));
		Assert.Null(TestMode.FindDataDir(dir.Path));
		File.WriteAllText(dir.File(TestMode.MarkerFile), "");
		Assert.Equal(dir.File(TestMode.DataFolder), TestMode.FindDataDir(dir.Path));
	}

	[Fact]
	public void Versione_di_collaudo_vale_come_la_versione_finale()
	{
		Assert.Equal(SelfUpdate.ParseVersion("2.9.0"), SelfUpdate.ParseVersion("2.9.0-collaudo.1"));
	}
}
