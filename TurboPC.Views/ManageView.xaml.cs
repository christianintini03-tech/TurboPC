using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Un driver nell'elenco della pagina.</summary>
public sealed class DriverRow
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private readonly DriverGroup _g;

	private readonly DriverVerdict? _v;

	private readonly (string Name, string Url)? _site;

	public DriverRow(DriverGroup g, DriverVerdict? v, string pcManufacturer)
	{
		_g = g;
		_v = v;
		_site = g.Virtual ? null : DriverVerification.OfficialSite(g.Provider, pcManufacturer);
	}

	public string Name => _g.Name;

	public string Info => _g.ClassLabel + "  •  " + _g.Provider + (_g.Count > 1 ? "  •  " + _g.Count + " componenti" : "");

	public string Version => SnapshotReader.FriendlyVersion(_g);

	public string Date => _g.Date is DateTime d ? "del " + d.ToString("dd/MM/yyyy", It) : "";

	public string Status
	{
		get
		{
			string s = _g.Virtual ? "dispositivo virtuale" : PcReport.StatusText(_v);
			return char.ToUpper(s[0], It) + s.Substring(1);
		}
	}

	public string Source => _g.Virtual ? "Creato da un programma: si aggiorna con quello" : _v == null ? "Premi «Controlla le ultime versioni»" : PcReport.SourceText(_v) + (_v.LatestDate is DateTime d ? "; driver del " + d.ToString("dd/MM/yyyy", It) : "");

	public Brush StatusBrush => _v?.Status switch
	{
		DriverStatus.UpToDate => Palette.Ok,
		DriverStatus.UpdateAvailable => Palette.Warn,
		_ => Palette.Sub
	};

	public string SiteName => _site?.Name ?? "";

	public string SiteUrl => _site?.Url ?? "";

	public Visibility SiteVisibility => _site == null ? Visibility.Collapsed : Visibility.Visible;
}

public sealed record CountRow(string Label, string Value, Brush Brush);

public sealed record SensorRow(string Name, string Value, string Source);

/// <summary>Pagina «Gestione PC»: inventario, driver, stabilità, sensori e copie di sicurezza. In Windows non cambia niente.</summary>
public partial class ManageView : UserControl, IPage
{
	private const string PageTitle = "Gestione PC";

	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private sealed record Period(int Days)
	{
		public override string ToString() => "Ultimi " + Days + " giorni";
	}

