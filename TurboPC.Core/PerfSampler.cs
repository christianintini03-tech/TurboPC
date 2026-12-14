using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TurboPC.Core;

/// <summary>Un processo in un istante. Cpu e Io sono null se Windows non permette di leggerli.</summary>
public sealed record ProcSnapshot(int Pid, string Name, string? Path, DateTime? StartTime, TimeSpan? Cpu, ulong? IoBytes);

/// <summary>Fotografia del sistema in un istante: tempi della CPU di tutto il PC e di ogni processo.</summary>
public sealed record SystemSnapshot(DateTime At, TimeSpan? SystemBusy, TimeSpan? SystemTotal, IReadOnlyList<ProcSnapshot> Processes);

/// <summary>Dati del disco su tutto l'intervallo (dai contatori di Windows), se disponibili.</summary>
public sealed record DiskActivity(double BusyPercent, double BytesPerSecond);

/// <summary>Un programma configurato per partire con Windows.</summary>
public sealed record StartupEntry(string Name, string? ExeName, bool Enabled);

/// <summary>Consumo di un programma (tutti i suoi processi) durante la misura.</summary>
public sealed record AppUsage(string Name, string? Path, int Processes, double CpuPercent, double IoBytesPerSecond, bool IsStartup);

/// <summary>Stato di un programma di avvio rispetto alla misura.</summary>
public sealed record StartupUsage(string Name, string? ExeName, bool Enabled, bool Measured, double? CpuPercent, double? IoBytesPerSecond);

/// <summary>Risultato di una misura: cosa è stato misurato, cosa no, e una conclusione prudente.</summary>
public sealed class PerfReport
{
	public DateTime Start { get; init; }

	public TimeSpan Duration { get; init; }

	public int LogicalCpus { get; init; }

	/// <summary>CPU usata da tutto il PC (percentuale della capacità totale), null se non leggibile.</summary>
	public double? TotalCpuPercent { get; init; }

	/// <summary>Somma della CPU dei processi misurati.</summary>
	public double MeasuredCpuPercent { get; init; }

	/// <summary>CPU che non si può attribuire a processi leggibili (processi protetti, chiusi durante la misura, sistema).</summary>
	public double? UnattributedCpuPercent { get; init; }

	public DiskActivity? Disk { get; init; }

	public List<AppUsage> Apps { get; init; } = new List<AppUsage>();

	public List<StartupUsage> Startup { get; init; } = new List<StartupUsage>();

	/// <summary>Processi aperti ma non leggibili (servono permessi che TurboPC non ha).</summary>
	public int Unreadable { get; init; }

	/// <summary>Processi chiusi durante la misura: il loro consumo non è contato.</summary>
	public int EndedDuring { get; init; }

	public List<string> Notes { get; init; } = new List<string>();

	/// <summary>La conclusione in parole semplici. Non attribuisce mai il rallentamento a un'app se i dati non bastano.</summary>
	public string Verdict { get; init; } = "";

	/// <summary>Vero se i dati bastano per indicare l'app che ha consumato di più.</summary>
	public bool CanAttribute { get; init; }
}

/// <summary>
/// Diagnosi in sola lettura di cosa consuma CPU e disco: due fotografie a distanza di qualche secondo e la differenza.
/// Non cambia niente sul PC. Le regole della conclusione sono in <see cref="Analyze"/>, senza effetti esterni (provate nei test).
/// </summary>
public static class PerfSampler
{
	public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(10.0);

	/// <summary>Ultima misura fatta in questa sessione (solo in memoria), usata anche dai consigli dei profili per gioco.</summary>
	public static PerfReport? Last { get; set; }

	/// <summary>Sotto questo carico il PC è considerato «poco carico» durante la misura.</summary>
	public const double LowCpuPercent = 20.0;

	public const double LowIoBytesPerSecond = 5.0 * 1024 * 1024;

	/// <summary>Se la CPU non attribuibile supera questa quota, non si indica nessuna app come principale.</summary>
	public const double MaxUnattributedPercent = 10.0;

	// ---------- Analisi (pura) ----------

