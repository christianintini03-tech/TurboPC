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

/// <summary>
/// Registrazione con PresentMon da TurboPC, con un avvio finto: nessun programma vero parte durante i test.
/// Il finto legge «--output_file» dagli argomenti e scrive lì un CSV, come farebbe PresentMon.
/// </summary>
public class PresentMonRecorderTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "turbopc-test-pm-" + Guid.NewGuid().ToString("N"));

	public PresentMonRecorderTests()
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

	private sealed class FakeRunner : IProcessRunner
	{
		public string Exe = "";
		public string Args = "";
		public string WorkDir = "";
		public int Exit;
		public string LastLine = "";
		public List<string> Calls = new List<string>();
		public bool WriteCsv = true;
		public bool Hang;

		public async Task<ProcessOutcome> RunAsync(string exe, string arguments, string workingDirectory, CancellationToken ct)
		{
			Calls.Add(arguments);
			if (arguments.Contains("--terminate_existing_session"))
			{
				return new ProcessOutcome(0, "");
			}
			Exe = exe;
			Args = arguments;
			WorkDir = workingDirectory;
			if (Hang)
			{
				await Task.Delay(Timeout.Infinite, ct);
			}
			if (WriteCsv)
			{
				string file = OutputFile(arguments);
				var sb = new StringBuilder("Application,MsBetweenPresents\n");
				for (int i = 0; i < 6000; i++)
				{
					sb.AppendLine("RainbowSix.exe,10.0");
				}
				File.WriteAllText(file, sb.ToString());
			}
			return new ProcessOutcome(Exit, LastLine);
		}

		public static string OutputFile(string args)
		{
			string rest = args.Substring(args.IndexOf("--output_file ", StringComparison.Ordinal) + 14);
			return rest.StartsWith("\"") ? rest.Substring(1, rest.IndexOf('"', 1) - 1) : rest.Substring(0, rest.IndexOf(' '));
		}
	}

	[Fact]
	public async Task Registrazione_riuscita_legge_il_file()
	{
		var runner = new FakeRunner();
		var rec = new PresentMonRecorder(runner, Path.Combine(_dir, "fps cartella"));
		string pm = Path.Combine(_dir, "pm", "PresentMon-2.3.1-x64.exe");
		RecordResult r = await rec.RecordAsync(pm, "RainbowSix", "prima", 60, CancellationToken.None, new DateTime(2026, 12, 15, 21, 0, 0));
		Assert.True(r.Ok, r.Error);
		Assert.Equal(100.0, r.Capture!.Stats.AverageFps, 3);
		Assert.Equal("prima-20261215-210000.csv", Path.GetFileName(r.File));
		Assert.Equal(pm, runner.Exe);
		Assert.Equal(Path.GetDirectoryName(pm), runner.WorkDir);
		// Percorso con spazi tra virgolette; aspetta, registra e si chiude da solo.
		Assert.Contains("--output_file \"" + r.File + "\"", runner.Args);
		Assert.Contains("--process_name RainbowSix.exe", runner.Args);
		Assert.Contains("--delay " + PresentMonCommand.DelaySeconds + " --timed 60 --terminate_after_timed", runner.Args);
		// Sessione propria (chiusa se rimasta aperta), niente statistiche a schermo.
		Assert.Contains("--session_name TurboPC --stop_existing_session --no_console_stats", runner.Args);
		Assert.Single(runner.Calls);
	}

	[Fact]
	public async Task Errori_spiegati_senza_file()
	{
		var rec = new PresentMonRecorder(new FakeRunner { WriteCsv = false, Exit = 5, LastLine = "error: access denied" }, _dir);
		RecordResult r = await rec.RecordAsync("pm.exe", "RainbowSix", "prima", 60, CancellationToken.None);
		Assert.False(r.Ok);
		Assert.Contains("codice 5", r.Error);
		Assert.Contains("«error: access denied»", r.Error);

		rec = new PresentMonRecorder(new FakeRunner { WriteCsv = false }, _dir);
		r = await rec.RecordAsync("pm.exe", "RainbowSix", "dopo", 60, CancellationToken.None);
		Assert.Contains("non ha salvato fotogrammi di RainbowSix.exe", r.Error);
	}

	[Fact]
	public async Task Annullare_ferma_la_registrazione()
	{
		var runner = new FakeRunner { Hang = true };
		var rec = new PresentMonRecorder(runner, _dir);
		using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
		RecordResult r = await rec.RecordAsync("pm.exe", "RainbowSix", "prima", 60, cts.Token);
		Assert.False(r.Ok);
		Assert.Equal("Registrazione annullata.", r.Error);
		// Dopo l'interruzione chiude subito la sessione «TurboPC» rimasta aperta.
		Assert.Equal(2, runner.Calls.Count);
		Assert.Equal(PresentMonCommand.StopSessionArguments, runner.Calls[1]);
	}

	[Fact]
	public void Restano_solo_le_ultime_registrazioni()
	{
		var rec = new PresentMonRecorder(new FakeRunner(), _dir);
		for (int i = 0; i < 14; i++)
		{
			string f = Path.Combine(_dir, (i % 2 == 0 ? "prima-" : "dopo-") + i + ".csv");
			File.WriteAllText(f, "x");
			File.SetLastWriteTimeUtc(f, new DateTime(2026, 1, 1).AddMinutes(i));
		}
		File.WriteAllText(Path.Combine(_dir, "mio.csv"), "non è di TurboPC");
		rec.Cleanup();
		List<string> left = Directory.GetFiles(_dir).Select(Path.GetFileName).ToList()!;
		Assert.Equal(PresentMonRecorder.KeepFiles + 1, left.Count);
		Assert.Contains("mio.csv", left);
		Assert.Contains("dopo-13.csv", left);
		Assert.DoesNotContain("prima-0.csv", left);
	}

	[Fact]
	public void Trova_il_PresentMon_piu_recente()
	{
		string downloads = Path.Combine(_dir, "Download");
		string sub = Path.Combine(downloads, "PresentMon-2.3.1");
		Directory.CreateDirectory(sub);
		string old = Path.Combine(downloads, "PresentMon-2.2.0-x64.exe");
		string recent = Path.Combine(sub, "PresentMon-2.3.1-x64.exe");
		File.WriteAllText(old, "");
		File.WriteAllText(recent, "");
		File.WriteAllText(Path.Combine(downloads, "altro.exe"), "");
		File.SetLastWriteTimeUtc(old, new DateTime(2025, 1, 1));
		File.SetLastWriteTimeUtc(recent, new DateTime(2026, 6, 1));
		Assert.Equal(recent, PresentMonRecorder.Find(new[] { downloads, Path.Combine(_dir, "non esiste"), "" }));
		Assert.Null(PresentMonRecorder.Find(new[] { Path.Combine(_dir, "non esiste") }));
		// Anche in una sottocartella qualsiasi (per esempio Documenti\test), con un nome di versione diverso.
		string docs = Path.Combine(_dir, "Documenti");
		Directory.CreateDirectory(Path.Combine(docs, "test"));
		string v261 = Path.Combine(docs, "test", "PresentMon-2.6.1-x64.exe");
		File.WriteAllText(v261, "");
		Assert.Equal(v261, PresentMonRecorder.Find(new[] { docs }));
	}

	[Fact]
	public void Senza_firma_valida_non_si_avvia()
	{
		PresentMonExe bad = PresentMonRecorder.Describe("x.exe", (string _) => (false, "", "firma digitale assente o non valida"));
		Assert.False(bad.Usable);
		PresentMonExe good = PresentMonRecorder.Describe("x.exe", (string _) => (true, "Editore", "firmato da «Editore»"));
		Assert.True(good.Usable);
		Assert.Equal("Editore", good.Signer);
		// Un file senza firma vero (creato qui) non passa la verifica di Windows.
		string unsigned = Path.Combine(_dir, "PresentMon-finto.exe");
		File.WriteAllBytes(unsigned, new byte[] { 0x4D, 0x5A });
		Assert.False(PresentMonRecorder.Describe(unsigned).Usable);
	}
}
