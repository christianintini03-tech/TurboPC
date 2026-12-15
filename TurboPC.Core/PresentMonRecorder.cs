using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TurboPC.Core;

/// <summary>Avvia un programma e ne aspetta la fine. Nei test si sostituisce con un finto, così non parte niente di vero.</summary>
public interface IProcessRunner
{
	/// <summary>Restituisce il codice di uscita e l'ultima riga scritta dal programma. Se <paramref name="ct"/> viene annullato, chiude il programma avviato e lancia OperationCanceledException.</summary>
	Task<ProcessOutcome> RunAsync(string exe, string arguments, string workingDirectory, CancellationToken ct);
}

/// <summary>Come è finito un programma: codice di uscita e ultima riga non vuota che ha scritto (spesso il messaggio d'errore).</summary>
public sealed record ProcessOutcome(int ExitCode, string LastLine);

/// <summary>Avvio vero, con la finestra nascosta. Chiude solo il processo che ha avviato lui.</summary>
public sealed class ProcessRunner : IProcessRunner
{
	public async Task<ProcessOutcome> RunAsync(string exe, string arguments, string workingDirectory, CancellationToken ct)
	{
		var psi = new ProcessStartInfo(exe, arguments)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			WorkingDirectory = workingDirectory,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		string last = "";
		object gate = new object();
		void Keep(object _, DataReceivedEventArgs e)
		{
			// Tiene solo l'ultima riga: niente accumulo di testo in memoria.
			if (!string.IsNullOrWhiteSpace(e.Data))
			{
				lock (gate)
				{
					last = e.Data.Trim();
				}
			}
		}
		using Process p = new Process { StartInfo = psi };
		p.OutputDataReceived += Keep;
		p.ErrorDataReceived += Keep;
		if (!p.Start())
		{
			throw new InvalidOperationException("il programma non è partito");
		}
		p.BeginOutputReadLine();
		p.BeginErrorReadLine();
		try
		{
			await p.WaitForExitAsync(ct);
			lock (gate)
			{
				return new ProcessOutcome(p.ExitCode, last.Length > 300 ? last.Substring(0, 300) : last);
			}
		}
		catch (OperationCanceledException)
		{
			try
			{
				if (!p.HasExited)
				{
					p.Kill(entireProcessTree: true);
				}
			}
			catch
			{
			}
			throw;
		}
	}
}

/// <summary>Esito di una registrazione: la cattura letta, oppure il motivo per cui non c'è.</summary>
public sealed record RecordResult(FrameCapture? Capture, string File, string Error)
{
	public bool Ok => Capture != null;
}

/// <summary>Il PresentMon trovato: percorso e firma digitale, per mostrarla prima di avviarlo.</summary>
public sealed record PresentMonExe(string Path, bool Signed, string Signer, string Detail)
{
	/// <summary>TurboPC avvia solo un PresentMon con una firma digitale valida.</summary>
	public bool Usable => Signed;
}

/// <summary>
/// Registra i fotogrammi di un gioco con PresentMon, scaricato dall'utente (TurboPC non lo scarica).
/// Parte solo quando l'utente preme «Registra»; il file CSV finisce nella cartella dei dati di TurboPC.
/// </summary>
public sealed class PresentMonRecorder
{
	/// <summary>Registrazioni tenute nella cartella: le più vecchie vengono cancellate.</summary>
	public const int KeepFiles = 10;

	private readonly IProcessRunner _runner;

	private readonly string _folder;

	public PresentMonRecorder(IProcessRunner runner, string? folder = null)
	{
		_runner = runner;
		_folder = folder ?? Path.Combine(History.DataDir, "fps");
	}

	public string Folder => _folder;

	// ---------- Dove trovare PresentMon ----------

	/// <summary>Le cartelle dove di solito finisce un file scaricato.</summary>
	public static List<string> UsualFolders()
	{
		string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		return new List<string>
		{
			Path.Combine(home, "Downloads"),
			Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
			Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
		};
	}