	public static PerfReport Analyze(SystemSnapshot a, SystemSnapshot b, int logicalCpus, IEnumerable<StartupEntry> startup, DiskActivity? disk = null)
	{
		TimeSpan duration = b.At - a.At;
		double wallMs = Math.Max(1.0, duration.TotalMilliseconds);
		double capacityMs = wallMs * Math.Max(1, logicalCpus);
		var notes = new List<string>();

		var before = a.Processes.GroupBy((ProcSnapshot p) => p.Pid).ToDictionary((IGrouping<int, ProcSnapshot> g) => g.Key, (IGrouping<int, ProcSnapshot> g) => g.First());
		var afterPids = new HashSet<int>(b.Processes.Select((ProcSnapshot p) => p.Pid));
		int unreadable = 0;
		var perApp = new Dictionary<string, (string? Path, HashSet<int> Pids, double CpuMs, double IoBytes)>(StringComparer.OrdinalIgnoreCase);

		foreach (ProcSnapshot now in b.Processes)
		{
			if (now.Pid == 0)
			{
				continue; // «Processo inattivo del sistema»: è la CPU libera
			}
			before.TryGetValue(now.Pid, out ProcSnapshot? then);
			// Stesso numero ma programma diverso (numero riusato): si tratta come processo nuovo.
			if (then != null && (!then.Name.Equals(now.Name, StringComparison.OrdinalIgnoreCase) || (then.StartTime.HasValue && now.StartTime.HasValue && then.StartTime != now.StartTime)))
			{
				then = null;
			}
			if (now.Cpu == null || (then != null && then.Cpu == null))
			{
				unreadable++;
				continue;
			}
			// Processo partito durante la misura: tutto il suo consumo è avvenuto nell'intervallo.
			bool startedDuring = then == null;
			if (startedDuring && now.StartTime.HasValue && now.StartTime.Value < a.At)
			{
				unreadable++; // c'era già ma all'inizio non si leggeva
				continue;
			}
			double cpuMs = Math.Max(0.0, (now.Cpu.Value - (then?.Cpu ?? TimeSpan.Zero)).TotalMilliseconds);
			double io = now.IoBytes.HasValue && (then == null || then.IoBytes.HasValue) ? Math.Max(0.0, (double)now.IoBytes.Value - (then?.IoBytes ?? 0UL)) : 0.0;
			string key = now.Name;
			var g = perApp.TryGetValue(key, out var v) ? v : (now.Path, new HashSet<int>(), 0.0, 0.0);
			g.Item2.Add(now.Pid);
			g.Item3 += cpuMs;
			g.Item4 += io;
			g.Item1 ??= now.Path;
			perApp[key] = g;
		}
		int ended = a.Processes.Count((ProcSnapshot p) => p.Pid != 0 && !afterPids.Contains(p.Pid));

		var startupList = startup.ToList();
		var startupExes = new HashSet<string>(startupList.Where((StartupEntry s) => s.ExeName != null).Select((StartupEntry s) => s.ExeName!), StringComparer.OrdinalIgnoreCase);
		var startupNames = new HashSet<string>(startupList.Select((StartupEntry s) => s.Name), StringComparer.OrdinalIgnoreCase);

		List<AppUsage> apps = perApp.Select((KeyValuePair<string, (string? Path, HashSet<int> Pids, double CpuMs, double IoBytes)> kv) => new AppUsage(
			kv.Key,
			kv.Value.Path,
			kv.Value.Pids.Count,
			kv.Value.CpuMs / capacityMs * 100.0,
			kv.Value.IoBytes / (wallMs / 1000.0),
			startupExes.Contains(kv.Key) || startupNames.Contains(kv.Key))).OrderByDescending((AppUsage x) => x.CpuPercent).ToList();

		double measured = apps.Sum((AppUsage x) => x.CpuPercent);
		double? total = null;
		if (a.SystemBusy.HasValue && b.SystemBusy.HasValue && a.SystemTotal.HasValue && b.SystemTotal.HasValue)
		{
			double busy = (b.SystemBusy.Value - a.SystemBusy.Value).TotalMilliseconds;
			double all = (b.SystemTotal.Value - a.SystemTotal.Value).TotalMilliseconds;
			if (all > 0)
			{
				total = Math.Clamp(busy / all * 100.0, 0.0, 100.0);
			}
		}
		double? unattributed = total.HasValue ? Math.Max(0.0, total.Value - measured) : null;

		List<StartupUsage> startupUsage = startupList.Select((StartupEntry s) =>
		{
			AppUsage? m = apps.FirstOrDefault((AppUsage x) => (s.ExeName != null && x.Name.Equals(s.ExeName, StringComparison.OrdinalIgnoreCase)) || x.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase));
			return new StartupUsage(s.Name, s.ExeName, s.Enabled, m != null, m?.CpuPercent, m?.IoBytesPerSecond);
		}).OrderByDescending((StartupUsage s) => s.CpuPercent ?? -1).ToList();

