using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class DriversView : UserControl, IPage
{
	private const string PageTitle = "Driver e aggiornamenti";

	private bool _loaded;

	private bool _busy;

	private List<UpdateItem> _updates = new List<UpdateItem>();

	public DriversView()
	{
		InitializeComponent();
	}

	public async void OnShown()
	{
		if (_loaded)
		{
			return;
		}
		_loaded = true;
		PcIdentity pc = DriverManager.Identity();
		PcTitle.Text = (pc.Manufacturer.Length > 0 || pc.Model.Length > 0) ? (DriverManager.Brand(pc.Manufacturer) + " " + pc.Model).Trim() : "Il tuo PC";
		PcBios.Text = (pc.Bios.Length > 0) ? ("BIOS versione " + pc.Bios + (pc.BiosDate.HasValue ? (" del " + pc.BiosDate.Value.ToString("dd/MM/yyyy") + Ago(pc.BiosDate.Value)) : "")) : "";
		PcGpus.Text = string.Join("\n", GpuMonitor.DisplayDrivers().Select((DisplayDriver d) => d.Name + ": driver " + d.FriendlyVersion + (d.Date.HasValue ? (" del " + d.Date.Value.ToString("dd/MM/yyyy") + Ago(d.Date.Value)) : "")));
		ToolsList.ItemsSource = DriverManager.VendorTools(pc);
		InstalledStatus.Text = "Lettura dei driver installati…";
		try
		{
			List<InstalledDriver> list = await DriverManager.LoadInstalledAsync();
			InstalledList.ItemsSource = list;
			InstalledStatus.Text = $"{list.Count} driver dei produttori installati.";
		}
		catch (Exception ex)
		{
			InstalledStatus.Text = "Impossibile leggere i driver: " + ex.Message;
		}
	}

	private static string Ago(DateTime d)
	{
		int days = (int)(DateTime.Today - d).TotalDays;
		string text = (days < 31) ? "questo mese" : ((days < 365) ? $"{days / 30} mesi fa" : ((days < 730) ? "più di 1 anno fa" : $"{days / 365} anni fa"));
		return " (" + text + ")";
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
			Task<(List<UpdateItem> Items, string? Error)> windows = UpdateCenter.SearchWindowsAsync();
			Task<(UpdateItem? Item, string? Note)> nvidia = UpdateCenter.SearchNvidiaAsync();
			Task<(List<UpdateItem> Items, string? Error)> apps = UpdateCenter.SearchAppsAsync();
			await Task.WhenAll(windows, nvidia, apps);
			List<UpdateItem> found = new List<UpdateItem>();
			List<string> notes = new List<string>();
			found.AddRange(windows.Result.Items.Where((UpdateItem u) => u.Source == UpdateSource.Windows));
			found.AddRange(windows.Result.Items.Where((UpdateItem u) => u.Source == UpdateSource.Driver));
			if (windows.Result.Error != null)
			{
				notes.Add(windows.Result.Error);
			}
			if (nvidia.Result.Item != null)
			{
				found.Add(nvidia.Result.Item);
			}
			if (nvidia.Result.Note != null)
			{
				notes.Add(nvidia.Result.Note);
			}
			found.AddRange(apps.Result.Items);
			if (apps.Result.Error != null)
			{
				notes.Add(apps.Result.Error);
			}
			int real = found.Count;
			found.Add(UpdateCenter.StoreItem());
			_updates = found;
			WuStatus.Text = (real == 0) ? "✔ Nessun aggiornamento trovato: Windows, driver e app sono aggiornati. Puoi comunque far controllare le app dello Store." : ((real == 1) ? "Trovato 1 aggiornamento:" : $"Trovati {real} aggiornamenti:");
			if (notes.Count > 0)
			{
				SourcesStatus.Text = string.Join("\n", notes);
				SourcesStatus.Visibility = Visibility.Visible;
			}
			UpdatesList.ItemsSource = found;
			InstallBtn.Visibility = Visibility.Visible;
			History.Add(PageTitle, $"Ricerca aggiornamenti: {real} disponibili");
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
		_busy = true;
		SearchBtn.IsEnabled = false;
		InstallBtn.IsEnabled = false;
		OutputBox.Clear();
		OutputTitle.Text = "Aggiornamenti — in corso…";
		OutputPanel.Visibility = Visibility.Visible;
		bool reboot = false;
		int ok = 0;
		int failed = 0;
		try
		{
			if (answer == MessageBoxResult.Yes)
			{
				await ActionCatalog.CreateRestorePointAsync(Log);
				Log("");
			}
			// Una fonte alla volta: due installazioni insieme si bloccano a vicenda.
			List<UpdateItem> wu = chosen.Where((UpdateItem u) => u.Source is UpdateSource.Windows or UpdateSource.Driver).ToList();
			if (wu.Count > 0)
			{
				reboot |= await UpdateCenter.InstallWindowsAsync(wu.Select((UpdateItem u) => u.Id), Log);
				Log("");
			}
			foreach (UpdateItem nv in chosen.Where((UpdateItem u) => u.Source == UpdateSource.Nvidia))
			{
				if (await UpdateCenter.InstallNvidiaAsync(nv, Log))
				{
					ok++;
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
					ok++;
				}
				else
				{
					failed++;
				}
			}
			if (chosen.Any((UpdateItem u) => u.Source == UpdateSource.Store))
			{
				Log("");
				await UpdateCenter.StartStoreUpdatesAsync(Log);
			}
			Log("");
			Log(reboot ? "✔ Finito. RIAVVIO NECESSARIO per completare gli aggiornamenti di Windows." : "✔ Finito.");
			OutputTitle.Text = (failed > 0) ? $"Aggiornamenti — terminati ({failed} non riusciti)" : "Aggiornamenti — terminati";
			History.Add(PageTitle, $"Aggiornati: {string.Join(", ", chosen.Select((UpdateItem u) => u.Title))}");
		}
		catch (Exception ex)
		{
			Log("Errore: " + ex.Message);
			OutputTitle.Text = "Aggiornamenti — non riusciti";
		}
		finally
		{
			_busy = false;
			SearchBtn.IsEnabled = true;
			InstallBtn.IsEnabled = true;
		}
		if (reboot)
		{
			MessageBox.Show("Per completare gli aggiornamenti di Windows devi riavviare il PC.\n\nSalva il lavoro aperto e riavvia quando vuoi.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Asterisk);
		}
		await SearchAsync();
	}

	private void Log(string line)
	{
		Dispatcher.InvokeAsync(() =>
		{
			OutputBox.AppendText(line + Environment.NewLine);
			OutputBox.ScrollToEnd();
		});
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
