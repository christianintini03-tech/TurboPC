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

	private List<DriverUpdate> _updates = new List<DriverUpdate>();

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
		WuStatus.Text = "Ricerca su Windows Update in corso (di solito 15-60 secondi)…";
		try
		{
			(List<DriverUpdate> updates, string? error) = await DriverManager.SearchUpdatesAsync();
			_updates = updates;
			if (error != null)
			{
				WuStatus.Text = error;
			}
			else if (updates.Count == 0)
			{
				WuStatus.Text = "✔ Nessun aggiornamento driver disponibile su Windows Update: i tuoi driver sono aggiornati per Microsoft. Controlla comunque gli strumenti dei produttori qui sotto per la scheda video.";
			}
			else
			{
				WuStatus.Text = (updates.Count == 1) ? "Trovato 1 aggiornamento driver:" : $"Trovati {updates.Count} aggiornamenti driver:";
				UpdatesList.ItemsSource = updates;
				InstallBtn.Visibility = Visibility.Visible;
			}
			History.Add(PageTitle, (error != null) ? ("Ricerca driver non riuscita: " + error) : $"Ricerca driver su Windows Update: {updates.Count} disponibili");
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
		List<DriverUpdate> chosen = _updates.Where((DriverUpdate u) => u.IsSelected).ToList();
		if (_busy || chosen.Count == 0)
		{
			return;
		}
		string names = string.Join("\n", chosen.Take(8).Select((DriverUpdate u) => "• " + u.Title));
		MessageBoxResult answer = MessageBox.Show($"Installare {chosen.Count} driver?\n\n{names}\n\nConsiglio: crea prima un punto di ripristino, così se un driver dà problemi torni indietro in un minuto.\n\nSì = crea il punto di ripristino e installa\nNo = installa senza punto di ripristino\nAnnulla = non fare nulla", PageTitle, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
		if (answer == MessageBoxResult.Cancel)
		{
			return;
		}
		_busy = true;
		SearchBtn.IsEnabled = false;
		InstallBtn.IsEnabled = false;
		OutputBox.Clear();
		OutputTitle.Text = "Installazione driver — in corso…";
		OutputPanel.Visibility = Visibility.Visible;
		bool reboot = false;
		try
		{
			if (answer == MessageBoxResult.Yes)
			{
				await ActionCatalog.CreateRestorePointAsync(Log);
				Log("");
			}
			reboot = await DriverManager.InstallAsync(chosen.Select((DriverUpdate u) => u.Id), Log);
			OutputTitle.Text = "Installazione driver — terminata";
			History.Add(PageTitle, $"Installati driver da Windows Update: {string.Join(", ", chosen.Select((DriverUpdate u) => u.Title))}");
		}
		catch (Exception ex)
		{
			Log("Errore: " + ex.Message);
			OutputTitle.Text = "Installazione driver — non riuscita";
		}
		finally
		{
			_busy = false;
			SearchBtn.IsEnabled = true;
			InstallBtn.IsEnabled = true;
		}
		if (reboot)
		{
			MessageBox.Show("Per completare l'installazione dei driver devi riavviare il PC.\n\nSalva il lavoro aperto e riavvia quando vuoi.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Asterisk);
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