		// ---------- Conclusione prudente ----------
		bool canAttribute = false;
		string verdict;
		double ioTotal = apps.Sum((AppUsage x) => x.IoBytesPerSecond);
		if (duration < MinDuration)
		{
			verdict = "Misura troppo breve (" + Fmt1(duration.TotalSeconds) + " s): servono almeno " + MinDuration.TotalSeconds + " secondi per dire qualcosa.";
		}
		else if (total == null)
		{
			verdict = "Non è stato possibile leggere il consumo totale della CPU: TurboPC mostra i dati dei singoli programmi ma non indica una causa.";
		}
		else if (total < LowCpuPercent && ioTotal < LowIoBytesPerSecond && (disk == null || disk.BusyPercent < 50.0))
		{
			verdict = "Durante la misura il PC era poco carico (CPU " + Fmt1(total.Value) + "%): non c'è un consumo da attribuire. Ripeti la misura mentre il PC è lento.";
		}
		else if (unattributed > MaxUnattributedPercent)
		{
			verdict = "Il " + Fmt1(unattributed.Value) + "% della CPU viene da processi che TurboPC non può leggere"
				+ (unreadable > 0 ? " (" + unreadable + " processi protetti o senza permessi)" : "")
				+ " o dal sistema: i dati non bastano per attribuire il rallentamento a un'app.";
		}
		else if (apps.Count == 0)
		{
			verdict = "Nessun programma leggibile durante la misura.";
		}
		else
		{
			AppUsage top = apps[0];
			AppUsage topIo = apps.OrderByDescending((AppUsage x) => x.IoBytesPerSecond).First();
			canAttribute = true;
			verdict = "Durante la misura ha consumato più CPU «" + top.Name + "» (" + Fmt1(top.CpuPercent) + "% della capacità totale)";
			if (topIo.IoBytesPerSecond >= LowIoBytesPerSecond)
			{
				verdict += "; più letture e scritture «" + topIo.Name + "» (" + Fmt.Bytes((long)topIo.IoBytesPerSecond) + "/s)";
			}
			verdict += ". È il consumo misurato in questo intervallo, non una prova che sia la causa del rallentamento.";
		}

		if (unreadable > 0)
		{
			notes.Add(unreadable + " processi non leggibili (protetti o senza permessi): il loro consumo non è attribuito.");
		}
		if (ended > 0)
		{
			notes.Add(ended + " processi si sono chiusi durante la misura: il loro consumo non è contato.");
		}
		if (disk == null)
		{
			notes.Add("Attività del disco non disponibile (contatori di Windows non leggibili): sono mostrate solo le letture e scritture dei programmi.");
		}
		notes.Add("Letture e scritture comprendono disco, file e rete: non sono solo accessi al disco.");

