using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TurboPC.Core;

/// <summary>Come è andata la chiusura di un programma.</summary>
public enum CloseResult
{
	/// <summary>Chiuso (tutti i suoi processi sono terminati).</summary>
	Closed,
	/// <summary>Già chiuso prima che TurboPC lo toccasse.</summary>
	AlreadyGone,
	/// <summary>Non chiuso: al controllo finale è risultato un programma protetto (o non leggibile).</summary>
	Protected,
	/// <summary>Lasciato aperto: mostra una richiesta (per esempio «Salvare le modifiche?»).</summary>
	AsksToSave,
	/// <summary>Lasciato aperto: è un'app con finestra e non si è chiusa da sola; TurboPC non la forza.</summary>
	DidNotClose
}

/// <summary>Le operazioni sui processi usate da <see cref="ProgramCloser"/>; nei test sono simulate.</summary>
public interface IProcessOps
{
	/// <summary>Dati del processo, o null se è già chiuso o non leggibile.</summary>
	ProcessFacts? Facts(int pid);

	bool IsRunning(int pid);

	/// <summary>Il processo ha almeno una finestra visibile.</summary>
	bool HasWindows(int pid);

	/// <summary>Chiede la chiusura normale (come la X della finestra).</summary>
	void RequestClose(int pid);

	/// <summary>Aspetta che tutti i processi indicati terminino; vero se sono terminati entro il tempo.</summary>
	bool WaitForExit(IReadOnlyCollection<int> pids, TimeSpan timeout);

	/// <summary>Il processo mostra una finestra di dialogo o ha la finestra principale bloccata da una richiesta.</summary>
	bool ShowsPrompt(int pid);

	void Kill(int pid);
}

/// <summary>
/// Chiude un programma scelto per la modalità gioco nel modo più prudente:
/// 1) un attimo prima ricontrolla ogni singolo processo (se uno è protetto o illeggibile non chiude niente);
/// 2) chiede la chiusura normale alle finestre e aspetta;
/// 3) se compare una richiesta di salvataggio lascia il programma aperto, senza mai forzarlo;
/// 4) forza la chiusura solo dei programmi in background «consigliati» o dei processi di supporto rimasti
///    dopo che le finestre dell'app si sono chiuse.
/// </summary>
public sealed class ProgramCloser
{
	private readonly IProcessOps _ops;

	public TimeSpan GraceTime { get; init; } = TimeSpan.FromSeconds(6.0);

	public TimeSpan HelperTime { get; init; } = TimeSpan.FromSeconds(2.0);

	public ProgramCloser(IProcessOps ops)
	{
		_ops = ops;
	}

	public CloseResult Close(GameCandidate program)
	{
		List<int> alive = program.Pids.Where(_ops.IsRunning).ToList();
		if (alive.Count == 0)
		{
			return CloseResult.AlreadyGone;
		}
		// Controllo finale, processo per processo: la situazione può essere cambiata da quando è stato fatto l'elenco.
		foreach (int pid in alive)
		{
			ProcessFacts? f = _ops.Facts(pid);
			if (f == null && !_ops.IsRunning(pid))
			{
				continue; // chiuso nel frattempo
			}
			if (GameCandidates.IsProtected(f) || !f!.Name.Equals(program.Name, StringComparison.OrdinalIgnoreCase))
			{
				return CloseResult.Protected; // illeggibile, protetto o il numero di processo ora appartiene a un altro programma
			}
		}
		alive = alive.Where(_ops.IsRunning).ToList();
		if (alive.Count == 0)
		{
			return CloseResult.AlreadyGone;
		}

		List<int> windowed = alive.Where(_ops.HasWindows).ToList();
		if (windowed.Count > 0)
		{
			// Se c'è già una richiesta aperta (per esempio un salvataggio in sospeso) non si tocca niente.
			if (windowed.Any(_ops.ShowsPrompt))
			{
				return CloseResult.AsksToSave;
			}
			foreach (int pid in windowed)
			{
				_ops.RequestClose(pid);
			}
			if (!_ops.WaitForExit(windowed, GraceTime))
			{
				List<int> still = windowed.Where(_ops.IsRunning).ToList();
				if (still.Any(_ops.ShowsPrompt))
				{
					return CloseResult.AsksToSave;
				}
				// Finestra ancora visibile: un'app non viene mai chiusa a forza. Se invece la finestra si è chiusa
				// ma il processo resta (app che va vicino all'orologio), lo si chiude come un processo di supporto.
				if (program.Kind != GameCloseKind.Suggested && still.Any(_ops.HasWindows))
				{
					return CloseResult.DidNotClose;
				}
				foreach (int pid in still)
				{
					SafeKill(pid);
				}
			}
		}

		// Processi senza finestra: programmi in background consigliati o processi di supporto dell'app appena chiusa.
		List<int> rest = alive.Except(windowed).Where(_ops.IsRunning).ToList();
		if (rest.Count > 0 && !_ops.WaitForExit(rest, windowed.Count > 0 ? HelperTime : TimeSpan.Zero))
		{
			foreach (int pid in rest.Where(_ops.IsRunning))
			{
				// Ultimo controllo prima di forzare: se nel frattempo è comparsa una finestra o una richiesta, si lascia stare.
				if (_ops.ShowsPrompt(pid))
				{
					return CloseResult.AsksToSave;
				}
				if (_ops.HasWindows(pid))
				{
					return CloseResult.DidNotClose;
				}
				SafeKill(pid);
			}
		}
		return alive.Any(_ops.IsRunning) ? CloseResult.DidNotClose : CloseResult.Closed;
	}

