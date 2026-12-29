using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using TurboPC.Core;
using ExportFile = TurboPC.Core.BenchExportFile;
using Metric = TurboPC.Core.BenchMetric;
using Saved = TurboPC.Core.BenchSaved;

namespace TurboPC.Views;

/// <summary>Scheda «Prove»: avvia i test di TurboPC (una volta o in serie), tiene gli ultimi risultati e il punteggio, confronta con altri PC.</summary>
public partial class BenchmarkView : UserControl, IPage
{
	private const string PageTitle = "Benchmark Lab";

	public class CompareRow
	{
		public string Label { get; init; } = "";

		public string Mine { get; init; } = "";

		public string Other { get; init; } = "";

		public string Diff { get; init; } = "";

		public Brush DiffBrush { get; init; } = Palette.Accent;
	}

	// Chiavi con il numero del metodo di misura: i risultati dei test vecchi non vengono mescolati.
	private const string CpuKey = BenchMetrics.CpuKey;
	private const string RamKey = BenchMetrics.RamKey;
	private const string GpuKey = BenchMetrics.GpuKey;

	private static readonly Metric[] Metrics = BenchMetrics.All;

	private CancellationTokenSource? _cts;

	private bool _busy;

	private bool _shown;

	private BenchStore? _store;

	private BenchStore Store => _store ??= new BenchStore();

	private Dictionary<string, Saved> _saved => Store.Saved;

	private static string AppVersion => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "";

	public BenchmarkView()
	{
		InitializeComponent();
		RepeatPick.ItemsSource = new[] { 1, 3, 5 };
		RepeatPick.SelectedItem = 1;
		UpdateChoice();
	}

	public async void OnShown()
	{
		if (_shown)
		{
			return;
		}
		_shown = true;
		try
		{
			_ = Store;
		}
		catch (Exception ex)
		{
			_shown = false;
			StatusLine.Text = "I risultati salvati non si possono leggere adesso: " + ex.Message;
			StatusLine.Visibility = Visibility.Visible;
			return;
		}
		ShowSaved(CpuKey, CpuResult);
		ShowSaved(RamKey, RamResult);
		ShowSaved(GpuKey, GpuResult);
		UpdateScore();
		try
		{
			HardwareSpecs h = await HardwareInfo.LoadAsync();
			CpuName.Text = "Processore: " + h.CpuShortName;
			List<string> letters = h.Disks.SelectMany((DiskInfo d) => d.Volumes).Where((VolumeInfo v) => v.Size > 0).Select((VolumeInfo v) => v.Letter + ":").ToList();
			string sys = SystemInfo.SystemDrive.TrimEnd('\\');
			DiskCombo.ItemsSource = letters;
			DiskCombo.SelectedItem = letters.FirstOrDefault((string l) => l.Equals(sys, StringComparison.OrdinalIgnoreCase)) ?? letters.FirstOrDefault();
		}
		catch
		{
		}
		DiskCombo.SelectionChanged += (object _, SelectionChangedEventArgs _) => ShowDisk();
		ShowDisk();
	}

	private void ShowDisk()
	{
		ShowSaved(DiskKey, DiskResult);
		DiskCheck.Content = DiskCombo.SelectedItem is string d ? "Disco (" + d + ")" : "Disco";
	}

	private string DiskKey => BenchMetrics.DiskPrefix + ((DiskCombo.SelectedItem as string) ?? "").TrimEnd(':');

	private void ShowSaved(string key, TextBlock target)
	{
		if (_saved.TryGetValue(key, out var s))
		{
			target.Text = s.Text + "\n\nUltimo test: " + s.Date.ToString("dd/MM/yyyy HH:mm");
		}
		else
		{
			target.Text = "Non ancora eseguito.";
		}
	}

