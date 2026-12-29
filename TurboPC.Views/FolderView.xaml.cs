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
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Scheda «Spazio e cartelle»: dischi, file grandi, duplicati, sottocartelle e riordino, con una sola scansione.</summary>
public partial class FolderView : UserControl, IPage
{
	private readonly ObservableCollection<FileItem> _large = new ObservableCollection<FileItem>();

	private readonly ObservableCollection<DupGroup> _dups = new ObservableCollection<DupGroup>();

	private CancellationTokenSource? _cts;

	private bool _busy;

	private FolderReport? _report;

	public FolderView()
	{
		InitializeComponent();
		LargeList.ItemsSource = _large;
		DupList.ItemsSource = _dups;
		FolderBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
	}

	public void OnShown()
	{
		LoadDrives();
		UndoBtn.Visibility = (FolderAnalyzer.CanUndo && !_busy) ? Visibility.Visible : Visibility.Collapsed;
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
						Root = driveInfo.RootDirectory.FullName,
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

	private void Drive_Click(object sender, RoutedEventArgs e)
	{
		if (!_busy && sender is Button { DataContext: DriveItem d })
		{
			FolderBox.Text = d.Root;
			_ = AnalyzeAsync();
		}
	}

	private long MinBytes() => Min50.IsChecked == true ? 50L << 20 : Min100.IsChecked == true ? 100L << 20 : Min500.IsChecked == true ? 500L << 20 : Min1000.IsChecked == true ? 1L << 30 : 0;

	/// <summary>La soglia filtra i file già trovati: non serve un'altra scansione.</summary>
	private void MinSize_Changed(object sender, RoutedEventArgs e) => ShowLargest();

	private void ShowLargest()
	{
		if (_report == null)
		{
			return;
		}
		long min = MinBytes();
		List<FileItem> all = FolderAnalyzer.LargestOver(_report, min);
		_large.Clear();
		// Senza soglia bastano i primi 25: gli altri si vedono scegliendo una dimensione.
		foreach (FileItem f in min > 0 ? all : all.Take(25))
		{
			_large.Add(f);
		}
		LargeInfo.Text = all.Count == 0
			? "Nessun file" + (min > 0 ? " da " + Fmt.Bytes(min) + " in su." : ".")
			: min == 0 ? "I " + _large.Count + " file più grandi." : all.Count + (all.Count == 1 ? " file" : " file") + " da " + Fmt.Bytes(min) + " in su, " + Fmt.Bytes(all.Sum((FileItem f) => f.Size)) + " in tutto" + (all.Count >= FolderAnalyzer.MaxLargest ? " (solo i primi " + FolderAnalyzer.MaxLargest + ")." : ".");
	}

	private void Browse_Click(object sender, RoutedEventArgs e)
	{
		OpenFolderDialog dlg = new OpenFolderDialog
		{
			Title = "Scegli la cartella da analizzare",
			InitialDirectory = FolderBox.Text
		};
		if (dlg.ShowDialog() == true)
		{
			FolderBox.Text = dlg.FolderName;
			_ = AnalyzeAsync();
		}
	}

	private void Quick_Click(object sender, RoutedEventArgs e)
	{
		if (_busy || !(sender is Button { Tag: string tag }))
		{
			return;
		}
		string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		FolderBox.Text = tag switch
		{
			"Documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
			"Desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
			"Pictures" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
			"Profile" => profile,
			"Videos" => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
			_ => Path.Combine(profile, "Downloads"),
		};
		_ = AnalyzeAsync();
	}

	private void DrillDown_Click(object sender, RoutedEventArgs e)
	{
		if (!_busy && sender is Button { DataContext: FolderStat fs })
		{
			FolderBox.Text = fs.FullPath;
			_ = AnalyzeAsync();
		}
	}

	private void Analyze_Click(object sender, RoutedEventArgs e)
	{
		_ = AnalyzeAsync();
	}

	private void Cancel_Click(object sender, RoutedEventArgs e)
	{
		_cts?.Cancel();
	}

	private void SetBusy(bool busy)
	{
		_busy = busy;
		AnalyzeBtn.IsEnabled = !busy;
		CancelBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
		Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
		UndoBtn.Visibility = (!busy && FolderAnalyzer.CanUndo) ? Visibility.Visible : Visibility.Collapsed;
		SuggestionList.IsEnabled = !busy;
	}

	private async Task AnalyzeAsync()
	{
		string root = FolderBox.Text;
		if (_busy)
		{
			return;
		}
		if (!Directory.Exists(root))
		{
			StatusText.Text = "La cartella scelta non esiste.";
			return;
		}
		SetBusy(busy: true);
		StatusText.Text = "Analisi in corso…";
		_cts = new CancellationTokenSource();
		CancellationToken token = _cts.Token;
		bool duplicates = DupCheck.IsChecked == true;
		try
		{
			FolderReport r = await Task.Run(() => FolderAnalyzer.Analyze(root, token, (string msg) => Dispatcher.InvokeAsync(() => StatusText.Text = msg), duplicates));
			Show(r);
			StatusText.Text = $"Analizzati {r.FileCount:N0} file in {r.Root}" + (r.Cancelled ? " (analisi interrotta: risultati parziali)." : ".");
		}
		catch (Exception ex)
		{
			StatusText.Text = "Analisi non riuscita: " + ex.Message;
		}
		SetBusy(busy: false);
	}

	private void Show(FolderReport r)
	{
		Results.Visibility = Visibility.Visible;
		TotalText.Text = Fmt.Bytes(r.TotalBytes);
		FilesText.Text = r.FileCount.ToString("N0");
		DupText.Text = r.Duplicates.Count > 0 ? Fmt.Bytes(r.DuplicateWaste) : r.DuplicatesSearched ? "0 B" : "Non cercati";
		FoldersText.Text = r.FolderCount.ToString("N0");
		SuggestionList.ItemsSource = r.Suggestions;
		CategoryList.ItemsSource = r.Categories;
		FolderList.ItemsSource = r.Subfolders;
		NoSubText.Visibility = (r.Subfolders.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
		_report = r;
		ShowLargest();
		_dups.Clear();
		foreach (DupGroup g in r.Duplicates)
		{
			_dups.Add(g);
		}
		DupHeader.Text = (r.Duplicates.Count == 0) ? (r.DuplicatesSearched ? "Duplicati: nessuno trovato (file sopra 100 KB)" : "Duplicati: non cercati in questa analisi") : $"Duplicati ({r.Duplicates.Count:N0} gruppi)";
		DupHint.Visibility = (r.Duplicates.Count == 0) ? Visibility.Collapsed : Visibility.Visible;
	}

	private async void Suggestion_Click(object sender, RoutedEventArgs e)
	{
		if (_busy || !(sender is Button { DataContext: Suggestion s }))
		{
			return;
		}
		string question;
		Func<(int Ok, int Failed)> work;
		string done;
		switch (s.Kind)
		{
		case SuggestionKind.TrashDuplicates:
		case SuggestionKind.TrashFiles:
		{
			var paths = s.Paths.Where(File.Exists).ToList();
			if (paths.Count == 0)
			{
				return;
			}
			question = $"Spostare nel Cestino {paths.Count:N0} file ({Fmt.Bytes(s.Bytes)})?\n\n" + Preview(paths.Select(Path.GetFileName)!, paths.Count) + "\n\nPotrai recuperarli dal Cestino.";
			work = () => FolderAnalyzer.TrashAll(paths);
			done = "spostati nel Cestino";
			break;
		}
		case SuggestionKind.DeleteEmptyFolders:
			question = $"Eliminare {s.Paths.Count:N0} cartelle vuote?\n\n" + Preview(s.Paths.Select((string p) => Path.GetRelativePath(FolderBox.Text, p)), s.Paths.Count);
			work = () => FolderAnalyzer.DeleteEmptyFolders(s.Paths);
			done = "cartelle vuote eliminate";
			break;
		case SuggestionKind.OrganizeByType:
		{
			var plan = s.Moves.GroupBy(m => Path.GetFileName(m.TargetDir)).Select(g => $"• {g.Key}\\  ←  {g.Count():N0} file");
			question = "Spostare i file nelle sottocartelle?\n\n" + string.Join("\n", plan) + "\n\nNessun file viene eliminato. Potrai annullare con «Annulla l'ultima riorganizzazione».";
			work = () => FolderAnalyzer.Organize(s.Moves);
			done = "file riorganizzati";
			break;
		}
		default:
			return;
		}
		if (MessageBox.Show(question, s.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		SetBusy(busy: true);
		StatusText.Text = "Operazione in corso…";
		var (ok, failed) = await Task.Run(work);
		History.Add("Spazio e cartelle", $"{s.Title}: {ok:N0} {done} in {FolderBox.Text}");
		SetBusy(busy: false);
		await AnalyzeAsync();
		StatusText.Text = $"Fatto: {ok:N0} {done}" + ((failed > 0) ? $", {failed:N0} non riusciti (file in uso o protetti)." : ".") + " " + StatusText.Text;
	}

	private static string Preview(System.Collections.Generic.IEnumerable<string> names, int count)
	{
		string text = "• " + string.Join("\n• ", names.Take(8));
		if (count > 8)
		{
			text += $"\n… e altri {count - 8:N0}";
		}
		return text;
	}

	private async void Undo_Click(object sender, RoutedEventArgs e)
	{
		if (_busy || MessageBox.Show("Riportare i file nella posizione in cui si trovavano prima dell'ultima riorganizzazione?", "Annulla riorganizzazione", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		SetBusy(busy: true);
		var (ok, failed) = await Task.Run(FolderAnalyzer.UndoOrganize);
		History.Add("Spazio e cartelle", $"Annullata la riorganizzazione: {ok:N0} file riportati al loro posto");
		SetBusy(busy: false);
		if (Results.Visibility == Visibility.Visible)
		{
			await AnalyzeAsync();
		}
		StatusText.Text = $"Riorganizzazione annullata: {ok:N0} file riportati al loro posto" + ((failed > 0) ? $", {failed:N0} non trovati o già spostati." : ".");
	}

	private void Reveal_Click(object sender, RoutedEventArgs e)
	{
		if (sender is Button { DataContext: FileItem f })
		{
			try
			{
				Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + f.FullPath + "\"") { UseShellExecute = true });
			}
			catch
			{
			}
		}
	}

	private void Delete_Click(object sender, RoutedEventArgs e)
	{
		if (!(sender is Button { DataContext: FileItem f }) || MessageBox.Show($"Spostare nel Cestino questo file?\n\n{f.FullPath}\n({f.SizeText})", "Sposta nel Cestino", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		try
		{
			FileScanner.SendToRecycleBin(f.FullPath);
			History.Add("Spazio e cartelle", $"Spostato nel Cestino: {f.FullPath} ({f.SizeText})");
			_report?.Largest.RemoveAll((FileItem x) => string.Equals(x.FullPath, f.FullPath, StringComparison.OrdinalIgnoreCase));
			ShowLargest();
			LoadDrives();
			foreach (DupGroup g in _dups.ToList())
			{
				FileItem? item = g.Files.FirstOrDefault((FileItem x) => string.Equals(x.FullPath, f.FullPath, StringComparison.OrdinalIgnoreCase));
				if (item != null)
				{
					g.Files.Remove(item);
					if (g.Files.Count < 2)
					{
						_dups.Remove(g);
					}
				}
			}
		}
		catch (Exception ex)
		{
			MessageBox.Show("Non è stato possibile spostare il file:\n\n" + ex.Message, "Spazio e cartelle", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}
}
