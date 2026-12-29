using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using TurboPC.Core;

namespace TurboPC;

/// <summary>
/// Controlli in background mentre TurboPC è aperto o vicino all'orologio: Boost intelligente e avvisi.
/// Pensato per pesare il meno possibile: un solo timer al minuto con letture rapide
/// (memoria condivisa di Afterburner, controller dell'SSD, spazio su disco); i controlli costosi
/// (salute SSD, aggiornamenti) al massimo una volta al giorno e mai appena avviato.
/// </summary>
public sealed class BackgroundMonitor
{
	private const double CpuHot = 90.0;

	private const double GpuHot = 85.0;

	private const double SsdHot = DiskInfo.SsdHotC + 5;

	private const double DiskLowPercent = 10.0;

	private readonly TrayIcon _tray;

	private readonly Func<bool> _windowVisible;

	private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Background);

	/// <summary>Prova degli avvisi: con TURBOPC_ALERT_TEST=1 le soglie scendono a zero e il controllo è ogni 10 secondi.</summary>
	private readonly bool _test = Environment.GetEnvironmentVariable("TURBOPC_ALERT_TEST") == "1";

	private readonly DateTime _started = DateTime.Now;

	private readonly HashSet<string> _hot = new HashSet<string>();

	private readonly Dictionary<string, DateTime> _lastAlert = new Dictionary<string, DateTime>();

	private int _tick;

	private DateTime _lastSmartBoost = DateTime.MinValue;

	private DateTime _lastReleaseCheck = DateTime.MinValue;

	private bool _ssdBusy;

	private bool _updatesBusy;

	/// <summary>Dopo un controllo fallito (niente rete, Windows Update occupato) si riprova solo dopo un'ora, non a ogni giro.</summary>
	private DateTime _ssdRetryAfter = DateTime.MinValue;

	private DateTime _updatesRetryAfter = DateTime.MinValue;

	private int? _sysDisk;

	private bool _sysDiskKnown;

	/// <summary>Pagina da aprire se si clicca l'ultimo avviso (null = solo aprire TurboPC).</summary>
	public string? PendingPage { get; private set; }

	/// <summary>Versione nuova di TurboPC trovata su GitHub, se c'è.</summary>
	public ReleaseInfo? Release { get; private set; }

	public event Action? ReleaseChanged;

	public BackgroundMonitor(TrayIcon tray, Func<bool> windowVisible)
	{
		_tray = tray;
		_windowVisible = windowVisible;
		_timer.Interval = TimeSpan.FromSeconds(_test ? 10.0 : 60.0);
		_timer.Tick += (object? _, EventArgs _) => Tick();
	}

	public void Start()
	{
		_timer.Start();
		// Primo controllo della versione di TurboPC pochi secondi dopo l'avvio, per non rallentarlo.
		var first = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(8.0) };
		first.Tick += (object? _, EventArgs _) =>
		{
			first.Stop();
			SelfUpdate.CleanupOld();
			_ = CheckReleaseAsync();
		};
		first.Start();
	}

	public void Stop()
	{
		_timer.Stop();
	}

	private void Tick()
	{
		_tick++;
		AppSettings s = AppSettings.Current;
		try
		{
			_ = SmartBoostAsync(s);
			if (s.AlertTemperature)
			{
				CheckTemperatures();
			}
			if (s.AlertDiskSpace && (_test || _tick % 10 == 1))
			{
				CheckDiskSpace();
			}
			bool settled = _test || DateTime.Now - _started > TimeSpan.FromMinutes(15.0);
			if (s.AlertSsdHealth && settled && !_ssdBusy && DateTime.Now >= _ssdRetryAfter && (_test ? s.LastSsdCheck < _started : DateTime.Now - s.LastSsdCheck > TimeSpan.FromDays(1.0)))
			{
				_ = CheckSsdHealthAsync();
			}
			if (s.AlertUpdates && settled && !_updatesBusy && DateTime.Now >= _updatesRetryAfter && (_test ? s.LastUpdateCheck < _started : DateTime.Now - s.LastUpdateCheck > TimeSpan.FromDays(1.0)))
			{
				_ = CheckUpdatesAsync();
			}
			if (DateTime.Now - _lastReleaseCheck > TimeSpan.FromHours(6.0))
			{
				_ = CheckReleaseAsync();
			}
			// Con la finestra chiusa restituisce ogni tanto a Windows la memoria che non serve.
			if (!_windowVisible() && (_tick == 1 || _tick % 15 == 0))
			{
				TrimMemory();
			}
		}
		catch
		{
		}
	}

	private void Alert(string key, string title, string text, string? page, bool warning)
	{
		// Lo stesso avviso al massimo ogni 30 minuti, anche se la condizione va e viene.
		if (!_test && _lastAlert.TryGetValue(key, out DateTime last) && DateTime.Now - last < TimeSpan.FromMinutes(30.0))
		{
			return;
		}
		_lastAlert[key] = DateTime.Now;
		PendingPage = page;
		if (_test)
		{
			title = "Prova: " + title;
			try
			{
				File.AppendAllText(Path.Combine(Path.GetTempPath(), "TurboPC-avvisi-prova.log"), DateTime.Now.ToString("HH:mm:ss") + "  " + title + "  --  " + text + Environment.NewLine);
			}
			catch
			{
			}
		}
		bool shown = _tray.Notify(title, text, warning);
		if (_test)
		{
			try
			{
				File.AppendAllText(Path.Combine(Path.GetTempPath(), "TurboPC-avvisi-prova.log"), "   inviato a Windows: " + shown + Environment.NewLine);
			}
			catch
			{
			}
		}
	}

	[DllImport("psapi.dll")]
	private static extern bool EmptyWorkingSet(nint process);

	public static void TrimMemory()
	{
		try
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
			using var self = System.Diagnostics.Process.GetCurrentProcess();
			EmptyWorkingSet(self.Handle);
		}
		catch
		{
		}
	}

	// ---------- Boost intelligente ----------

	private async Task SmartBoostAsync(AppSettings s)
	{
		if (s.SmartBoost && DateTime.Now - _lastSmartBoost >= TimeSpan.FromMinutes(10.0) && SystemInfo.GetMemory().LoadPercent >= s.SmartBoostThreshold)
		{
			_lastSmartBoost = DateTime.Now;
			(long ram, long _) = await BoostService.RunAsync(cleanTemp: false);
			History.Add("Boost intelligente", $"Memoria sopra l'{s.SmartBoostThreshold}%: liberati {Fmt.Bytes(ram)} di RAM");
		}
	}

	// ---------- Temperature ----------

	private void CheckTemperatures()
	{
		double? cpu = CpuTemperature.Read();
		Hot("cpu", cpu, _test ? 0 : CpuHot, (double t) => ("Processore molto caldo: " + t.ToString("0") + " °C", "Sopra i " + CpuHot + " °C il processore rallenta per proteggersi. Controlla che le ventole girino e che non ci sia polvere."));

		// Scheda video ogni due giri (la lettura costa un po' di più): parte solo se la scheda è al lavoro, per non risvegliarla quando è a riposo.
		if (_tick % 2 == 0)
		{
			GpuMonitor.Sample();
		}
		int? gpu = GpuMonitor.RecentNvidiaTemp(TimeSpan.FromSeconds(_timer.Interval.TotalSeconds * 3.0 + 5.0));
		Hot("gpu", gpu, _test ? 0 : GpuHot, (double t) => ("Scheda video molto calda: " + t.ToString("0") + " °C", "Sopra gli " + GpuHot + " °C conviene controllare ventole, polvere e il passaggio d'aria nel case."));

		int? disk = SystemDisk();
		if (disk.HasValue)
		{
			int? ssd = DiskHealth.ReadNvmeTemp(disk.Value);
			Hot("ssd", ssd, _test ? 0 : SsdHot, (double t) => ("SSD di sistema molto caldo: " + t.ToString("0") + " °C", "Sopra i " + SsdHot + " °C l'SSD rallenta per proteggersi. Spesso aiuta un dissipatore o più aria nel case."));
		}
	}

	private void Hot(string key, double? value, double limit, Func<double, (string Title, string Text)> message)
	{
		if (!value.HasValue)
		{
			return;
		}
		if (value.Value >= limit)
		{
			// Avvisa una volta quando supera la soglia; si riarma solo quando torna 5 gradi sotto.
			if (_hot.Add(key))
			{
				var (title, text) = message(value.Value);
				Alert("hot-" + key, title, text, "home", warning: true);
			}
		}
		else if (value.Value < limit - 5.0)
		{
			_hot.Remove(key);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct StorageDeviceNumber
	{
		public int DeviceType;
		public int DeviceNumber;
		public int PartitionNumber;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool DeviceIoControl(SafeFileHandle device, uint code, nint inBuf, int inSize, out StorageDeviceNumber outBuf, int outSize, out int returned, nint overlapped);

	/// <summary>Numero del disco che contiene Windows (lettura diretta e immediata, senza PowerShell).</summary>
	private int? SystemDisk()
	{
		if (_sysDiskKnown)
		{
			return _sysDisk;
		}
		_sysDiskKnown = true;
		try
		{
			using SafeFileHandle h = CreateFile("\\\\.\\" + SystemInfo.SystemDrive, 0, 3, 0, 3, 0, 0);
			if (!h.IsInvalid && DeviceIoControl(h, 0x2D1080, 0, 0, out StorageDeviceNumber n, Marshal.SizeOf<StorageDeviceNumber>(), out _, 0))
			{
				_sysDisk = n.DeviceNumber;
			}
		}
		catch
		{
		}
		return _sysDisk;
	}

	// ---------- Spazio su disco ----------

	private void CheckDiskSpace()
	{
		var drive = new DriveInfo(SystemInfo.SystemDrive + Path.DirectorySeparatorChar);
		double pct = 100.0 * drive.AvailableFreeSpace / Math.Max(1L, drive.TotalSize);
		double limit = _test ? 101.0 : DiskLowPercent;
		if (pct < limit)
		{
			if (_hot.Add("disk"))
			{
				Alert("disk", "Disco " + SystemInfo.SystemDrive + " quasi pieno", "Restano " + Fmt.Bytes(drive.AvailableFreeSpace) + " liberi (" + pct.ToString("0") + "%). Con la Pulizia di TurboPC recuperi spazio subito: clicca qui.", "clean", warning: true);
			}
		}
		else if (pct > limit + 2.0)
		{
			_hot.Remove("disk");
		}
	}

	// ---------- Salute degli SSD (una volta al giorno) ----------

	private async Task CheckSsdHealthAsync()
	{
		_ssdBusy = true;
		_ssdRetryAfter = DateTime.Now.AddHours(1.0);
		AppSettings s = AppSettings.Current;
		try
		{
			List<DiskHealthReport> reports = await DiskHealth.CheckAsync();
			s.LastSsdCheck = DateTime.Now;
			List<DiskHealthReport> bad = reports.Where((DiskHealthReport r) => r.Level >= 2 || (r.LifeLeft.HasValue && r.LifeLeft <= 10)).ToList();
			string signature = string.Join("|", bad.Select((DiskHealthReport r) => r.Name + ":" + r.Level + ":" + (r.LifeLeft / 5)));
			if (_test && reports.Count > 0 && bad.Count == 0)
			{
				bad = reports.Take(1).ToList();
				signature = "test";
			}
			if (bad.Count > 0 && (signature != s.SsdAlerted || _test))
			{
				DiskHealthReport r = bad[0];
				string detail = r.Problems.FirstOrDefault() ?? (r.LifeLeft.HasValue ? "Vita residua stimata: " + r.LifeLeft + "%." : "Stato: " + r.Health + ".");
				Alert("ssd-health", "Attenzione alla salute di " + r.Name, detail + " Copia i dati importanti; i dettagli sono in Gestione PC, Salute dei dischi.", "disks", warning: true);
			}
			s.SsdAlerted = _test ? s.SsdAlerted : signature;
			s.Save();
		}
		catch
		{
		}
		finally
		{
			_ssdBusy = false;
		}
	}

	// ---------- Aggiornamenti di Windows e driver (una volta al giorno) ----------

	private async Task CheckUpdatesAsync()
	{
		_updatesBusy = true;
		_updatesRetryAfter = DateTime.Now.AddHours(1.0);
		AppSettings s = AppSettings.Current;
		try
		{
			WindowsSearch windows = await UpdateCenter.SearchWindowsAsync();
			if (windows.Error != null)
			{
				return; // niente rete o Windows Update occupato: riprova al prossimo giro
			}
			// Le definizioni dell'antivirus arrivano ogni giorno e Windows le installa da solo: non meritano un avviso.
			List<UpdateItem> found = windows.Items.Where((UpdateItem i) => i.IsSelected && !IsDefinitionUpdate(i.Title)).ToList();
			try
			{
				var (nvidia, _) = await UpdateCenter.SearchNvidiaAsync();
				if (nvidia != null)
				{
					found.Add(nvidia);
				}
			}
			catch
			{
			}
			s.LastUpdateCheck = DateTime.Now;
			string signature = string.Join("|", found.Select((UpdateItem i) => i.Id).OrderBy((string i) => i));
			if (found.Count > 0 && (signature != s.UpdatesAlerted || _test))
			{
				int drivers = found.Count((UpdateItem i) => i.Source == UpdateSource.Driver || i.Source == UpdateSource.Nvidia);
				string what = drivers == found.Count ? (drivers == 1 ? "un driver" : drivers + " driver") : (drivers > 0 ? "anche " + drivers + " driver" : "");
				string title = found.Count == 1 ? "C'è un aggiornamento disponibile" : "Ci sono " + found.Count + " aggiornamenti disponibili";
				string text = (found.Count == 1 ? found[0].Title : "Tra questi " + (what.Length > 0 ? what : "aggiornamenti di Windows") + ".") + " Clicca qui per installarli da Driver e aggiornamenti.";
				Alert("updates", title, text, "drivers", warning: false);
			}
			if (!_test)
			{
				s.UpdatesAlerted = signature;
			}
			s.Save();
		}
		catch
		{
		}
		finally
		{
			_updatesBusy = false;
		}
	}

	private static bool IsDefinitionUpdate(string title)
	{
		return title.Contains("2267602", StringComparison.Ordinal) || title.Contains("2461484", StringComparison.Ordinal) || title.Contains("intelligence", StringComparison.OrdinalIgnoreCase) || title.Contains("definizion", StringComparison.OrdinalIgnoreCase);
	}

	// ---------- Nuova versione di TurboPC ----------

	/// <summary>Esito dell'ultimo controllo (automatico o a mano), null se non è ancora stato fatto.</summary>
	public UpdateCheck? LastCheck { get; private set; }

	public async Task<ReleaseInfo?> CheckReleaseAsync()
	{
		return (await CheckReleaseDetailedAsync()).Release;
	}

	/// <summary>
	/// Controlla se c'è una versione nuova. Se il controllo non riesce (niente rete, GitHub non risponde)
	/// resta valida la versione trovata prima: il pulsante «Aggiorna» non sparisce per un problema di rete.
	/// </summary>
	public async Task<UpdateCheck> CheckReleaseDetailedAsync()
	{
		_lastReleaseCheck = DateTime.Now;
		UpdateCheck check = await SelfUpdate.CheckDetailedAsync();
		LastCheck = check;
		if (check.Status != UpdateStatus.Failed)
		{
			Release = check.Release;
		}
		ReleaseInfo? release = check.Status == UpdateStatus.Failed ? null : check.Release;
		ReleaseChanged?.Invoke();
		AppSettings s = AppSettings.Current;
		if (release != null && s.AlertUpdates && !_windowVisible())
		{
			string v = SelfUpdate.Display(release.Version);
			if (v != s.VersionAlerted || _test)
			{
				s.VersionAlerted = v;
				s.Save();
				Alert("version", "È disponibile TurboPC " + v, "Clicca qui per aprire TurboPC e aggiornarlo: ci vuole un minuto.", null, warning: false);
			}
		}
		return check;
	}
}
