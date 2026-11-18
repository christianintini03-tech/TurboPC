using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class AppsView : UserControl, IPage, IComponentConnector, IStyleConnector
{
	private List<InstalledApp> _apps = new List<InstalledApp>();

	private bool _loaded;

	public AppsView()
	{
		InitializeComponent();
		_loaded = true;
	}

	public async void OnShown()
	{
		_apps = await Task.Run(() => AppManager.Load());
		SummaryText.Text = $"{_apps.Count} programmi installati  •  {Fmt.Bytes(_apps.Sum((InstalledApp a) => a.SizeBytes))} occupati (stima)";
		ApplyFilter();
	}

	private void ApplyFilter()
	{
		if (!_loaded)
		{
			return;
		}
		string query = SearchBox.Text.Trim();
		SearchHint.Visibility = ((SearchBox.Text.Length != 0) ? Visibility.Collapsed : Visibility.Visible);
		IEnumerable<InstalledApp> source = _apps;
		if (query.Length > 0)
		{
			source = source.Where((InstalledApp a) => a.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || a.Publisher.Contains(query, StringComparison.CurrentCultureIgnoreCase));
		}
		source = ((SortSize.IsChecked == true) ? source.OrderByDescending((InstalledApp a) => a.SizeBytes) : source.OrderBy((InstalledApp a) => a.Name, StringComparer.CurrentCultureIgnoreCase));
		ItemsList.ItemsSource = source.ToList();
	}

	private void Search_Changed(object sender, TextChangedEventArgs e)
	{
		ApplyFilter();
	}

	private void Sort_Changed(object sender, RoutedEventArgs e)
	{
		ApplyFilter();
	}

	private async void Export_Click(object sender, RoutedEventArgs e)
	{
		string? usb = System.IO.DriveInfo.GetDrives().Where((System.IO.DriveInfo d) => d.DriveType == System.IO.DriveType.Removable && d.IsReady).Select((System.IO.DriveInfo d) => d.RootDirectory.FullName).FirstOrDefault();
		Microsoft.Win32.OpenFolderDialog dlg = new Microsoft.Win32.OpenFolderDialog
		{
			Title = "Dove salvo l'elenco? (meglio una chiavetta USB)",
			InitialDirectory = usb ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
		};
		if (dlg.ShowDialog() != true)
		{
			return;
		}
		string target = dlg.FolderName;
		string sysRoot = System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
		if (string.Equals(System.IO.Path.GetPathRoot(target), sysRoot, StringComparison.OrdinalIgnoreCase) && MessageBox.Show("Hai scelto il disco di Windows (" + sysRoot.TrimEnd('\\') + "): se lo formatti la cartella verrà cancellata.\n\nVa bene lo stesso, ma ricordati di copiarla su una chiavetta USB o su OneDrive prima di formattare.\n\nContinuare?", "Salva elenco programmi", MessageBoxButton.YesNo, MessageBoxImage.Exclamation) != MessageBoxResult.Yes)
		{
			return;
		}
		ExportBtn.IsEnabled = false;
		ImportBtn.IsEnabled = false;
		ExportStatus.Visibility = Visibility.Visible;
		try
		{
			ReinstallBackup.Result r = await ReinstallBackup.CreateAsync(target, (string msg) => Dispatcher.InvokeAsync(() => ExportStatus.Text = msg));
			History.Add("App", $"Salvato elenco di {r.Apps} programmi per la reinstallazione in {r.Folder}");
			string auto = (r.Winget > 0) ? $"{r.Winget} si reinstallano da soli con «{ReinstallBackup.BatFile}»." : ("Reinstallazione automatica non disponibile: " + r.WingetError);
			ExportStatus.Text = $"✔ Salvato in {r.Folder}";
			MessageBox.Show($"Elenco salvato: {r.Apps} programmi (+ {r.Components} componenti e runtime).\n\n{auto}" + (r.ExeCopied ? "\n\nNella cartella c'è anche una copia di TurboPC." : "") + "\n\nPrima di formattare copia la cartella su una chiavetta USB o su OneDrive.", "Salva elenco programmi", MessageBoxButton.OK, MessageBoxImage.Asterisk);
			Cmd.Open("explorer.exe", "\"" + r.Folder + "\"");
		}
		catch (Exception ex)
		{
			ExportStatus.Text = "Salvataggio non riuscito: " + ex.Message;
		}
		ExportBtn.IsEnabled = true;
		ImportBtn.IsEnabled = true;
	}

	private void Import_Click(object sender, RoutedEventArgs e)
	{
		Microsoft.Win32.OpenFileDialog dlg = new Microsoft.Win32.OpenFileDialog
		{
			Title = "Scegli il file " + ReinstallBackup.WingetFile + " nella cartella salvata",
			Filter = "Elenco programmi (*.json)|*.json",
			FileName = ReinstallBackup.WingetFile
		};
		if (dlg.ShowDialog() != true)
		{
			return;
		}
		int count;
		try
		{
			count = ReinstallBackup.ParseWinget(dlg.FileName).Count;
		}
		catch
		{
			count = 0;
		}
		if (count == 0)
		{
			MessageBox.Show("Questo file non contiene un elenco di programmi valido.", "Reinstalla programmi", MessageBoxButton.OK, MessageBoxImage.Exclamation);
			return;
		}
		if (MessageBox.Show($"Verranno installati {count} programmi nell'ultima versione disponibile (quelli già presenti vengono saltati o aggiornati).\n\nSi aprirà una finestra che mostra l'avanzamento: lasciala aperta finché non finisce.\n\nIniziare?", "Reinstalla programmi", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		try
		{
			ReinstallBackup.RunImport(dlg.FileName);
			History.Add("App", $"Avviata reinstallazione di {count} programmi da {dlg.FileName}");
		}
		catch (Exception ex)
		{
			MessageBox.Show("Non è stato possibile avviare la reinstallazione:\n\n" + ex.Message, "Reinstalla programmi", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private void Uninstall_Click(object sender, RoutedEventArgs e)
	{
		if (!(sender is Button { DataContext: InstalledApp dataContext }) || MessageBox.Show("Avviare la disinstallazione di «" + dataContext.Name + "»?\n\nSi aprirà il programma di rimozione ufficiale dell'app.", "Disinstalla", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		try
		{
			AppManager.Uninstall(dataContext);
			History.Add("App", "Avviata disinstallazione: " + dataContext.Name);
		}
		catch (Exception ex)
		{
			MessageBox.Show("Non è stato possibile avviare la disinstallazione:\n\n" + ex.Message, dataContext.Name, MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}
}
