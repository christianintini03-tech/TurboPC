using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC.Views;

public sealed record SensorRow(string Name, string Value, string Source);

/// <summary>Gestione PC › Hardware e sensori: inventario, sensori dal vivo e rapporto. Legge soltanto.</summary>
public partial class HardwareView : UserControl, IPage
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.0) };

	private List<EnvRow> _hardware = new List<EnvRow>();

	private List<SensorReading> _readings = new List<SensorReading>();

	private SensorHub? _hub;

	private int? _systemDisk;

	private bool _sensorBusy;

	private static string AppVersion => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "";

	public HardwareView()
	{
		InitializeComponent();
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
	}

	// ---------- Hardware ----------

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
		(PcIdentity pc, List<string> gpus) = await Task.Run(() =>
		{
			List<string> cards;
			try
			{
				cards = GpuMonitor.Adapters.Select((GpuAdapter a) => a.Name).Distinct().ToList();
			}
			catch
			{
				cards = new List<string>();
			}
			return (DriverManager.Identity(), cards);
		});

		var rows = new List<EnvRow>();
		void Add(string label, string? value) => rows.Add(new EnvRow(label, string.IsNullOrWhiteSpace(value) ? "non letto" : value.Trim()));
		Add("Scheda madre o modello", (DriverManager.Brand(pc.Manufacturer) + " " + pc.Model).Trim());
		Add("BIOS installato", pc.Bios.Length == 0 ? null : pc.Bios + (pc.BiosDate is DateTime d ? " del " + d.ToString("dd/MM/yyyy", It) + " (" + Fmt.Ago(d) + ")" : "") + "  –  l'ultima versione si controlla solo sul sito del produttore");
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

	// ---------- Rapporto ----------

	private async void Report_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new SaveFileDialog { Title = "Salva il rapporto", FileName = "TurboPC rapporto " + DateTime.Now.ToString("yyyy-MM-dd") + ".txt", Filter = "File di testo|*.txt" };
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		ReportBtn.IsEnabled = false;
		HardwareStatus.Text = "Preparo il rapporto: leggo i driver e i registri di Windows…";
		HardwareStatus.Visibility = Visibility.Visible;
		try
		{
			(List<DriverGroup>? drivers, Dictionary<string, DriverVerdict> verdicts, StabilityReport? stability) = await Task.Run(() =>
			{
				List<PnpDriver>? present = DeviceInventory.Present();
				// I registri si rileggono solo se la diagnosi non è stata fatta da poco.
				DiagReport? last = EventDiagnostics.Last;
				if (last == null || DateTime.Now - last.At > TimeSpan.FromMinutes(10))
				{
					last = EventDiagnostics.Analyze(30, CancellationToken.None);
				}
				return (present == null ? null : DeviceInventory.Group(present), new DriverVerdictStore().Load(), last.Stability);
			});
			string text = PcReport.Build(AppVersion, _hardware.Select((EnvRow r) => (r.Label, r.Value)), drivers, verdicts, stability, _readings, DateTime.Now);
			await File.WriteAllTextAsync(dlg.FileName, text);
			HardwareStatus.Text = "Rapporto salvato in " + dlg.FileName;
		}
		catch (Exception ex)
		{
			HardwareStatus.Text = "Rapporto non salvato: " + ex.Message;
		}
		ReportBtn.IsEnabled = true;
	}
}
