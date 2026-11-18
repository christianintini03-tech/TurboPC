using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class StorageView : UserControl, IPage, IComponentConnector, IStyleConnector
{
	private readonly ObservableCollection<FileItem> _large = new ObservableCollection<FileItem>();

	private readonly ObservableCollection<DupGroup> _dups = new ObservableCollection<DupGroup>();

	private CancellationTokenSource? _cts;

	public StorageView()
	{
		InitializeComponent();
		LargeList.ItemsSource = _large;
		DupList.ItemsSource = _dups;
		FolderBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
	}

	public void OnShown()
	{
		LoadDrives();
	}

	private void LoadDrives()
	{
		List<DriveItem> list = new List<DriveItem>();
		DriveInfo[] drives = DriveInfo.GetDrives();
		foreach (DriveInfo driveInfo in drives)
		{
			try
			{
				if (driveInfo.IsReady && driveInfo.TotalSize > 0 && (driveInfo.DriveType == DriveType.Fixed || driveInfo.DriveType == DriveType.Removable))
				{
					double num = 100.0 * (double)(driveInfo.TotalSize - driveInfo.AvailableFreeSpace) / (double)driveInfo.TotalSize;
					string text = (string.IsNullOrWhiteSpace(driveInfo.VolumeLabel) ? "Disco locale" : driveInfo.VolumeLabel);
					string text2 = driveInfo.Name.TrimEnd(Path.DirectorySeparatorChar);
					list.Add(new DriveItem
					{
						Title = text + " (" + text2 + ")",
						PercentText = num.ToString("0") + "% occupato",
						Detail = Fmt.Bytes(driveInfo.AvailableFreeSpace) + " liberi di " + Fmt.Bytes(driveInfo.TotalSize),
						UsedPercent = num,
						BarBrush = ((num >= 90.0) ? Palette.Danger : ((num >= 75.0) ? Palette.Warn : Palette.Accent))
					});
				}
			}
			catch
			{
			}
		}
		DrivesList.ItemsSource = list;
	}

	private long MinBytes()
	{
		if (Min50.IsChecked == true)
		{
			return 52428800L;
		}
		if (Min500.IsChecked == true)
		{
			return 524288000L;
		}
		if (Min1000.IsChecked == true)
		{
			return 1073741824L;
		}
		return 104857600L;
	}

	private void Browse_Click(object sender, RoutedEventArgs e)
	{
		OpenFolderDialog openFolderDialog = new OpenFolderDialog
		{
			Title = "Scegli la cartella da analizzare",
			InitialDirectory = FolderBox.Text
		};
		if (openFolderDialog.ShowDialog() == true)
		{
			FolderBox.Text = openFolderDialog.FolderName;
		}
	}

	private void SetBusy(bool busy)
	{
		LargeBtn.IsEnabled = !busy;
		DupBtn.IsEnabled = !busy;
		CancelBtn.Visibility = ((!busy) ? Visibility.Collapsed : Visibility.Visible);
	}

	private void Cancel_Click(object sender, RoutedEventArgs e)
	{
		_cts?.Cancel();
	}

	private void Progress(int seen)
	{
		((DispatcherObject)this).Dispatcher.InvokeAsync<string>((Func<string>)(() => StatusText.Text = $"Analisi in corso… {seen:N0} file esaminati"));
	}

	private async void FindLarge_Click(object sender, RoutedEventArgs e)
	{
		string root = FolderBox.Text;
		if (!Directory.Exists(root))
		{
			return;
		}
		long min = MinBytes();
		_large.Clear();
		_dups.Clear();
		SetBusy(busy: true);
		StatusText.Text = "Analisi in corso…";
		_cts = new CancellationTokenSource();
		CancellationToken token = _cts.Token;
		try
		{
			List<FileItem> list = await Task.Run(() => FileScanner.FindLarge(root, min, 200, token, Progress));
			foreach (FileItem item in list)
			{
				_large.Add(item);
			}
			StatusText.Text = ((list.Count == 0) ? ("Nessun file più grande di " + Fmt.Bytes(min) + " in questa cartella.") : ($"Trovati {list.Count} file grandi per un totale di {Fmt.Bytes(list.Sum((FileItem f) => f.Size))}" + (token.IsCancellationRequested ? " (ricerca interrotta)." : ".")));
		}
		catch (Exception ex)
		{
			StatusText.Text = "Ricerca non riuscita: " + ex.Message;
		}
		SetBusy(busy: false);
	}

	private async void FindDuplicates_Click(object sender, RoutedEventArgs e)
	{
		string root = FolderBox.Text;
		if (!Directory.Exists(root))
		{
			return;
		}
		_large.Clear();
		_dups.Clear();
		SetBusy(busy: true);
		StatusText.Text = "Ricerca dei duplicati in corso (può richiedere alcuni minuti)…";
		_cts = new CancellationTokenSource();
		CancellationToken token = _cts.Token;
		try
		{
			List<DupGroup> list = await Task.Run(() => FileScanner.FindDuplicates(root, 1048576L, token, Progress));
			foreach (DupGroup item in list)
			{
				_dups.Add(item);
			}
			long bytes = list.Sum((DupGroup g) => g.FileSize * Math.Max(0, g.Files.Count - 1));
			StatusText.Text = ((list.Count == 0) ? "Nessun duplicato (sopra 1 MB) in questa cartella." : ($"Trovati {list.Count} gruppi di file identici: puoi recuperare fino a {Fmt.Bytes(bytes)}. " + "Tieni una copia per gruppo e sposta le altre nel Cestino."));
		}
		catch (Exception ex)
		{
			StatusText.Text = "Ricerca non riuscita: " + ex.Message;
		}
		SetBusy(busy: false);
	}

	private void Reveal_Click(object sender, RoutedEventArgs e)
	{
		if (!(sender is Button { DataContext: FileItem dataContext }))
		{
			return;
		}
		try
		{
			Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + dataContext.FullPath + "\"")
			{
				UseShellExecute = true
			});
		}
		catch
		{
		}
	}

	private void Delete_Click(object sender, RoutedEventArgs e)
	{
		if (!(sender is Button { DataContext: FileItem dataContext }) || MessageBox.Show($"Spostare nel Cestino questo file?\n\n{dataContext.FullPath}\n({dataContext.SizeText})", "Sposta nel Cestino", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		try
		{
			FileScanner.SendToRecycleBin(dataContext.FullPath);
			History.Add("Archiviazione", $"Spostato nel Cestino: {dataContext.FullPath} ({dataContext.SizeText})");
			_large.Remove(dataContext);
			if (dataContext.Group != null)
			{
				dataContext.Group.Files.Remove(dataContext);
				if (dataContext.Group.Files.Count < 2)
				{
					_dups.Remove(dataContext.Group);
				}
			}
			LoadDrives();
		}
		catch (Exception ex)
		{
			MessageBox.Show("Non è stato possibile spostare il file:\n\n" + ex.Message, "Archiviazione", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}
}
