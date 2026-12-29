using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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

	public string Info => _g.ClassLabel + "  •  " + _g.Provider;

	public string Version => SnapshotReader.FriendlyVersion(_g);

	public string Date => _g.Date is DateTime d ? "del " + d.ToString("dd/MM/yyyy", It) + " (" + Fmt.Ago(d) + ")" : "";

	/// <summary>Oltre tre anni si fa notare: non è per forza un problema, ma vale la pena controllare.</summary>
	public Brush DateBrush => _g.Date is DateTime d && (DateTime.Today - d).TotalDays > 1095 ? Palette.Warn : Palette.Sub;

	public string Status
	{
		get
		{
			string s = _g.Virtual ? "dispositivo virtuale" : PcReport.StatusText(_v);
			return char.ToUpper(s[0], It) + s.Substring(1);
		}
	}

	public string Source => _g.Virtual ? "Creato da un programma: si aggiorna con quello" : _v == null ? "Premi «Cerca tutti gli aggiornamenti»" : PcReport.SourceText(_v) + (_v.LatestDate is DateTime d ? "; driver del " + d.ToString("dd/MM/yyyy", It) : "");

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

/// <summary>Gestione PC › Driver e aggiornamenti: una ricerca sola per Windows, driver e app, e lo stato di ogni driver installato.</summary>
public partial class DriversView : UserControl, IPage
{
	private const string PageTitle = "Driver e aggiornamenti";

	private readonly DriverVerdictStore _verdictStore = new DriverVerdictStore();

	private Dictionary<string, DriverVerdict> _verdicts = new Dictionary<string, DriverVerdict>();

	private List<DriverGroup>? _drivers;

	private string _manufacturer = "";

	private bool _busy;

	private List<UpdateItem> _updates = new List<UpdateItem>();

	public DriversView()
	{
		InitializeComponent();
	}

	public async void OnShown()
	{
		if (ToolsList.ItemsSource == null)
		{
			PcIdentity pc = DriverManager.Identity();
			_manufacturer = pc.Manufacturer;
			ToolsList.ItemsSource = DriverManager.VendorTools(pc);
		}
		await LoadDriversAsync();
	}

	/// <summary>Driver installati, dal registro: è immediato, quindi si rilegge ogni volta (possono essere cambiati fuori da TurboPC).</summary>
	private async Task LoadDriversAsync()
	{
		try
		{
			(_drivers, _verdicts) = await Task.Run(() =>
			{
				List<PnpDriver>? present = DeviceInventory.Present();
				return (present == null ? null : DeviceInventory.Group(present), _verdictStore.Load());
			});
			ShowDrivers();
		}
		catch (Exception ex)
		{
			InstalledStatus.Text = "Impossibile leggere i driver: " + ex.Message;
		}
	}

	private void ShowDrivers()
	{
		if (_drivers == null)
		{
			InstalledStatus.Text = "L'elenco dei driver non si può leggere.";
			return;
		}
		DriverList.ItemsSource = _drivers.OrderBy((DriverGroup g) => g.Virtual).ThenBy((DriverGroup g) => g.Class == "DISPLAY" ? 0 : 1).ThenBy((DriverGroup g) => g.ClassLabel, StringComparer.CurrentCultureIgnoreCase).ThenBy((DriverGroup g) => g.Name, StringComparer.CurrentCultureIgnoreCase)
			.Select((DriverGroup g) => new DriverRow(g, DriverVerdictStore.For(g, _verdicts), _manufacturer)).ToList();
		int news = _drivers.Count((DriverGroup g) => DriverVerdictStore.For(g, _verdicts)?.Status == DriverStatus.UpdateAvailable);
		InstalledStatus.Text = _drivers.Count + " driver dei produttori installati" + (news == 0 ? "." : news == 1 ? ", 1 ha una versione più nuova." : ", " + news + " hanno una versione più nuova.");
	}

	/// <summary>Stato dei driver dalle stesse risposte usate per gli aggiornamenti: nessuna seconda ricerca.</summary>
	private async Task UpdateVerdictsAsync(WindowsSearch windows, UpdateCenter.NvidiaCheck? nvidia)
	{
		if (_drivers is not List<DriverGroup> drivers)
		{
			return;
		}
		_verdicts = await Task.Run(() => _verdictStore.Merge(DriverVerification.Evaluate(drivers, windows.Drivers, nvidia, DateTime.Now)));
		ShowDrivers();
	}