	private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.0) };

	private readonly DriverVerdictStore _verdictStore = new DriverVerdictStore();

	private Dictionary<string, DriverVerdict> _verdicts = new Dictionary<string, DriverVerdict>();

	private List<DriverGroup>? _drivers;

	private List<EnvRow> _hardware = new List<EnvRow>();

	private StabilityReport? _stability;

	private List<SensorReading> _readings = new List<SensorReading>();

	private SensorHub? _hub;

	private int? _systemDisk;

	private bool _sensorBusy;

	private bool _checking;

	private string _manufacturer = "";

	private CancellationTokenSource? _stabilityCts;

	private static string AppVersion => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "";

	public ManageView()
	{
		InitializeComponent();
		PeriodPick.ItemsSource = new[] { new Period(7), new Period(30), new Period(90) };
		_timer.Tick += async (object? _, EventArgs _) => await ReadSensorsAsync();
		// I sensori si leggono solo con la pagina davanti: cambiando pagina o chiudendo la finestra si ferma tutto.
		IsVisibleChanged += (object _, DependencyPropertyChangedEventArgs _) =>
		{
			if (IsVisible)
			{
				_timer.Start();
			}
			else
			{
				StopSensors();
			}
		};
	}

	public async void OnShown()
	{
		try
		{
			await LoadInventoryAsync();
		}
		catch (Exception ex)
		{
			HardwareStatus.Text = "Lettura non riuscita: " + ex.Message;
			HardwareStatus.Visibility = Visibility.Visible;
		}
		if (PeriodPick.SelectedItem == null)
		{
			PeriodPick.SelectedIndex = 1; // fa partire la lettura
		}
		else
		{
			await LoadStabilityAsync();
		}
	}

	private void Go(string page) => (Window.GetWindow(this) as MainWindow)?.Navigate(page);

	private void Go_Click(object sender, RoutedEventArgs e) => Go((string)((Button)sender).Tag);

	private void Drivers_Click(object sender, RoutedEventArgs e) => Go("drivers");

	private void Diagnosis_Click(object sender, RoutedEventArgs e) => Go("diagnosis");

	// ---------- Hardware e driver ----------

	private async Task LoadInventoryAsync()
	{
		HardwareSpecs? hw = null;
		try
		{
			hw = await HardwareInfo.LoadAsync();
			DiskInfo? sys = hw.Disks.FirstOrDefault((DiskInfo d) => d.IsSystem);
			_systemDisk = sys != null && sys.Bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase) ? sys.Number : null;
		}
		catch
		{
		}
		(PcIdentity pc, List<DriverGroup>? drivers, Dictionary<string, DriverVerdict> verdicts, List<string> gpus) = await Task.Run(() =>
		{
			List<PnpDriver>? present = DeviceInventory.Present();
			List<string> cards;
			try
			{
				cards = GpuMonitor.Adapters.Select((GpuAdapter a) => a.Name).Distinct().ToList();
			}
			catch
			{
				cards = new List<string>();
			}
			return (DriverManager.Identity(), present == null ? null : DeviceInventory.Group(present), _verdictStore.Load(), cards);
		});
		_manufacturer = pc.Manufacturer;
		_drivers = drivers;
		_verdicts = verdicts;

		var rows = new List<EnvRow>();
		void Add(string label, string? value) => rows.Add(new EnvRow(label, string.IsNullOrWhiteSpace(value) ? "non letto" : value.Trim()));
		Add("Scheda madre o modello", (DriverManager.Brand(pc.Manufacturer) + " " + pc.Model).Trim());
		Add("BIOS installato", pc.Bios.Length == 0 ? null : pc.Bios + (pc.BiosDate is DateTime d ? " del " + d.ToString("dd/MM/yyyy", It) : "") + "  –  l'ultima versione si controlla solo sul sito del produttore");
		Add("Processore", hw == null ? null : hw.CpuShortName + (hw.Cores > 0 ? " (" + hw.Cores + " core, " + hw.Threads + " thread)" : ""));
		Add("Memoria RAM", hw?.RamSpec.Replace("\n", "  •  "));
		Add("Schede video", string.Join("  •  ", gpus));
		foreach (DiskInfo disk in hw?.Disks ?? new List<DiskInfo>())
		{
			Add(disk.IsSystem ? "Disco di Windows" : "Disco", disk.Name + "  –  " + disk.Kind + ", " + Fmt.Bytes(disk.Size));
		}
		Add("Windows", SystemInfo.OsName + " (build " + Environment.OSVersion.Version.Build + ")");
		_hardware = rows;
		HardwareList.ItemsSource = rows;
		HardwareStatus.Visibility = Visibility.Collapsed;
		ReportBtn.IsEnabled = true;
		CheckBtn.IsEnabled = _drivers != null && !_checking;
		ShowDrivers();
	}

	private void ShowDrivers()
	{
		if (_drivers == null)
		{
			CheckStatus.Text = "L'elenco dei driver non si può leggere.";
			return;
		}
		DriverList.ItemsSource = _drivers.OrderBy((DriverGroup g) => g.Virtual).ThenBy((DriverGroup g) => g.Class == "DISPLAY" ? 0 : 1).ThenBy((DriverGroup g) => g.ClassLabel, StringComparer.CurrentCultureIgnoreCase).ThenBy((DriverGroup g) => g.Name, StringComparer.CurrentCultureIgnoreCase)
			.Select((DriverGroup g) => new DriverRow(g, DriverVerdictStore.For(g, _verdicts), _manufacturer)).ToList();
	}

	private async void Check_Click(object sender, RoutedEventArgs e)
	{
		if (_checking || _drivers == null)
		{
			return;
		}
		_checking = true;
		CheckBtn.IsEnabled = false;
		CheckBusy.Visibility = Visibility.Visible;
		CheckStatus.Text = "Chiedo al sito NVIDIA e a Windows Update: può volerci qualche minuto…";
		try
		{
			Task<UpdateCenter.NvidiaCheck?> nv = UpdateCenter.CheckNvidiaAsync();
			Task<(List<DriverUpdate> Updates, string? Error)> wu = DriverManager.SearchUpdatesAsync();
			UpdateCenter.NvidiaCheck? nvidia = await nv;
			(List<DriverUpdate> updates, string? wuError) = await wu;
			List<DriverGroup> drivers = _drivers;
			_verdicts = await Task.Run(() => _verdictStore.Merge(DriverVerification.Evaluate(drivers, wuError == null ? updates : null, nvidia, DateTime.Now)));
			ShowDrivers();
			int news = drivers.Count((DriverGroup g) => DriverVerdictStore.For(g, _verdicts)?.Status == DriverStatus.UpdateAvailable);
			var problems = new List<string>();
			if (nvidia?.Error != null)
			{
				problems.Add("Sito NVIDIA: " + nvidia.Error);
			}
			if (wuError != null)
			{
				problems.Add("Windows Update: " + wuError);
			}
			CheckStatus.Text = "Controllo finito: " + (news == 0 ? "nessuna versione più nuova trovata" : news == 1 ? "1 driver ha una versione più nuova" : news + " driver hanno una versione più nuova")
				+ (problems.Count > 0 ? ", ma una fonte non ha risposto. " + string.Join(" ", problems) : ". Per installare usa «Driver e aggiornamenti».");
			History.Add(PageTitle, "Controllate le versioni dei driver: " + (problems.Count > 0 ? "una fonte non ha risposto" : news + " con una versione più nuova"));
		}
		catch (Exception ex)
		{
			CheckStatus.Text = "Controllo non riuscito: " + ex.Message;
		}
		_checking = false;
		CheckBusy.Visibility = Visibility.Collapsed;
		CheckBtn.IsEnabled = true;
	}

	private void Site_Click(object sender, RoutedEventArgs e)
	{
		if (sender is Button { DataContext: DriverRow { SiteUrl.Length: > 0 } row })
		{
			try
			{
				Process.Start(new ProcessStartInfo(row.SiteUrl) { UseShellExecute = true });
			}
			catch (Exception ex)
			{
				CheckStatus.Text = "Non riesco ad aprire il sito: " + ex.Message;
			}
		}
	}

	private async void Export_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new OpenFolderDialog { Title = "Dove copio i driver installati?" };
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		ExportBtn.IsEnabled = false;
		CheckBusy.Visibility = Visibility.Visible;
		CheckStatus.Text = "Copia dei driver in corso: può richiedere qualche minuto e occupare più di 1 GB…";
		try
		{
			string folder = Path.Combine(dlg.FolderName, "Driver " + DateTime.Now.ToString("yyyy-MM-dd HHmm"));
			Directory.CreateDirectory(folder);
			// Strumento di Windows: copia i pacchetti già installati, non cambia niente.
			(int code, string output) = await Cmd.RunAsync(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), "/export-driver * \"" + folder + "\"");
			int n = await Task.Run(() => Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Count());
			string last = output.Split('\n').Select((string l) => l.Trim()).LastOrDefault((string l) => l.Length > 0) ?? "";
			CheckStatus.Text = code == 0 && n > 0 ? "Copiati " + n + " driver in " + folder + ". Per reinstallarne uno: Gestione dispositivi, «Aggiorna driver», «Cerca i driver nel computer»."
				: "Copia non completa (codice " + code + ", " + n + " driver copiati). " + last;
			History.Add(PageTitle, "Copia dei driver installati: " + n + " in " + folder);
		}
		catch (Exception ex)
		{
			CheckStatus.Text = "Copia non riuscita: " + ex.Message;
		}
		CheckBusy.Visibility = _checking ? Visibility.Visible : Visibility.Collapsed;
		ExportBtn.IsEnabled = true;
	}

	// ---------- Stabilità ----------

	private async void Period_Changed(object sender, SelectionChangedEventArgs e) => await LoadStabilityAsync();

	private async Task LoadStabilityAsync()
	{
		if (PeriodPick.SelectedItem is not Period p)
		{
			return;
		}
		_stabilityCts?.Cancel();
		var cts = _stabilityCts = new CancellationTokenSource();
		CoverageText.Text = "Lettura dei registri di Windows…";
		StabilityReport r = await Task.Run(() => StabilityReport.Read(p.Days, cts.Token));
		if (cts.IsCancellationRequested)
		{
			return;
		}
		_stability = r;
		CoverageText.Text = r.Coverage;
		CountList.ItemsSource = Enum.GetValues<StabilityKind>().Select((StabilityKind k) => new CountRow(StabilityReport.Name(k), r.Count(k)?.ToString(It) ?? "n.d.",
			r.Count(k) switch
			{
				null => Palette.Sub,
				0 => Palette.Ok,
				_ => k is StabilityKind.Bsod or StabilityKind.Whea or StabilityKind.Disk ? Palette.Danger : Palette.Warn
			})).ToList();
		EventList.ItemsSource = r.Events.Take(30).Select((StabilityEvent x) => new EnvRow(x.Time.ToString("dd/MM/yyyy HH:mm", It), StabilityReport.Name(x.Kind) + (x.Detail.Length > 0 ? ": " + x.Detail : ""))).ToList();
		EventsExpander.Visibility = r.Events.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	// ---------- Sensori ----------

	private async Task ReadSensorsAsync()
	{
		if (_sensorBusy || !IsVisible || Window.GetWindow(this)?.WindowState == WindowState.Minimized)
		{
			return;
		}
		_sensorBusy = true;
		try
		{
			SensorHub? hub = _hub;
			int? disk = _systemDisk;
			(hub, List<SensorReading> readings) = await Task.Run(() =>
			{
				SensorHub h = hub ?? SensorHub.Open(disk);
				return (h, h.Read());
			});
			if (!IsVisible)
			{
				hub.Dispose();
				_hub = null;
				return;
			}
			_hub = hub;
			_readings = readings;
			SensorList.ItemsSource = readings.Select((SensorReading r) => new SensorRow(r.Name, LabSeries.Number(r.Value) + " " + r.Unit, r.Source)).ToList();
			List<(string Name, string Why)> missing = SensorHub.Missing(readings);
			MissingTitle.Visibility = missing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
			MissingList.ItemsSource = missing.Select(((string Name, string Why) m) => new EnvRow(m.Name, m.Why)).ToList();
		}
		catch
		{
		}
		finally
		{
			_sensorBusy = false;
		}
	}

	private void StopSensors()
	{
		_timer.Stop();
		SensorHub? hub = _hub;
		_hub = null;
		if (hub != null)
		{
			Task.Run(hub.Dispose);
		}
	}

	// ---------- Rapporto, copia e ripristino ----------

	private async void Report_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new SaveFileDialog { Title = "Salva il rapporto", FileName = "TurboPC rapporto " + DateTime.Now.ToString("yyyy-MM-dd") + ".txt", Filter = "File di testo|*.txt" };
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		try
		{
			string text = PcReport.Build(AppVersion, _hardware.Select((EnvRow r) => (r.Label, r.Value)), _drivers, _verdicts, _stability, _readings, DateTime.Now);
			await File.WriteAllTextAsync(dlg.FileName, text);
			CheckStatus.Text = "";
			HardwareStatus.Text = "Rapporto salvato in " + dlg.FileName;
			HardwareStatus.Visibility = Visibility.Visible;
		}
		catch (Exception ex)
		{
			HardwareStatus.Text = "Rapporto non salvato: " + ex.Message;
			HardwareStatus.Visibility = Visibility.Visible;
		}
	}

	private async void Backup_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new SaveFileDialog { Title = "Salva i dati di TurboPC", FileName = "TurboPC dati " + DateTime.Now.ToString("yyyy-MM-dd") + ".zip", Filter = "Archivio zip|*.zip" };
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		try
		{
			AppSettings.Current.Save();
			int n = await Task.Run(() => new DataBackup().Create(dlg.FileName, AppVersion));
			BackupStatus.Text = "Copia salvata: " + n + " file in " + dlg.FileName;
			History.Add(PageTitle, "Copia dei dati di TurboPC salvata in " + dlg.FileName);
		}
		catch (Exception ex)
		{
			BackupStatus.Text = "Copia non riuscita: " + ex.Message;
		}
	}

	private async void Restore_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new OpenFileDialog { Title = "Scegli la copia da ripristinare", Filter = "Archivio zip|*.zip" };
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		try
		{
			var backup = new DataBackup();
			(BackupManifest m, List<RestoreItem> items) = await Task.Run(() => backup.Preview(dlg.FileName));
			List<RestoreItem> changes = items.Where((RestoreItem i) => i.Action != RestoreAction.Same).ToList();
			if (changes.Count == 0)
			{
				BackupStatus.Text = "I dati di adesso sono già uguali a quelli della copia: niente da ripristinare.";
				return;
			}
			string text = "Copia del " + m.Date.ToString("dd/MM/yyyy HH:mm", It) + ", TurboPC " + m.Version + ".\n\n" + string.Join("\n", changes.Select((RestoreItem i) => "•  " + DataBackup.Describe(i.Name) + ": " + (i.Action == RestoreAction.Add ? "adesso manca, viene aggiunto" : "viene sostituito")))
				+ "\n\nI dati di adesso vengono prima salvati da parte. In Windows non cambia niente; «Avvio con Windows» e «Boost intelligente» restano come sono ora.\n\nRipristinare?";
			if (MessageBox.Show(Window.GetWindow(this), text, "Ripristina i dati di TurboPC", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
			{
				return;
			}
			string safety = await Task.Run(() => backup.Restore(dlg.FileName, AppVersion));
			AppSettings.ReloadAfterRestore();
			BackupStatus.Text = "Ripristino fatto. Chiudi e riapri TurboPC per vedere tutto aggiornato. I dati di prima sono in " + safety;
			History.Add(PageTitle, "Dati di TurboPC ripristinati dalla copia del " + m.Date.ToString("dd/MM/yyyy HH:mm", It));
		}
		catch (Exception ex)
		{
			BackupStatus.Text = "Ripristino non fatto: " + ex.Message;
		}
	}
}