	private void SafeKill(int pid)
	{
		try
		{
			_ops.Kill(pid);
		}
		catch
		{
		}
	}
}

/// <summary>Le operazioni vere sui processi di Windows.</summary>
public sealed class WindowsProcessOps : IProcessOps
{
	private const int WM_CLOSE = 0x0010;

	private delegate bool EnumProc(nint hwnd, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumProc proc, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll")]
	private static extern bool IsWindowEnabled(nint hwnd);

	[DllImport("user32.dll")]
	private static extern nint GetWindow(nint hwnd, uint cmd);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint hwnd, StringBuilder name, int max);

	[DllImport("user32.dll")]
	private static extern bool PostMessage(nint hwnd, int msg, nint w, nint l);

	public ProcessFacts? Facts(int pid)
	{
		return GameCandidates.Facts(pid);
	}

	public bool IsRunning(int pid)
	{
		try
		{
			using Process p = Process.GetProcessById(pid);
			return !p.HasExited;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>Finestre principali visibili (non possedute da un'altra finestra) del processo.</summary>
	private static List<nint> TopWindows(int pid, bool ownedToo)
	{
		var list = new List<nint>();
		EnumWindows((nint h, nint _) =>
		{
			GetWindowThreadProcessId(h, out int p);
			if (p == pid && IsWindowVisible(h) && (ownedToo || GetWindow(h, 4) == 0))
			{
				list.Add(h);
			}
			return true;
		}, 0);
		return list;
	}

	public bool HasWindows(int pid)
	{
		return TopWindows(pid, ownedToo: false).Count > 0;
	}

	public void RequestClose(int pid)
	{
		foreach (nint h in TopWindows(pid, ownedToo: false))
		{
			PostMessage(h, WM_CLOSE, 0, 0);
		}
	}

	public bool WaitForExit(IReadOnlyCollection<int> pids, TimeSpan timeout)
	{
		DateTime until = DateTime.UtcNow + timeout;
		while (true)
		{
			if (!pids.Any(IsRunning))
			{
				return true;
			}
			if (DateTime.UtcNow >= until)
			{
				return false;
			}
			System.Threading.Thread.Sleep(200);
		}
	}

	public bool ShowsPrompt(int pid)
	{
		foreach (nint h in TopWindows(pid, ownedToo: true))
		{
			var cls = new StringBuilder(64);
			GetClassName(h, cls, cls.Capacity);
			// Finestra di dialogo standard («Salvare le modifiche?») o finestra posseduta da un'altra (dialogo dell'app).
			if (cls.ToString() == "#32770" || GetWindow(h, 4) != 0)
			{
				return true;
			}
			// Finestra principale disabilitata: c'è una richiesta modale aperta.
			if (!IsWindowEnabled(h))
			{
				return true;
			}
		}
		return false;
	}

	public void Kill(int pid)
	{
		using Process p = Process.GetProcessById(pid);
		p.Kill();
	}
}