	private async void Search_Click(object sender, RoutedEventArgs e)
	{
		await SearchAsync();
	}

	private async Task SearchAsync()
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		SearchBtn.IsEnabled = false;
		InstallBtn.Visibility = Visibility.Collapsed;
		UpdatesList.ItemsSource = null;
		SourcesStatus.Visibility = Visibility.Collapsed;
		WuStatus.Text = "Ricerca in corso su Windows Update, sito NVIDIA e app installate (di solito 30-90 secondi)…";
		try
		{
			Task<WindowsSearch> windows = UpdateCenter.SearchWindowsAsync();
			Task<UpdateCenter.NvidiaCheck?> nvidiaCheck = UpdateCenter.CheckNvidiaAsync();
			Task<AppsSearch> apps = UpdateCenter.SearchAppsAsync();
			await Task.WhenAll(windows, nvidiaCheck, apps);
			(UpdateItem? nvidiaItem, string? nvidiaNote) = UpdateCenter.NvidiaItem(nvidiaCheck.Result);
			List<UpdateItem> found = new List<UpdateItem>();
			List<string> notes = new List<string>();
			found.AddRange(windows.Result.Items.Where((UpdateItem u) => u.Source == UpdateSource.Windows));
			found.AddRange(windows.Result.Items.Where((UpdateItem u) => u.Source == UpdateSource.Driver));
			if (windows.Result.Error != null)
			{
				notes.Add(windows.Result.Error);
			}
			if (windows.Result.NeedUser.Count > 0)
			{
				notes.Add("Da fare a mano in Windows Update, perché chiedono una conferma: " + string.Join("; ", windows.Result.NeedUser.Select((UpdateItem u) => u.Title)) + ".");
			}
			if (nvidiaItem != null)
			{
				found.Add(nvidiaItem);
			}
			if (nvidiaNote != null)
			{
				notes.Add(nvidiaNote);
			}
			found.AddRange(apps.Result.Items);
			if (apps.Result.Error != null)
			{
				notes.Add(apps.Result.Error);
			}
			if (apps.Result.Excluded.Count > 0)
			{
				notes.Add("Esclusi dall'elenco: " + string.Join(", ", apps.Result.Excluded) + ". " + StreamingApps.Reason + ".");
			}
			int real = found.Count;
			found.Add(UpdateCenter.StoreItem());
			_updates = found;
			bool allAnswered = windows.Result.Error == null && apps.Result.Error == null && nvidiaCheck.Result?.Error == null;
			WuStatus.Text = (real == 0) ? (allAnswered ? "✔ Nessun aggiornamento trovato. Puoi comunque far controllare le app dello Store." : "Nessun aggiornamento trovato, ma non tutte le fonti hanno risposto.") : ((real == 1) ? "Trovato 1 aggiornamento:" : $"Trovati {real} aggiornamenti:");
			if (notes.Count > 0)
			{
				SourcesStatus.Text = string.Join("\n", notes);
				SourcesStatus.Visibility = Visibility.Visible;
			}
			UpdatesList.ItemsSource = found;
			InstallBtn.Visibility = Visibility.Visible;
			History.Add(PageTitle, $"Ricerca aggiornamenti: {real} disponibili");
			await UpdateVerdictsAsync(windows.Result, nvidiaCheck.Result);
		}
		catch (Exception ex)
		{
			WuStatus.Text = "Ricerca non riuscita: " + ex.Message;
		}
		finally
		{
			_busy = false;
			SearchBtn.IsEnabled = true;
		}
	}

	private async void Install_Click(object sender, RoutedEventArgs e)
	{
		List<UpdateItem> chosen = _updates.Where((UpdateItem u) => u.IsSelected).ToList();
		if (_busy || chosen.Count == 0)
		{
			return;
		}
		string names = string.Join("\n", chosen.Take(10).Select((UpdateItem u) => "• " + u.Title)) + ((chosen.Count > 10) ? $"\n… e altri {chosen.Count - 10}" : "");
		MessageBoxResult answer = MessageBox.Show($"Aggiornare {chosen.Count} voci?\n\n{names}\n\nTutto avviene da TurboPC, senza finestre: puoi continuare a usare il PC (durante il driver video lo schermo può spegnersi per qualche secondo). Chiudi prima le app che verranno aggiornate.\n\nConsiglio: crea prima un punto di ripristino.\n\nSì = crea il punto di ripristino e aggiorna\nNo = aggiorna senza punto di ripristino\nAnnulla = non fare nulla", PageTitle, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
		if (answer == MessageBoxResult.Cancel)
		{
			return;
		}
		await RunUpdatesAsync(chosen, answer == MessageBoxResult.Yes);
	}

	/// <summary>Aggiorna una sola voce, dal pulsante sulla sua riga.</summary>
	private async void UpdateOne_Click(object sender, RoutedEventArgs e)
	{
		if (_busy || sender is not Button { DataContext: UpdateItem item })
		{
			return;
		}
		bool restorePoint = false;
		// Per Windows e i driver si propone il punto di ripristino; le app si aggiornano subito.
		if (item.Source is UpdateSource.Windows or UpdateSource.Driver or UpdateSource.Nvidia)
		{
			MessageBoxResult answer = MessageBox.Show($"Aggiornare «{item.Title}»?\n\nConsiglio: crea prima un punto di ripristino.\n\nSì = crea il punto di ripristino e aggiorna\nNo = aggiorna senza punto di ripristino\nAnnulla = non fare nulla", PageTitle, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
			if (answer == MessageBoxResult.Cancel)
			{
				return;
			}
			restorePoint = answer == MessageBoxResult.Yes;
		}
		await RunUpdatesAsync(new List<UpdateItem> { item }, restorePoint);
	}

	/// <summary>Installa le voci date, una fonte alla volta; quelle riuscite spariscono dall'elenco.</summary>
	private async Task RunUpdatesAsync(List<UpdateItem> chosen, bool restorePoint)
	{
		_busy = true;
		SearchBtn.IsEnabled = false;
		InstallBtn.IsEnabled = false;
		OutputBox.Clear();
		OutputTitle.Text = (chosen.Count == 1) ? (chosen[0].Title + " — in corso…") : "Aggiornamenti — in corso…";
		OutputPanel.Visibility = Visibility.Visible;
		bool reboot = false;
		List<UpdateItem> done = new List<UpdateItem>();
		int failed = 0;
		PendingUpdate? pending = null;
		try
		{
			if (restorePoint)
			{
				await ActionCatalog.CreateRestorePointAsync(Log);
				Log("");
			}
			List<UpdateItem> system = chosen.Where((UpdateItem u) => u.Source is UpdateSource.Windows or UpdateSource.Driver or UpdateSource.Nvidia).ToList();
			if (system.Count > 0)
			{
				Log("Fotografia del PC prima dell'aggiornamento (per il Benchmark Lab)…");
				pending = await LabService.BeforeUpdateAsync(system.Count == 1 ? system[0].Title : system.Count + " aggiornamenti di Windows e driver");
			}
			// Una fonte alla volta: due installazioni insieme si bloccano a vicenda.
			List<UpdateItem> wu = chosen.Where((UpdateItem u) => u.Source is UpdateSource.Windows or UpdateSource.Driver).ToList();
			if (wu.Count > 0)
			{
				(bool ok, bool needReboot) = await UpdateCenter.InstallWindowsAsync(wu.Select((UpdateItem u) => u.Id), Log);
				reboot |= needReboot;
				if (ok)
				{
					done.AddRange(wu);
				}
				else
				{
					failed++;
				}
				Log("");
			}
			foreach (UpdateItem nv in chosen.Where((UpdateItem u) => u.Source == UpdateSource.Nvidia))
			{
				if (await UpdateCenter.InstallNvidiaAsync(nv, Log))
				{
					done.Add(nv);
				}
				else
				{
					failed++;
				}
				Log("");
			}
			foreach (UpdateItem app in chosen.Where((UpdateItem u) => u.Source == UpdateSource.App))
			{
				if (await UpdateCenter.InstallAppAsync(app, Log))
				{
					done.Add(app);
				}
				else
				{
					failed++;
				}
			}
			foreach (UpdateItem store in chosen.Where((UpdateItem u) => u.Source == UpdateSource.Store))
			{
				Log("");
				if (await UpdateCenter.StartStoreUpdatesAsync(Log))
				{
					done.Add(store);
				}
				else
				{
					failed++;
				}
			}
			if (pending != null)
			{
				Log(reboot ? "La fotografia «dopo» verrà scattata alla prima apertura di TurboPC dopo il riavvio." : "Fotografia del PC dopo l'aggiornamento…");
				await LabService.AfterUpdateAsync(pending, reboot, done.Any((UpdateItem u) => system.Contains(u)));
				pending = null;
			}
			Log("");
			Log(reboot ? "✔ Finito. RIAVVIO NECESSARIO per completare gli aggiornamenti di Windows." : "✔ Finito.");
			string what = (chosen.Count == 1) ? chosen[0].Title : "Aggiornamenti";
			OutputTitle.Text = (failed > 0) ? (what + " — terminato con errori") : (what + " — terminato");
			if (done.Count > 0)
			{
				History.Add(PageTitle, "Aggiornati: " + string.Join(", ", done.Select((UpdateItem u) => u.Title)));
			}
		}
		catch (Exception ex)
		{
			Log("Errore: " + ex.Message);
			OutputTitle.Text = "Aggiornamenti — non riusciti";
		}
		finally
		{
			if (pending != null)
			{
				// Interrotto da un errore: qualcosa può essere cambiato lo stesso.
				await LabService.AfterUpdateAsync(pending, reboot, anythingInstalled: true);
			}
			_busy = false;
			SearchBtn.IsEnabled = true;
			InstallBtn.IsEnabled = true;
		}
		// Le voci aggiornate escono dall'elenco, senza rifare tutta la ricerca.
		_updates = _updates.Except(done).ToList();
		UpdatesList.ItemsSource = _updates;
		int left = _updates.Count((UpdateItem u) => u.Source != UpdateSource.Store);
		WuStatus.Text = (left == 0) ? "✔ Installato tutto quello che era stato trovato." : ((left == 1) ? "Resta 1 aggiornamento:" : $"Restano {left} aggiornamenti:");
		InstallBtn.Visibility = (_updates.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
		await LoadDriversAsync();
		if (reboot)
		{
			MessageBox.Show("Per completare gli aggiornamenti di Windows devi riavviare il PC.\n\nSalva il lavoro aperto e riavvia quando vuoi.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Asterisk);
		}
	}

	private void Log(string line)
	{
		Dispatcher.InvokeAsync(() =>
		{
			OutputBox.AppendText(line + Environment.NewLine);
			OutputBox.ScrollToEnd();
		});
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
				InstalledStatus.Text = "Non riesco ad aprire il sito: " + ex.Message;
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
		ExportBusy.Visibility = Visibility.Visible;
		InstalledStatus.Text = "Copia dei driver in corso: può richiedere qualche minuto e occupare più di 1 GB…";
		try
		{
			string folder = Path.Combine(dlg.FolderName, "Driver " + DateTime.Now.ToString("yyyy-MM-dd HHmm"));
			Directory.CreateDirectory(folder);
			// Strumento di Windows: copia i pacchetti già installati, non cambia niente.
			(int code, string output) = await Cmd.RunAsync(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), "/export-driver * \"" + folder + "\"");
			int n = await Task.Run(() => Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Count());
			string last = output.Split('\n').Select((string l) => l.Trim()).LastOrDefault((string l) => l.Length > 0) ?? "";
			InstalledStatus.Text = code == 0 && n > 0 ? "Copiati " + n + " driver in " + folder + ". Per reinstallarne uno: Gestione dispositivi, «Aggiorna driver», «Cerca i driver nel computer»."
				: "Copia non completa (codice " + code + ", " + n + " driver copiati). " + last;
			History.Add(PageTitle, "Copia dei driver installati: " + n + " in " + folder);
		}
		catch (Exception ex)
		{
			InstalledStatus.Text = "Copia non riuscita: " + ex.Message;
		}
		ExportBusy.Visibility = Visibility.Collapsed;
		ExportBtn.IsEnabled = true;
	}

	private async void Tool_Click(object sender, RoutedEventArgs e)
	{
		if (sender is Button { DataContext: ActionItem action })
		{
			try
			{
				await action.Run(Log);
			}
			catch (Exception ex)
			{
				MessageBox.Show(ex.Message, action.Title, MessageBoxButton.OK, MessageBoxImage.Asterisk);
			}
		}
	}

	private void CloseOutput_Click(object sender, RoutedEventArgs e)
	{
		if (!_busy)
		{
			OutputPanel.Visibility = Visibility.Collapsed;
		}
	}
}