	/// <summary>
	/// Il PresentMon più recente («PresentMon*.exe») nelle cartelle indicate e nelle loro sottocartelle «PresentMon*».
	/// Guarda solo i nomi dei file: niente ricerche nel disco intero.
	/// </summary>
	public static string? Find(IEnumerable<string> folders)
	{
		var found = new List<FileInfo>();
		foreach (string folder in folders.Where((string f) => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			try
			{
				var dir = new DirectoryInfo(folder);
				if (!dir.Exists)
				{
					continue;
				}
				found.AddRange(dir.EnumerateFiles("PresentMon*.exe"));
				// Anche nelle sottocartelle dirette (per esempio Documenti\test): solo un livello, niente ricerche nel disco intero.
				foreach (DirectoryInfo sub in dir.EnumerateDirectories())
				{
					try
					{
						found.AddRange(sub.EnumerateFiles("PresentMon*.exe"));
					}
					catch
					{
						// Cartella protetta o collegamento (per esempio «Musica» dentro Documenti): si salta.
					}
				}
			}
			catch
			{
			}
		}
		return found.OrderByDescending((FileInfo f) => f.LastWriteTimeUtc).Select((FileInfo f) => f.FullName).FirstOrDefault();
	}

	/// <summary>Legge la firma del file (la verifica di Windows, senza pretendere un editore preciso).</summary>
	public static PresentMonExe Describe(string path, Func<string, (bool Valid, string Signer, string Detail)>? inspect = null)
	{
		(bool valid, string signer, string detail) = (inspect ?? AuthenticodeVerifier.Inspect)(path);
		return new PresentMonExe(path, valid, signer, detail);
	}

	// ---------- Registrazione ----------

	/// <summary>Il gioco è aperto? «RainbowSix», «RainbowSix.exe» o un percorso vanno bene.</summary>
	public static bool IsRunning(string game)
	{
		string name = Path.GetFileNameWithoutExtension(PresentMonCommand.GameExe(game));
		Process[] list = Process.GetProcessesByName(name);
		foreach (Process p in list)
		{
			p.Dispose();
		}
		return list.Length > 0;
	}

	/// <summary>
	/// Avvia PresentMon, aspetta che finisca (al massimo il tempo previsto più 30 secondi) e legge il file.
	/// «label» è «prima» o «dopo» e finisce nel nome del file. Usa una sessione di nome «TurboPC»:
	/// se una registrazione viene interrotta, la sessione rimasta aperta viene chiusa subito (e comunque alla registrazione dopo).
	/// </summary>
	public async Task<RecordResult> RecordAsync(string presentMon, string game, string label, int seconds, CancellationToken ct, DateTime? now = null)
	{
		Directory.CreateDirectory(_folder);
		string file = Path.Combine(_folder, label + "-" + (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss") + ".csv");
		string args = PresentMonCommand.AutomaticArguments(game, file, seconds);
		string workDir = Path.GetDirectoryName(presentMon) ?? _folder;
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(PresentMonCommand.DelaySeconds + seconds + 30));
		using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
		ProcessOutcome outcome;
		try
		{
			outcome = await _runner.RunAsync(presentMon, args, workDir, linked.Token);
		}
		catch (OperationCanceledException)
		{
			await StopSession(presentMon, workDir);
			TryDelete(file);
			return new RecordResult(null, file, ct.IsCancellationRequested ? "Registrazione annullata." : "PresentMon non ha finito in tempo ed è stato fermato.");
		}
		catch (Exception ex)
		{
			return new RecordResult(null, file, "PresentMon non è partito: " + ex.Message);
		}
		if (!File.Exists(file) || new FileInfo(file).Length == 0)
		{
			string said = outcome.LastLine.Length > 0 ? " PresentMon dice: «" + outcome.LastLine + "»." : "";
			return new RecordResult(null, file, outcome.ExitCode != 0
				? "PresentMon si è chiuso con un errore (codice " + outcome.ExitCode + ") senza salvare niente." + said
				: "PresentMon non ha salvato fotogrammi di " + PresentMonCommand.GameExe(game) + ": il gioco era aperto?" + said);
		}
		try
		{
			FrameCapture capture = FrameCaptureReader.Load(file);
			Cleanup();
			return new RecordResult(capture, file, "");
		}
		catch (Exception ex)
		{
			return new RecordResult(null, file, "Il file registrato non si può usare: " + ex.Message);
		}
	}

	/// <summary>Chiude la sessione «TurboPC» rimasta aperta dopo un'interruzione (al massimo 10 secondi, errori ignorati).</summary>
	private async Task StopSession(string presentMon, string workDir)
	{
		try
		{
			using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			await _runner.RunAsync(presentMon, PresentMonCommand.StopSessionArguments, workDir, limit.Token);
		}
		catch
		{
		}
	}

	/// <summary>Tiene solo le ultime KeepFiles registrazioni fatte da TurboPC.</summary>
	public void Cleanup()
	{
		try
		{
			foreach (FileInfo f in new DirectoryInfo(_folder).EnumerateFiles("*.csv")
				.Where((FileInfo f) => f.Name.StartsWith("prima-", StringComparison.OrdinalIgnoreCase) || f.Name.StartsWith("dopo-", StringComparison.OrdinalIgnoreCase))
				.OrderByDescending((FileInfo f) => f.LastWriteTimeUtc).Skip(KeepFiles))
			{
				f.Delete();
			}
		}
		catch
		{
		}
	}

	private static void TryDelete(string file)
	{
		try
		{
			File.Delete(file);
		}
		catch
		{
		}
	}
}