	private void OpenLab_Click(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.Navigate("results");

	private void SetBusy(bool busy)
	{
		_busy = busy;
		BusyPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
		CancelBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
		AllBtn.IsEnabled = !busy;
		CpuBtn.IsEnabled = !busy;
		RamBtn.IsEnabled = !busy;
		GpuBtn.IsEnabled = !busy;
		DiskBtn.IsEnabled = !busy;
		DiskCombo.IsEnabled = !busy;
		ChoicePanel.IsEnabled = !busy;
		ExportBtn.IsEnabled = !busy;
		CompareBtn.IsEnabled = !busy;
		CopyBtn.IsEnabled = !busy;
		if (!busy)
		{
			UpdateChoice();
		}
	}

	private void Choice_Changed(object sender, RoutedEventArgs e) => UpdateChoice();

	private void UpdateChoice()
	{
		// Mentre la pagina si costruisce le caselle arrivano una alla volta.
		if (DiskCheck == null || AllBtn == null)
		{
			return;
		}
		int n = new[] { CpuCheck, RamCheck, GpuCheck, DiskCheck }.Count((CheckBox c) => c.IsChecked == true);
		AllBtn.Content = n == 4 ? "Avvia tutti i test" : "Avvia i test scelti";
		AllBtn.IsEnabled = n > 0 && !_busy;
	}

	private void Progress(string msg)
	{
		Dispatcher.InvokeAsync(() => StatusText.Text = msg);
	}

	/// <summary>Esegue i test scelti, una volta o in serie. Ogni prova finita entra negli ultimi risultati e nello storico del Lab.</summary>
	private async Task RunAsync(params string[] keys)
	{
		if (_busy || keys.Length == 0)
		{
			return;
		}
		SetBusy(busy: true);
		LabNote.Visibility = Visibility.Collapsed;
		DoneText.Visibility = Visibility.Collapsed;
		_cts = new CancellationTokenSource();
		try
		{
			_ = Store;
			Progress("Preparazione…");
			try
			{
				// Il nome del processore si legge prima: durante le prove non deve girare altro.
				await HardwareInfo.LoadAsync();
			}
			catch
			{
			}
			int repeats = RepeatPick.SelectedItem is int n ? n : 1;
			var runner = new LabRunner { OnResult = ShowResult };
			List<LabRun> done = await runner.RunAsync(keys.Select((string k) => (k, LabRunner.Body(k))).ToList(), repeats, LabelBox.Text.Trim(), Progress, _cts.Token);
			foreach (LabSeries s in LabSeries.Group(done))
			{
				History.Add(PageTitle, s.Last.TestName + ": " + s.MetricsText + (s.Runs.Count > 1 ? " (mediana di " + s.Runs.Count + " prove)" : ""));
			}
			if (runner.SaveError != null)
			{
				Warn("Una o più prove non sono entrate nello storico: " + runner.SaveError);
			}
			DoneText.Text = (_cts.IsCancellationRequested ? "Annullato: la prova interrotta è stata scartata. " : "") + (done.Count == 1 ? "1 prova salvata nello storico." : done.Count + " prove salvate nello storico.");
			DoneText.Visibility = Visibility.Visible;
		}
		catch (Exception ex)
		{
			MessageBox.Show("Il test non è riuscito:\n\n" + ex.Message, PageTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
		finally
		{
			_cts.Dispose();
			_cts = null;
			SetBusy(busy: false);
		}
	}

	private void ShowResult(string key, LabTestResult r, BenchConditions conditions)
	{
		ConditionsText.Text = conditions.Warnings.Count > 0 ? "⚠ " + string.Join("\n⚠ ", conditions.Warnings) : "";
		ConditionsText.Visibility = conditions.Warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		r = r with { Text = r.Text + BenchText.Conditions(conditions) };
		TextBlock target = key switch { CpuKey => CpuResult, RamKey => RamResult, GpuKey => GpuResult, _ => DiskResult };
		target.Text = r.Text + Store.CompareWithLast(key, r);
		try
		{
			Store.Record(key, r, conditions);
		}
		catch (Exception ex)
		{
			Warn("L'ultimo risultato non è stato salvato: " + ex.Message);
		}
		UpdateScore();
	}

	private void Warn(string text)
	{
		LabNote.Text = text;
		LabNote.Visibility = Visibility.Visible;
	}

	// ---------------- Esporta / confronta ----------------

	private async Task<Dictionary<string, string>> PcInfoAsync()
	{
		Dictionary<string, string> pc = new Dictionary<string, string>
		{
			["Nome"] = Environment.MachineName,
			["Windows"] = SystemInfo.OsName
		};
		try
		{
			HardwareSpecs h = await HardwareInfo.LoadAsync();
			pc["Processore"] = h.CpuShortName + ((h.Cores > 0) ? $" ({h.Cores} core, {h.Threads} thread)" : "");
			pc["RAM"] = h.RamSpec.Replace("\n", " • ");
			DiskInfo? sys = h.Disks.FirstOrDefault((DiskInfo d) => d.IsSystem);
			if (sys != null)
			{
				pc["Disco di Windows"] = sys.Name + " (" + sys.Kind + ")";
			}
		}
		catch
		{
		}
		try
		{
			pc["Schede video"] = string.Join(", ", GpuMonitor.Adapters.Select((GpuAdapter a) => a.Name.Replace("(TM)", "").Replace("(R)", "")));
		}
		catch
		{
		}
		string plan = await Task.Run(Benchmark.ActivePowerPlan);
		if (plan.Length > 0)
		{
			pc["Piano energetico"] = plan;
		}
		return pc;
	}

	private static string Fmt(Metric m, double v)
	{
		return v.ToString(m.Format, CultureInfo.CurrentCulture) + " " + m.Unit;
	}

	private async Task<string> SummaryTextAsync()
	{
		StringBuilder sb = new StringBuilder();
		sb.AppendLine($"TurboPC {AppVersion} — risultati benchmark (metodo {Benchmark.MethodVersion})");
		foreach (KeyValuePair<string, string> kv in await PcInfoAsync())
		{
			sb.AppendLine(kv.Key + ": " + kv.Value);
		}
		sb.AppendLine();
		BenchScoreResult? score = BenchScore.Compute(_saved);
		if (score != null)
		{
			sb.AppendLine("Punteggio complessivo: " + score.Score.ToString("N0", CultureInfo.CurrentCulture) + " (riferimento 1000)" + ((score.Missing.Count > 0) ? (" — parziale, mancano: " + string.Join(", ", score.Missing)) : ""));
		}
		foreach (Metric m in Metrics)
		{
			if (_saved.TryGetValue(m.Key, out var s) && s.Metrics.TryGetValue(m.Name, out double v))
			{
				sb.AppendLine($"{m.Label}: {Fmt(m, v)}  (test del {s.Date:dd/MM/yyyy}, ±{s.Spread:0.0}%)");
			}
		}
		return sb.ToString();
	}

	private bool HasResults => Metrics.Any((Metric m) => _saved.TryGetValue(m.Key, out var s) && s.Metrics.ContainsKey(m.Name));

	private async void Export_Click(object sender, RoutedEventArgs e)
	{
		if (!HasResults)
		{
			MessageBox.Show("Esegui prima almeno un test (meglio «Avvia tutti i test»).", PageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}
		SaveFileDialog dlg = new SaveFileDialog
		{
			Title = "Esporta i risultati del benchmark",
			Filter = "Risultati TurboPC (*.json)|*.json",
			FileName = $"Benchmark {Environment.MachineName} {DateTime.Now:yyyy-MM-dd}.json",
			InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
		};
		if (dlg.ShowDialog() != true)
		{
			return;
		}
		ExportFile file = new ExportFile
		{
			Version = AppVersion,
			Method = Benchmark.MethodVersion,
			Date = DateTime.Now,
			Pc = await PcInfoAsync(),
			Results = Metrics.Select((Metric m) => m.Key).Distinct().Where(_saved.ContainsKey).ToDictionary((string k) => k, (string k) => _saved[k])
		};
		try
		{
			File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
			StatusLine.Text = "Risultati salvati in " + dlg.FileName + ". Apri TurboPC sull'altro PC e usa «Confronta con un altro PC…».";
			StatusLine.Visibility = Visibility.Visible;
		}
		catch (Exception ex)
		{
			MessageBox.Show("Salvataggio non riuscito:\n\n" + ex.Message, PageTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private async void Copy_Click(object sender, RoutedEventArgs e)
	{
		if (!HasResults)
		{
			MessageBox.Show("Esegui prima almeno un test.", PageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
			return;
		}
		try
		{
			Clipboard.SetText(await SummaryTextAsync());
			StatusLine.Text = "Risultati copiati: puoi incollarli in un messaggio o in un documento.";
			StatusLine.Visibility = Visibility.Visible;
		}
		catch (Exception ex)
		{
			MessageBox.Show("Copia non riuscita:\n\n" + ex.Message, PageTitle, MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private async void Compare_Click(object sender, RoutedEventArgs e)
	{
		OpenFileDialog dlg = new OpenFileDialog
		{
			Title = "Scegli i risultati degli altri PC (puoi sceglierne più di uno)",
			Filter = "Risultati TurboPC (*.json)|*.json",
			Multiselect = true,
			InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
		};
		if (dlg.ShowDialog() != true)
		{
			return;
		}
		List<ExportFile> others = new List<ExportFile>();
		List<string> rejected = new List<string>();
		foreach (string path in dlg.FileNames)
		{
			ExportFile? other;
			try
			{
				other = JsonSerializer.Deserialize<ExportFile>(File.ReadAllText(path));
			}
			catch
			{
				other = null;
			}
			if (other == null || other.App != "TurboPC")
			{
				rejected.Add(Path.GetFileName(path) + ": non contiene risultati di TurboPC");
			}
			else if (other.Method != Benchmark.MethodVersion)
			{
				rejected.Add(Path.GetFileName(path) + $": misurato con un'altra versione dei test (TurboPC {other.Version}), non confrontabile. Aggiorna TurboPC su quel PC e ripeti i test");
			}
			else
			{
				others.Add(other);
			}
		}
		if (rejected.Count > 0)
		{
			MessageBox.Show("Alcuni file sono stati esclusi:\n\n" + string.Join("\n\n", rejected), PageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
		}
		if (others.Count > 0)
		{
			await ShowComparisonAsync(others);
		}
	}

	private class Column
	{
		public string Title { get; init; } = "";

		public string Sub { get; init; } = "";

		public string Description { get; init; } = "";

		public Dictionary<string, Saved> Results { get; init; } = new Dictionary<string, Saved>();
	}

	private TextBlock Cell(string text, int row, int col, bool right = true, Brush? brush = null, bool bold = false, double size = 13)
	{
		TextBlock t = new TextBlock
		{
			Text = text,
			FontSize = size,
			Margin = new Thickness(col == 0 ? 0 : 10, 5, 0, 0),
			HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
			TextWrapping = TextWrapping.Wrap,
			FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
		};
		if (brush != null)
		{
			t.Foreground = brush;
		}
		Grid.SetRow(t, row);
		Grid.SetColumn(t, col);
		return t;
	}

	// Tabella: una colonna per PC (questo PC per primo). Il migliore di ogni riga è in verde.
	private async Task ShowComparisonAsync(List<ExportFile> others)
	{
		Dictionary<string, string> me = await PcInfoAsync();
		List<Column> cols = new List<Column>
		{
			new Column
			{
				Title = "Questo PC",
				Sub = me.TryGetValue("Nome", out string? n) ? n : "",
				Description = "Questo PC: " + Describe(me),
				Results = _saved
			}
		};
		foreach (ExportFile o in others)
		{
			cols.Add(new Column
			{
				Title = o.Pc.TryGetValue("Nome", out string? on) ? on : "Altro PC",
				Sub = $"test del {o.Date:dd/MM/yyyy}",
				Description = Describe(o.Pc) + $"\nTest del {o.Date:dd/MM/yyyy}, TurboPC {o.Version}",
				Results = o.Results
			});
		}
		bool pair = cols.Count == 2;
		Brush sub = Palette.Sub;
		Grid g = new Grid();
		g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
		foreach (Column _ in cols)
		{
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		}
		if (pair)
		{
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
		}
		int row = 0;
		g.RowDefinitions.Add(new RowDefinition());
		g.Children.Add(Cell("Test", row, 0, right: false, brush: sub, size: 12));
		for (int c = 0; c < cols.Count; c++)
		{
			g.Children.Add(Cell(cols[c].Title + "\n" + cols[c].Sub, row, c + 1, brush: sub, size: 12));
		}
		if (pair)
		{
			g.Children.Add(Cell("Più veloce", row, cols.Count + 1, brush: sub, size: 12));
		}

		void AddRow(string label, List<double?> values, Func<double, string> fmt, bool higherBetter, List<double> spreads, bool bold)
		{
			row++;
			g.RowDefinitions.Add(new RowDefinition());
			g.Children.Add(Cell(label, row, 0, right: false, bold: bold));
			List<double> present = values.Where((double? v) => v > 0).Select((double? v) => v!.Value).ToList();
			double? best = (present.Count > 1) ? (higherBetter ? present.Max() : present.Min()) : null;
			for (int c = 0; c < values.Count; c++)
			{
				double? v = values[c];
				bool isBest = best.HasValue && v == best;
				g.Children.Add(Cell((v > 0) ? fmt(v!.Value) : "—", row, c + 1, brush: isBest ? Palette.Ok : null, bold: isBest || bold));
			}
			if (pair && values[0] > 0 && values[1] > 0)
			{
				double ratio = higherBetter ? (values[0]!.Value / values[1]!.Value) : (values[1]!.Value / values[0]!.Value);
				double pct = (ratio - 1) * 100;
				double noise = Math.Max(3, spreads.Sum() * 1.5);
				if (Math.Abs(pct) < noise)
				{
					g.Children.Add(Cell("uguale", row, 3, brush: sub, bold: true));
				}
				else
				{
					g.Children.Add(Cell(pct > 0 ? $"+{pct:0}% questo PC" : $"+{-pct:0}% {cols[1].Title}", row, 3, brush: pct > 0 ? Palette.Ok : Palette.Warn, bold: true));
				}
			}
		}

		// Punteggio calcolato solo sui test che tutti i PC hanno fatto, così il confronto è equo.
		HashSet<string> shared = BenchScore.Present(cols[0].Results);
		foreach (Column c in cols.Skip(1))
		{
			shared.IntersectWith(BenchScore.Present(c.Results));
		}
		List<BenchScoreResult?> scores = cols.Select((Column c) => BenchScore.Compute(c.Results)).ToList();
		if (shared.Count > 0)
		{
			List<BenchScoreResult?> sharedScores = cols.Select((Column c) => BenchScore.Compute(c.Results, shared)).ToList();
			bool partialShared = sharedScores.Any((BenchScoreResult? s) => s != null && s.Missing.Count > 0);
			AddRow(partialShared ? "Punteggio complessivo (solo test in comune)" : "Punteggio complessivo", sharedScores.Select((BenchScoreResult? s) => s?.Score).ToList(), (double v) => v.ToString("N0", CultureInfo.CurrentCulture), true, new List<double> { 1, 1 }, bold: true);
		}
		foreach (Metric m in Metrics)
		{
			List<double?> values = cols.Select((Column c) => (c.Results.TryGetValue(m.Key, out var s) && s.Metrics.TryGetValue(m.Name, out double v)) ? v : (double?)null).ToList();
			if (values.All((double? v) => v == null))
			{
				continue;
			}
			List<double> spreads = cols.Take(2).Select((Column c) => c.Results.TryGetValue(m.Key, out var s) ? s.Spread : 0).ToList();
			AddRow(m.Label, values, (double v) => Fmt(m, v), m.HigherBetter, spreads, bold: false);
		}
		CompareHost.Content = g;

		CompareDescriptions.Children.Clear();
		foreach (Column c in cols)
		{
			CompareDescriptions.Children.Add(new TextBlock
			{
				Text = c.Description,
				Foreground = sub,
				TextWrapping = TextWrapping.Wrap,
				LineHeight = 19,
				Width = 280,
				Margin = new Thickness(0, 0, 16, 10)
			});
		}
		List<string> partial = cols.Zip(scores, (Column c, BenchScoreResult? s) => (c, s)).Where(((Column c, BenchScoreResult? s) x) => x.s != null && x.s.Missing.Count > 0).Select(((Column c, BenchScoreResult? s) x) => x.c.Title + " (mancano: " + string.Join(", ", x.s!.Missing) + ")").ToList();
		List<string> warned = cols.Where((Column c) => Metrics.Select((Metric m) => m.Key).Distinct().Any((string k) => c.Results.TryGetValue(k, out var x) && x.Warnings.Count > 0)).Select((Column c) => c.Title).ToList();
		List<string> notes = new List<string>();
		if (warned.Count > 0)
		{
			notes.Add("⚠ Test fatti in condizioni non ideali (programmi aperti, batteria o risparmio energetico) su: " + string.Join(", ", warned) + ". Ripetili per un confronto corretto.");
		}
		if (partial.Count > 0)
		{
			notes.Add("⚠ Punteggio complessivo parziale per: " + string.Join("; ", partial) + ". Fai «Avvia tutti i test» per un punteggio completo.");
		}
		CompareNote.Text = string.Join("\n", notes);
		CompareNote.Visibility = (notes.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
		CompareCard.Visibility = Visibility.Visible;
		CompareCard.BringIntoView();
	}

	private static string Describe(Dictionary<string, string> pc)
	{
		string Get(string k) => pc.TryGetValue(k, out string? v) ? v : "";
		return string.Join("\n", new string[]
		{
			Get("Nome"),
			Get("Processore"),
			Get("RAM"),
			Get("Schede video"),
			Get("Disco di Windows"),
			(Get("Piano energetico").Length > 0) ? ("piano energetico: " + Get("Piano energetico")) : ""
		}.Where((string s) => s.Length > 0));
	}

	private void CloseCompare_Click(object sender, RoutedEventArgs e)
	{
		CompareCard.Visibility = Visibility.Collapsed;
	}

	// ---------------- Pulsanti ----------------

	private async void Cpu_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync(CpuKey);
	}

	private async void Ram_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync(RamKey);
	}

	private async void Gpu_Click(object sender, RoutedEventArgs e)
	{
		await RunAsync(GpuKey);
	}

	private async void Disk_Click(object sender, RoutedEventArgs e)
	{
		if (DiskCombo.SelectedItem != null)
		{
			await RunAsync(DiskKey);
		}
	}

	private async void All_Click(object sender, RoutedEventArgs e)
	{
		var keys = new List<string>();
		if (CpuCheck.IsChecked == true)
		{
			keys.Add(CpuKey);
		}
		if (RamCheck.IsChecked == true)
		{
			keys.Add(RamKey);
		}
		if (GpuCheck.IsChecked == true)
		{
			keys.Add(GpuKey);
		}
		if (DiskCheck.IsChecked == true && DiskCombo.SelectedItem != null)
		{
			keys.Add(DiskKey);
		}
		await RunAsync(keys.ToArray());
	}

	private void Cancel_Click(object sender, RoutedEventArgs e)
	{
		_cts?.Cancel();
		StatusText.Text = "Annullamento…";
	}

	// ---------------- Punteggio ----------------

	private void UpdateScore()
	{
		BenchScoreResult? s = BenchScore.Compute(_saved);
		if (s == null)
		{
			ScoreValue.Text = "—";
			ScoreNote.Text = "Fai «Avvia tutti i test» per ottenere il punteggio complessivo di questo PC.";
			return;
		}
		ScoreValue.Text = s.Score.ToString("N0", CultureInfo.CurrentCulture);
		ScoreNote.Text = (s.Missing.Count > 0) ? ("Parziale: mancano " + string.Join(", ", s.Missing) + ". Fai «Avvia tutti i test» per il punteggio completo.") : "Media pesata di tutti i test: processore 30%, scheda video 30%, dischi 25%, RAM 15%.";
	}
}