		return new PerfReport
		{
			Start = a.At,
			Duration = duration,
			LogicalCpus = logicalCpus,
			TotalCpuPercent = total,
			MeasuredCpuPercent = measured,
			UnattributedCpuPercent = unattributed,
			Disk = disk,
			Apps = apps,
			Startup = startupUsage,
			Unreadable = unreadable,
			EndedDuring = ended,
			Notes = notes,
			Verdict = verdict,
			CanAttribute = canAttribute
		};
	}

	private static string Fmt1(double v) => v.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("it-IT"));

	/// <summary>Nome dell'exe da un comando di avvio («"C:\...\app.exe" --min» → «app»); null se non è un exe.</summary>
	public static string? ExeNameFromCommand(string command)
	{
		if (string.IsNullOrWhiteSpace(command))
		{
			return null;
		}
		string c = Environment.ExpandEnvironmentVariables(command.Trim());
		string path;
		if (c.StartsWith('"'))
		{
			int end = c.IndexOf('"', 1);
			path = end > 1 ? c.Substring(1, end - 1) : c.Trim('"');
		}
		else
		{
			int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
			path = exe > 0 ? c.Substring(0, exe + 4) : c.Split(' ')[0];
		}
		return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? System.IO.Path.GetFileNameWithoutExtension(path) : null;
	}

	// ---------- Lettura vera (sola lettura) ----------

	[StructLayout(LayoutKind.Sequential)]
	private struct IoCounters
	{
		public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(uint access, bool inherit, int pid);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint h);

	[DllImport("kernel32.dll")]
	private static extern bool GetProcessTimes(nint h, out long creation, out long exit, out long kernel, out long user);

	[DllImport("kernel32.dll")]
	private static extern bool GetProcessIoCounters(nint h, out IoCounters io);

	[DllImport("kernel32.dll")]
	private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern bool QueryFullProcessImageName(nint h, int flags, StringBuilder name, ref int size);

	/// <summary>Fotografia di tutti i processi (solo lettura).</summary>
	public static SystemSnapshot Snapshot()
	{
		DateTime at = DateTime.Now;
		TimeSpan? busy = null;
		TimeSpan? total = null;
		if (GetSystemTimes(out long idle, out long kernel, out long user))
		{
			total = TimeSpan.FromTicks(kernel + user); // il tempo «kernel» comprende quello inattivo
			busy = TimeSpan.FromTicks(kernel + user - idle);
		}
		var list = new List<ProcSnapshot>();
		foreach (Process p in Process.GetProcesses())
		{
			try
			{
				int pid = p.Id;
				string name = p.ProcessName;
				nint h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
				if (h == 0)
				{
					list.Add(new ProcSnapshot(pid, name, null, null, null, null));
					continue;
				}
				try
				{
					TimeSpan? cpu = null;
					DateTime? started = null;
					if (GetProcessTimes(h, out long created, out _, out long k, out long u))
					{
						cpu = TimeSpan.FromTicks(k + u);
						started = created > 0 ? DateTime.FromFileTime(created) : null;
					}
					ulong? io = GetProcessIoCounters(h, out IoCounters c) ? c.ReadTransferCount + c.WriteTransferCount + c.OtherTransferCount : null;
					var sb = new StringBuilder(1024);
					int size = sb.Capacity;
					string? path = QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
					list.Add(new ProcSnapshot(pid, name, path, started, cpu, io));
				}
				finally
				{
					CloseHandle(h);
				}
			}
			catch
			{
			}
			finally
			{
				p.Dispose();
			}
		}
		return new SystemSnapshot(at, busy, total, list);
	}

	/// <summary>Programmi configurati per l'avvio (sola lettura), con il nome dell'exe quando si ricava dal comando.</summary>
	public static List<StartupEntry> StartupEntries()
	{
		try
		{
			return StartupManager.Load().Select((StartupItem i) => new StartupEntry(i.Name, ExeNameFromCommand(i.Command), i.IsEnabled)).ToList();
		}
		catch
		{
			return new List<StartupEntry>();
		}
	}

	/// <summary>Misura per la durata indicata. Non cambia niente sul PC.</summary>
	public static async Task<PerfReport> MeasureAsync(TimeSpan duration, IProgress<double>? progress, CancellationToken ct)
	{
		using var disk = new DiskCounters();
		disk.Start();
		SystemSnapshot a = await Task.Run(Snapshot, ct).ConfigureAwait(false);
		DateTime until = DateTime.Now + duration;
		while (DateTime.Now < until)
		{
			ct.ThrowIfCancellationRequested();
			progress?.Report(1.0 - (until - DateTime.Now).TotalMilliseconds / duration.TotalMilliseconds);
			await Task.Delay(250, ct).ConfigureAwait(false);
		}
		SystemSnapshot b = await Task.Run(Snapshot, ct).ConfigureAwait(false);
		DiskActivity? d = disk.Stop();
		List<StartupEntry> startup = await Task.Run(StartupEntries, ct).ConfigureAwait(false);
		progress?.Report(1.0);
		return Analyze(a, b, Environment.ProcessorCount, startup, d);
	}

	/// <summary>Contatori di Windows del disco fisico (media su tutto l'intervallo).</summary>
	private sealed class DiskCounters : IDisposable
	{
		private nint _query;
		private nint _idle;
		private nint _bytes;
		private bool _ok;

		[StructLayout(LayoutKind.Explicit)]
		private struct PdhValue
		{
			[FieldOffset(0)] public uint CStatus;
			[FieldOffset(8)] public double DoubleValue;
		}

		[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
		private static extern uint PdhOpenQuery(string? source, nint user, out nint query);

		[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
		private static extern uint PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);

		[DllImport("pdh.dll")]
		private static extern uint PdhCollectQueryData(nint query);

		[DllImport("pdh.dll")]
		private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out PdhValue value);

		[DllImport("pdh.dll")]
		private static extern uint PdhCloseQuery(nint query);

		public void Start()
		{
			try
			{
				_ok = PdhOpenQuery(null, 0, out _query) == 0
					&& PdhAddEnglishCounter(_query, "\\PhysicalDisk(_Total)\\% Idle Time", 0, out _idle) == 0
					&& PdhAddEnglishCounter(_query, "\\PhysicalDisk(_Total)\\Disk Bytes/sec", 0, out _bytes) == 0
					&& PdhCollectQueryData(_query) == 0;
			}
			catch
			{
				_ok = false;
			}
		}

		public DiskActivity? Stop()
		{
			if (!_ok)
			{
				return null;
			}
			try
			{
				const uint PDH_FMT_DOUBLE = 0x200;
				const uint PDH_FMT_NOCAP100 = 0x8000;
				if (PdhCollectQueryData(_query) != 0
					|| PdhGetFormattedCounterValue(_idle, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, out _, out PdhValue idle) != 0
					|| PdhGetFormattedCounterValue(_bytes, PDH_FMT_DOUBLE, out _, out PdhValue bytes) != 0)
				{
					return null;
				}
				return new DiskActivity(Math.Clamp(100.0 - idle.DoubleValue, 0.0, 100.0), Math.Max(0.0, bytes.DoubleValue));
			}
			catch
			{
				return null;
			}
		}

		public void Dispose()
		{
			if (_query != 0)
			{
				PdhCloseQuery(_query);
				_query = 0;
			}
		}
	}
}
