using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Import e confronto delle acquisizioni di PresentMon con dati noti, incompleti e malformati.</summary>
public class FrameCaptureTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "turbopc-test-fps-" + Guid.NewGuid().ToString("N"));

	public FrameCaptureTests()
	{
		Directory.CreateDirectory(_dir);
	}

	public void Dispose()
	{
		try
		{
			Directory.Delete(_dir, recursive: true);
		}
		catch
		{
		}
	}

	private const string Pm1Header = "Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,Dropped,TimeInSeconds,MsInPresentAPI,MsBetweenPresents,MsBetweenDisplayChange,MsUntilRenderComplete,MsUntilDisplayed";

	private const string Pm2Header = "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,FrameType,CPUStartTime,FrameTime,CPUBusy,CPUWait,GPULatency,GPUTime,GPUBusy,GPUWait,DisplayLatency,DisplayedTime,AnimationError,ClickToPhotonLatency";

	private static string Pm1Row(string app, double ms, double t) => app + ",1234,0x1,DXGI,0,0,1,Hardware: Independent Flip,0," + t.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + ",0.2," + ms.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) + ",8.0,4.0,9.0";

	private static string Pm2Row(string app, double ms) => app + ",1234,0x1,DXGI,0,0,1,Hardware: Independent Flip,Application,0.0," + ms.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture) + ",5,1,2,6,6,0,9,8,0,NA";

	/// <summary>CSV PresentMon 1.x: «frames» fotogrammi da «ms» ms, poi «slow» fotogrammi da «slowMs».</summary>
	private static string Pm1(string app, int frames, double ms, int slow = 0, double slowMs = 0)
	{
		var sb = new StringBuilder(Pm1Header + "\n");
		double t = 0;
		for (int i = 0; i < frames; i++)
		{
			t += ms / 1000;
			sb.AppendLine(Pm1Row(app, ms, t));
		}
		for (int i = 0; i < slow; i++)
		{
			t += slowMs / 1000;
			sb.AppendLine(Pm1Row(app, slowMs, t));
		}
		return sb.ToString();
	}

	private static FrameCapture Parse(string csv, string? app = null) => FrameCaptureReader.Parse(new StringReader(csv), "prova.csv", app);

	private static CaptureInfo Info(string game = "RainbowSix", string res = "2560x1440", string preset = "Alto", string build = "24H2 (26100.1)", string driver = "NVIDIA GeForce RTX 4070 32.0.15.6094")
		=> new CaptureInfo { Game = game, Resolution = res, Preset = preset, WindowsBuild = build, Driver = driver };

	// ---------- Statistiche con dati noti ----------

	[Fact]
	public void Statistiche_con_dati_noti()
	{
		// 1000 fotogrammi da 10 ms + 10 da 50 ms: 10,5 s, 1010 fotogrammi.
		var frames = Enumerable.Repeat(10.0, 1000).Concat(Enumerable.Repeat(50.0, 10)).ToList();
		FrameStats s = FrameCaptureReader.Compute(frames);
		Assert.Equal(1010, s.Frames);
		Assert.Equal(10.5, s.DurationSeconds, 6);
		Assert.Equal(1010 / 10.5, s.AverageFps, 6);
		Assert.Equal(20.0, s.OnePercentLowFps, 6); // l'1% più lento sono i 10 fotogrammi da 50 ms
		Assert.Equal(20.0, s.PointOnePercentLowFps!.Value, 6);
		Assert.Equal(10.0, s.MedianFrameMs, 6);
		Assert.Equal(10.0, s.P99FrameMs, 6);
		Assert.Equal(50.0, s.MaxFrameMs, 6);
		Assert.Equal(10, s.Stutters);
	}

	[Fact]
	public void Percentile_interpola()
	{
		double[] sorted = { 1, 2, 3, 4 };
		Assert.Equal(2.5, FrameCaptureReader.Percentile(sorted, 50), 6);
		Assert.Equal(4, FrameCaptureReader.Percentile(sorted, 100), 6);
		Assert.Equal(1, FrameCaptureReader.Percentile(sorted, 0), 6);
	}

	[Fact]
	public void Pochi_fotogrammi_niente_0_1_percent_low()
	{
		FrameStats s = FrameCaptureReader.Compute(Enumerable.Repeat(16.0, 200).ToList());
		Assert.Null(s.PointOnePercentLowFps);
		Assert.Equal(62.5, s.OnePercentLowFps, 6);
	}

	// ---------- Lettura dei formati ----------

	[Fact]
	public void Legge_PresentMon_1_da_file()
	{
		string path = Path.Combine(_dir, "r6_prima.csv");
		File.WriteAllText(path, Pm1("RainbowSix.exe", 6000, 10.0));
		FrameCapture c = FrameCaptureReader.Load(path);
		Assert.Equal("r6_prima.csv", c.SourceFile);
		Assert.Equal("PresentMon 1 / OCAT / FrameView", c.Format);
		Assert.Equal("RainbowSix.exe", c.Application);
		Assert.Equal(6000, c.Stats.Frames);
		Assert.Equal(60.0, c.Stats.DurationSeconds, 3);
		Assert.Equal(100.0, c.Stats.AverageFps, 3);
		Assert.Empty(c.Warnings);
	}

	[Fact]
	public void Legge_PresentMon_2_con_colonne_NA()
	{
		var sb = new StringBuilder(Pm2Header + "\n");
		for (int i = 0; i < 4000; i++)
		{
			sb.AppendLine(Pm2Row("RainbowSix.exe", 8.0));
		}
		FrameCapture c = Parse(sb.ToString());
		Assert.Equal("PresentMon 2", c.Format);
		Assert.Equal(125.0, c.Stats.AverageFps, 3);
		Assert.Equal(32.0, c.Stats.DurationSeconds, 3);
		Assert.Equal(0, c.SkippedRows);
	}

	[Fact]
	public void Con_piu_programmi_usa_quello_con_piu_fotogrammi_e_lo_dice()
	{
		string csv = Pm1("RainbowSix.exe", 4000, 10.0) + string.Join("\n", Enumerable.Range(0, 300).Select((int i) => Pm1Row("dwm.exe", 16.6, i))) + "\n";
		FrameCapture c = Parse(csv);
		Assert.Equal("RainbowSix.exe", c.Application);
		Assert.Equal(new[] { "dwm.exe" }, c.OtherApplications);
		Assert.Contains(c.Warnings, (string w) => w.Contains("dwm.exe"));
		Assert.Equal(4000, c.Stats.Frames);

		FrameCapture d = Parse(csv, "dwm.exe");
		Assert.Equal(300, d.Stats.Frames);
	}

	[Fact]
	public void Programma_richiesto_assente_e_un_errore_chiaro()
	{
		var ex = Assert.Throws<CaptureFormatException>(() => Parse(Pm1("RainbowSix.exe", 100, 10.0), "Valorant.exe"));
		Assert.Contains("Valorant.exe", ex.Message);
	}

	[Fact]
	public void Csv_semplice_con_punto_e_virgola_e_virgola_decimale()
	{
		var sb = new StringBuilder("// esportato a mano\nframe;ms\n");
		for (int i = 0; i < 3000; i++)
		{
			sb.AppendLine(i + ";12,5");
		}
		FrameCapture c = Parse(sb.ToString());
		Assert.Equal(80.0, c.Stats.AverageFps, 3);
		Assert.StartsWith("CSV con tempi dei fotogrammi", c.Format);
		Assert.Equal("", c.Application);
	}

	[Fact]
	public void Virgolette_nelle_celle()
	{
		string csv = "Application,MsBetweenPresents\n\"Gioco, edizione speciale.exe\",10\n\"Gioco, edizione speciale.exe\",20\n";
		FrameCapture c = Parse(csv);
		Assert.Equal("Gioco, edizione speciale.exe", c.Application);
		Assert.Equal(2, c.Stats.Frames);
		Assert.Equal(15.0, c.Stats.MedianFrameMs, 6);
	}

	// ---------- CSV incompleti o sbagliati ----------

	[Fact]
	public void Righe_incomplete_vengono_scartate_e_contate()
	{
		string csv = Pm1("RainbowSix.exe", 5000, 10.0)
			+ "RainbowSix.exe,1234,0x1\n"                         // riga troncata
			+ Pm1Row("RainbowSix.exe", 0, 1).Replace(",0.0000,", ",NA,") + "\n" // valore non numerico
			+ Pm1Row("RainbowSix.exe", -5, 1) + "\n"              // negativo
			+ Pm1Row("RainbowSix.exe", 0, 1) + "\n";              // zero
		FrameCapture c = Parse(csv);
		Assert.Equal(5000, c.Stats.Frames);
		Assert.Equal(4, c.SkippedRows);
		Assert.Contains(c.Warnings, (string w) => w.Contains("4 righe"));
	}

	[Fact]
	public void Ultima_riga_tagliata_a_meta_non_rompe_la_lettura()
	{
		// PresentMon interrotto mentre scriveva: l'ultima riga si ferma prima della colonna dei tempi.
		string csv = Pm1("RainbowSix.exe", 3500, 10.0) + "RainbowSix.exe,1234,0x1,DXGI,0,0,1,Hardw";
		FrameCapture c = Parse(csv);
		Assert.Equal(3500, c.Stats.Frames);
		Assert.Equal(1, c.SkippedRows);
	}

	[Fact]
	public void Senza_colonna_dei_tempi_e_un_errore_chiaro()
	{
		var ex = Assert.Throws<CaptureFormatException>(() => Parse("Application,ProcessID,Runtime\nGioco.exe,1,DXGI\n"));
		Assert.Contains("colonna", ex.Message);
	}

	[Fact]
	public void Solo_intestazione_e_un_errore_chiaro()
	{
		var ex = Assert.Throws<CaptureFormatException>(() => Parse(Pm1Header + "\n"));
		Assert.Contains("Nessun fotogramma valido", ex.Message);
	}

	[Fact]
	public void File_vuoto_o_non_csv_e_un_errore_chiaro()
	{
		Assert.Throws<CaptureFormatException>(() => Parse(""));
		Assert.Throws<CaptureFormatException>(() => Parse("questo non è un csv\nma un testo qualunque\n"));
	}

	[Fact]
	public void Tutti_i_valori_non_numerici_e_un_errore_chiaro()
	{
		string csv = Pm1Header + "\n" + string.Join("\n", Enumerable.Range(0, 20).Select((int _) => "Gioco.exe,1,0x1,DXGI,0,0,1,x,0,1,0.2,NA,1,1,1"));
		var ex = Assert.Throws<CaptureFormatException>(() => Parse(csv));
		Assert.Contains("20 righe", ex.Message);
	}

	[Fact]
	public void Acquisizione_troppo_breve_segnalata()
	{
		FrameCapture c = Parse(Pm1("RainbowSix.exe", 1500, 10.0)); // 15 s
		Assert.Contains(c.Warnings, (string w) => w.Contains("troppo breve"));
		FrameCapture d = Parse(Pm1("RainbowSix.exe", 500, 100.0)); // 50 s ma solo 500 fotogrammi
		Assert.Contains(d.Warnings, (string w) => w.Contains("troppo breve"));
	}

	// ---------- Confronto ----------

	private static FrameCapture Cap(double ms, int frames, CaptureInfo? info = null, int slow = 0, double slowMs = 0, string app = "RainbowSix.exe")
	{
		FrameCapture c = Parse(Pm1(app, frames, ms, slow, slowMs));
		c.Info = info ?? Info();
		return c;
	}

	[Fact]
	public void Confronto_miglioramento_reale()
	{
		FrameCapture before = Cap(10.0, 6000, slow: 60, slowMs: 40);   // 100 fps, 1% low 25
		FrameCapture after = Cap(9.0, 6600, slow: 66, slowMs: 25);     // ~111 fps, 1% low 40
		CaptureComparison c = CaptureComparison.Compare(before, after);
		Assert.True(c.Comparable);
		Assert.Empty(c.Warnings);
		MetricDelta avg = c.Metrics.Single((MetricDelta m) => m.Name == "FPS medi");
		MetricDelta low = c.Metrics.Single((MetricDelta m) => m.Name == "1% low");
		Assert.True(avg.Improved);
		Assert.True(low.Improved);
		Assert.Equal(25.0, low.Before, 3);
		Assert.Equal(40.0, low.After, 3);
		Assert.Contains("FPS medi migliorati", c.Verdict);
		Assert.Contains("1% low migliorati", c.Verdict);
		Assert.Contains(c.Metrics, (MetricDelta m) => m.Name == "Tempo fotogramma 99° percentile" && m.Improved);
	}

	[Fact]
	public void Confronto_peggioramento()
	{
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 6000), Cap(12.0, 5000));
		Assert.Contains("FPS medi peggiorati", c.Verdict);
	}

	[Fact]
	public void Differenza_nel_margine_di_variabilita()
	{
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 6000), Cap(10.1, 5940));
		Assert.True(c.Comparable);
		Assert.Contains("Nessuna differenza misurabile", c.Verdict);
	}

	[Theory]
	[InlineData("game")]
	[InlineData("res")]
	[InlineData("preset")]
	public void Gioco_risoluzione_o_preset_diversi_non_confrontabili(string what)
	{
		CaptureInfo other = what switch
		{
			"game" => Info(game: "Valorant"),
			"res" => Info(res: "1920x1080"),
			_ => Info(preset: "Ultra")
		};
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 6000), Cap(9.0, 6600, other));
		Assert.False(c.Comparable);
		Assert.Single(c.Blocking);
		Assert.StartsWith("Le due acquisizioni non sono confrontabili", c.Verdict);
	}

	[Fact]
	public void Programma_misurato_diverso_non_confrontabile()
	{
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 6000), Cap(9.0, 6600, app: "Valorant.exe"));
		Assert.False(c.Comparable);
		Assert.Contains(c.Blocking, (string b) => b.Contains("Programma misurato"));
	}

	[Fact]
	public void Driver_o_Windows_diversi_sono_avvisi()
	{
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 6000), Cap(9.0, 6600, Info(driver: "NVIDIA 32.0.15.7000", build: "24H2 (26100.2)")));
		Assert.True(c.Comparable);
		Assert.Contains(c.Warnings, (string w) => w.StartsWith("Driver video diverso"));
		Assert.Contains(c.Warnings, (string w) => w.StartsWith("Build di Windows diverso"));
		Assert.Contains("meno affidabile", c.Verdict);
	}

	[Fact]
	public void Dati_mancanti_sono_non_verificabili()
	{
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 6000, new CaptureInfo()), Cap(9.0, 6600, new CaptureInfo()));
		Assert.True(c.Comparable);
		Assert.Contains(c.Warnings, (string w) => w.StartsWith("Gioco: non indicato in nessuna delle due prove"));
	}

	[Fact]
	public void Acquisizioni_brevi_o_di_durata_molto_diversa_segnalate()
	{
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 1500), Cap(10.0, 6000));
		Assert.Contains(c.Warnings, (string w) => w.Contains("«prima» è troppo breve"));
		Assert.Contains(c.Warnings, (string w) => w.Contains("durate molto diverse"));
	}

	// ---------- Salvataggio ----------

	[Fact]
	public void Confronti_salvati_con_i_dati_della_prova()
	{
		var store = new ComparisonStore(Path.Combine(_dir, "confronti.json"));
		Assert.Empty(store.Load());
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 6000), Cap(9.0, 6600));
		c.After.Info.Note = "modalità gioco attiva";
		store.Add(c, new DateTime(2026, 12, 14, 21, 30, 0));

		SavedComparison s = store.Load().Single();
		Assert.Equal("RainbowSix", s.Before.Info.Game);
		Assert.Equal("2560x1440", s.Before.Info.Resolution);
		Assert.Equal("Alto", s.Before.Info.Preset);
		Assert.Equal("24H2 (26100.1)", s.Before.Info.WindowsBuild);
		Assert.StartsWith("NVIDIA", s.Before.Info.Driver);
		Assert.Equal(60.0, s.Before.DurationSeconds, 3);
		Assert.Equal("modalità gioco attiva", s.After.Info.Note);
		Assert.True(s.Comparable);
		Assert.Equal(100.0, s.Before.Stats.AverageFps, 3);
	}

	[Fact]
	public void Confronto_corretto_aggiorna_quello_salvato()
	{
		var store = new ComparisonStore(Path.Combine(_dir, "confronti.json"));
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 6000), Cap(9.0, 6600));
		store.Add(c);
		c.After.Info.Note = "driver nuovo";
		store.Add(c, replaceLatest: true);
		SavedComparison s = store.Load().Single();
		Assert.Equal("driver nuovo", s.After.Info.Note);
		store.Add(c);
		Assert.Equal(2, store.Load().Count);
	}

	[Fact]
	public void Cronologia_limitata_e_file_rovinato_non_blocca()
	{
		string file = Path.Combine(_dir, "confronti.json");
		var store = new ComparisonStore(file);
		CaptureComparison c = CaptureComparison.Compare(Cap(10.0, 3000), Cap(9.0, 3300));
		for (int i = 0; i < 55; i++)
		{
			store.Add(c);
		}
		Assert.Equal(50, store.Load().Count);
		File.WriteAllText(file, "{ rovinato");
		Assert.Empty(store.Load());
		store.Add(c);
		Assert.Single(store.Load());
	}

	[Fact]
	public void Scatti_da_zero_a_qualcosa_non_e_piu_zero_per_cento()
	{
		FrameCapture before = Cap(10.0, 6000);                    // nessuno scatto
		FrameCapture after = Cap(10.0, 6000, slow: 5, slowMs: 60); // 5 scatti
		MetricDelta s = CaptureComparison.Compare(before, after).Metrics.Single((MetricDelta m) => m.Name.StartsWith("Scatti"));
		Assert.Equal(0, s.Before);
		Assert.Equal(5, s.After);
		Assert.Equal(100, s.ChangePercent);
		Assert.False(s.Improved);
	}

	[Fact]
	public void Legge_PresentMon_2_3_con_le_colonne_del_README_ufficiale()
	{
		// Colonne predefinite della 2.3 (README della console): il tempo del fotogramma è in MsBetweenPresents.
		const string header = "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,MsCPUBusy,MsCPUWait,MsGPULatency,MsGPUTime,MsGPUBusy,MsGPUWait,DisplayLatency,DisplayedTime,MsAnimationError,AnimationTime,MsClickToPhotonLatency,MsAllInputToPhotonLatency,InstrumentedLatency,MsBetweenPresents,MsInPresentAPI,MsBetweenDisplayChange,MsUntilDisplayed,MsRenderPresentLatency,MsBetweenSimulationStart,MsPCLatency,MsBetweenAppStart";
		var sb = new StringBuilder(header + "\n");
		for (int i = 0; i < 5000; i++)
		{
			sb.AppendLine("RainbowSix.exe,4321,0x00000123,DXGI,0,0,1,Hardware: Independent Flip," + (i * 0.008).ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)
				+ ",5.1,2.9,1.0,6.2,6.0,2.0,12.3,8.0,NA,NA,NA,NA,NA,8.0000,0.10,8.0,9.5,10.2,NA,NA,NA");
		}
		FrameCapture c = Parse(sb.ToString());
		Assert.Equal("PresentMon 2", c.Format);
		Assert.Equal(5000, c.Stats.Frames);
		Assert.Equal(125.0, c.Stats.AverageFps, 3);
		Assert.Equal(0, c.SkippedRows);
	}

	[Fact]
	public void Esito_in_breve()
	{
		Assert.Equal(ComparisonOutcome.Better, CaptureComparison.Compare(Cap(10.0, 6000), Cap(9.0, 6600)).Outcome);
		Assert.Equal(ComparisonOutcome.Worse, CaptureComparison.Compare(Cap(10.0, 6000), Cap(12.0, 5000)).Outcome);
		Assert.Equal(ComparisonOutcome.Same, CaptureComparison.Compare(Cap(10.0, 6000), Cap(10.1, 5940)).Outcome);
		// FPS medi su (frame normali più veloci) ma 1% low giù (scatti più lunghi): risultato misto.
		CaptureComparison mixed = CaptureComparison.Compare(Cap(10.0, 6000, slow: 60, slowMs: 20), Cap(8.0, 7500, slow: 75, slowMs: 40));
		Assert.Equal(ComparisonOutcome.Mixed, mixed.Outcome);
		Assert.Equal("In parte meglio, in parte peggio", mixed.Headline);
		CaptureComparison blocked = CaptureComparison.Compare(Cap(10.0, 6000), Cap(9.0, 6600, Info(res: "1920x1080")));
		Assert.Equal(ComparisonOutcome.NotComparable, blocked.Outcome);
		Assert.StartsWith("Le due registrazioni non sono confrontabili", blocked.Headline);
	}

	[Theory]
	[InlineData("RainbowSix", "RainbowSix.exe")]
	[InlineData("RainbowSix.exe", "RainbowSix.exe")]
	[InlineData("\"C:\\Giochi\\R6\\RainbowSix.EXE\"", "RainbowSix.EXE")]
	[InlineData("", "NomeGioco.exe")]
	[InlineData("  ", "NomeGioco.exe")]
	public void Nome_del_gioco_per_PresentMon(string input, string expected)
	{
		Assert.Equal(expected, PresentMonCommand.GameExe(input));
	}

	[Fact]
	public void Comando_PresentMon_pronto_da_incollare()
	{
		Assert.Equal(".\\" + PresentMonCommand.Exe + " --process_name RainbowSix.exe --output_file prima.csv --delay 10 --timed 60 --terminate_after_timed", PresentMonCommand.Build("RainbowSix", "prima.csv"));
		Assert.Contains("--process_name \"My Game.exe\"", PresentMonCommand.Build("My Game", "dopo.csv"));
		Assert.Contains("--timed 90", PresentMonCommand.Build("x", "a.csv", 90));
		// Il nome cambia con la versione: si usa il file trovato, con il percorso intero (funziona da qualsiasi cartella).
		Assert.StartsWith("& \"C:\\Users\\Nome\\Documents\\test\\PresentMon-2.6.1-x64.exe\" --process_name cod.exe", PresentMonCommand.Build("cod", "prima.csv", 60, @"C:\Users\Nome\Documents\test\PresentMon-2.6.1-x64.exe"));
		Assert.StartsWith(".\\PresentMon-2.6.1-x64.exe --process_name", PresentMonCommand.Build("cod", "prima.csv", 60, "PresentMon-2.6.1-x64.exe"));
	}
}
