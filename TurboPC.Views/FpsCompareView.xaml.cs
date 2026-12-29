using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TurboPC.Core;

namespace TurboPC.Views;

public sealed record MetricRow(string Name, string Before, string After, string Change, Brush ChangeBrush);

public sealed record SavedRow(string Title, string Detail);

/// <summary>
/// Scheda «FPS dei giochi»: TurboPC registra il gioco con PresentMon (scaricato dall'utente, avviato solo con «Registra»),
/// poi confronta da solo «prima» e «dopo». Si possono ancora usare file CSV registrati a mano.
/// </summary>
public partial class FpsCompareView : UserControl, IPage
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private const int RecordSeconds = 60;

	private readonly ComparisonStore _store = new ComparisonStore();

	private readonly PresentMonRecorder _recorder = new PresentMonRecorder(new ProcessRunner());

	private bool _systemRead;

	private PresentMonExe? _pm;

	private CancellationTokenSource? _recording;

	private DispatcherTimer? _countdown;

	/// <summary>Le due registrazioni dell'ultimo confronto salvato: se non cambiano, il salvataggio aggiorna quello invece di aggiungerne uno.</summary>
	private (FrameCapture? Before, FrameCapture? After) _savedPair;

	/// <summary>Le registrazioni di questa sessione già nello storico: se si correggono risoluzione o preset si aggiornano anche lì.</summary>
	private readonly Dictionary<FrameCapture, LabRun> _labRuns = new Dictionary<FrameCapture, LabRun>();

	public FpsCompareView()
	{
		InitializeComponent();

		BeforePanel.Changed += OnCaptureChanged;
		AfterPanel.Changed += OnCaptureChanged;
		UpdateCommands();
	}

	public async void OnShown()
	{
		ShowHistory(_store.Load());
		if (_recording == null)
		{
			await Task.WhenAll(FindPresentMon(), RefreshGames());
		}
		if (!_systemRead)
		{
			_systemRead = true;
			(string build, string driver, string res) = await Task.Run(() =>
			{
				Display.Info? d = Display.ForWindow(0);
				return (SystemFacts.WindowsBuild(), SystemFacts.GpuDriver(), d == null ? "" : d.Width + "x" + d.Height);
			});
			if (ResolutionBox.Text.Length == 0)
			{
				ResolutionBox.Text = res;
			}
			BuildBeforeBox.Text = BuildAfterBox.Text = build;
			DriverBeforeBox.Text = DriverAfterBox.Text = driver;
			SystemSummary.Text = "Windows e driver video: " + (build.Length > 0 ? "Windows " + build : "Windows non letto") + ", " + (driver.Length > 0 ? driver : "driver non letto") + " (rilevati adesso)";
		}
	}

	// ---------- PresentMon ----------

	/// <summary>Usa il file scelto l'ultima volta; se non c'è più, cerca nelle cartelle solite (Download, Desktop, Documenti).</summary>
	private async Task FindPresentMon()
	{
		PmStatus.Text = "Cerco PresentMon in Download, Desktop e Documenti…";
		string remembered = AppSettings.Current.PresentMonPath ?? "";
		PresentMonExe? pm = await Task.Run(() =>
		{
			string? path = remembered.Length > 0 && System.IO.File.Exists(remembered) ? remembered : PresentMonRecorder.Find(PresentMonRecorder.UsualFolders());
			return path == null ? null : PresentMonRecorder.Describe(path);
		});
		SetPresentMon(pm);
	}

	private void SetPresentMon(PresentMonExe? pm)
	{
		_pm = pm;
		if (pm == null)
		{
			PmStatus.Text = "Non trovato. Premi «Scarica PresentMon», scarica il file " + PresentMonCommand.Exe + " (gratuito, non va installato) e lascialo in Download: TurboPC lo trova da solo.";
			PmStatus.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
		}
		else if (!pm.Usable)
		{
			PmStatus.Text = "Trovato " + pm.Path + ", ma " + pm.Detail + ": TurboPC non lo avvia. Riscaricalo dalla pagina ufficiale.";
			PmStatus.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
		}
		else
		{
			PmStatus.Text = "Pronto: " + pm.Path + " (" + pm.Detail + ").";
			PmStatus.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
		}
		PmPageButton.Visibility = pm != null && pm.Usable ? Visibility.Collapsed : Visibility.Visible;
		UpdateCommands();
		UpdateRecordButtons();
	}

	private async void FindPresentMon_Click(object sender, RoutedEventArgs e)
	{
		await FindPresentMon();
	}

	private async void ChoosePresentMon_Click(object sender, RoutedEventArgs e)
	{
		var dlg = new Microsoft.Win32.OpenFileDialog
		{
			Title = "Scegli PresentMon",
			Filter = "PresentMon (PresentMon*.exe)|PresentMon*.exe"
		};
		if (dlg.ShowDialog(Window.GetWindow(this)) != true)
		{
			return;
		}
		string path = dlg.FileName;
		PresentMonExe pm = await Task.Run(() => PresentMonRecorder.Describe(path));
		if (pm.Usable)
		{
			AppSettings.Current.PresentMonPath = path;
			AppSettings.Current.Save();
		}
		SetPresentMon(pm);
	}

	private void OpenPresentMon_Click(object sender, RoutedEventArgs e)
	{
		// Solo la pagina ufficiale: il file lo scarica l'utente.
		Cmd.Open(PresentMonCommand.ReleasesPage);
	}

	// ---------- Gioco ----------

	private async Task RefreshGames()
	{
		string? previous = (GamePick.SelectedItem as GameChoice)?.Exe;
		List<GameChoice> list;
		try
		{
			List<(string Name, string Title)> windows = await Task.Run(GameChoices.OpenWindows);
			List<GameProfile> profiles = await Task.Run(() => new GameProfileStore().Load());
			// Solo i programmi aperti: si registra un gioco in esecuzione. Quelli con un profilo salvato vengono prima.
			list = GameChoices.Build(profiles, windows).Where((GameChoice c) => c.Running).ToList();
		}
		catch
		{
			list = new List<GameChoice>();
		}
		_refreshing = true;
		GamePick.ItemsSource = list;
		// Il gioco di prima se è ancora aperto; altrimenti sceglie da solo solo se non ci sono dubbi.
		GamePick.SelectedItem = list.FirstOrDefault((GameChoice c) => c.Exe.Equals(previous, StringComparison.OrdinalIgnoreCase)) ?? GameChoices.AutoPick(list);
		_refreshing = false;
		GamePick_Changed(GamePick, null);
		GameHint.Text = list.Count == 0
			? "Nessun programma aperto: apri il gioco e premi «Aggiorna elenco»."
			: GamePick.SelectedItem == null
				? "Scegli il gioco dall'elenco dei programmi aperti. Se non c'è, aprilo e premi «Aggiorna elenco»."
				: "Scelto da solo tra i programmi aperti. Non è il gioco giusto? Scegline un altro dall'elenco.";
		UpdateRecordButtons();
	}

	private async void RefreshGames_Click(object sender, RoutedEventArgs e)
	{
		await RefreshGames();
	}

	private bool _refreshing;

	/// <summary>Il gioco scelto per ultimo: il campo «Gioco» dei dettagli si aggiorna solo se non l'ha cambiato l'utente.</summary>
	private string _pickedGame = "";

	private void GamePick_Changed(object sender, SelectionChangedEventArgs? e)
	{
		if (_refreshing)
		{
			return;
		}
		if (GamePick.SelectedItem is GameChoice c && !c.Exe.Equals(_pickedGame, StringComparison.OrdinalIgnoreCase))
		{
			if (GameBox.Text.Length == 0 || GameBox.Text == _pickedGame)
			{
				GameBox.Text = c.Exe;
			}
			if (GameExeBox.Text.Length == 0 || GameExeBox.Text == _pickedGame)
			{
				GameExeBox.Text = c.Exe;
			}
			_pickedGame = c.Exe;
		}
		UpdateRecordButtons();
	}

	// ---------- Registrazione ----------

	private void UpdateRecordButtons()
	{
		bool idle = _recording == null;
		bool ready = idle && _pm != null && _pm.Usable && GamePick.SelectedItem is GameChoice;
		RecBeforeButton.IsEnabled = ready;
		RecAfterButton.IsEnabled = ready;
		// Il pulsante del passo da fare adesso è quello principale.
		bool afterNext = BeforePanel.Capture != null && AfterPanel.Capture == null;
		RecBeforeButton.Style = (Style)FindResource(afterNext ? "Ghost" : "Primary");
		RecAfterButton.Style = (Style)FindResource(afterNext ? "Primary" : "Ghost");
		RecCancelButton.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
	}

	private void CancelRecord_Click(object sender, RoutedEventArgs e)
	{
		_recording?.Cancel();
	}

	private async void Record_Click(object sender, RoutedEventArgs e)
	{
		bool before = (sender as Button)?.Tag as string == "before";
		if (_recording != null || _pm == null || !_pm.Usable || GamePick.SelectedItem is not GameChoice game)
		{
			return;
		}
		// Da qui i pulsanti sono bloccati: un doppio clic non avvia due registrazioni.
		_recording = new CancellationTokenSource();
		UpdateRecordButtons();
		void Abort()
		{
			_recording?.Dispose();
			_recording = null;
			UpdateRecordButtons();
		}
		// La firma si ricontrolla adesso, subito prima dell'avvio: il file sta in una cartella dove si può scrivere.
		string pmPath = _pm.Path;
		PresentMonExe pm = await Task.Run(() => PresentMonRecorder.Describe(pmPath));
		if (!pm.Usable)
		{
			Abort();
			SetPresentMon(pm);
			return;
		}
		if (!await Task.Run(() => PresentMonRecorder.IsRunning(game.Exe)))
		{
			Abort();
			SetStatus(game.Exe + " non è più aperto: apri il gioco e premi «Aggiorna elenco».", "WarnBrush");
			return;
		}
		string label = before ? "prima" : "dopo";
		LabCapture? sensors = await Task.Run(() =>
		{
			try
			{
				// I sensori partono con la registrazione vera: prima ci sono i secondi per tornare nel gioco.
				return LabCapture.Start(Benchmark.CheckConditions(), PresentMonCommand.DelaySeconds * 1000);
			}
			catch
			{
				return null;
			}
		});
		List<SensorStat> readings = new List<SensorStat>();
		LabConditions? conditions = null;
		StartCountdown(label);
		RecordResult result;
		try
		{
			result = await _recorder.RecordAsync(pm.Path, game.Exe, label, RecordSeconds, _recording.Token);
			readings = sensors?.Stop() ?? readings;
			conditions = sensors?.Conditions();
		}
		finally
		{
			sensors?.Dispose();
			StopCountdown();
			_recording.Dispose();
			_recording = null;
		}
		System.Media.SystemSounds.Asterisk.Play();
		if (result.Ok)
		{
			// Il file è stato usato con successo: la prossima volta si parte da qui.
			if (!string.Equals(AppSettings.Current.PresentMonPath, pm.Path, StringComparison.OrdinalIgnoreCase))
			{
				AppSettings.Current.PresentMonPath = pm.Path;
				AppSettings.Current.Save();
			}
			FrameStats s = result.Capture!.Stats;
			(before ? BeforePanel : AfterPanel).Show(result.Capture);
			SetStatus("Registrazione «" + label + "» pronta: " + s.AverageFps.ToString("0", It) + " FPS medi, 1% low " + s.OnePercentLowFps.ToString("0", It) + " FPS. "
				+ (AfterPanel.Capture == null ? "Ora fai la modifica (una sola), poi premi «Registra dopo»." : BeforePanel.Capture == null ? "Ora premi «Registra prima»." : "Il risultato è qui sotto."), "OkBrush");
			await AddToLabAsync(result.Capture, readings, conditions, before);
		}
		else
		{
			SetStatus(result.Error, "WarnBrush");
		}
		UpdateRecordButtons();
	}

	/// <summary>Aggiunge la registrazione al Benchmark Lab, con i sensori letti nello stesso momento.</summary>
	private async Task AddToLabAsync(FrameCapture capture, List<SensorStat> readings, LabConditions? conditions, bool before)
	{
		try
		{
			capture.Info = Info(before);
			LabConditions c = conditions ?? new LabConditions();
			// Qui la CPU è occupata dal gioco: non è un disturbo da segnalare.
			c.CpuLoadBefore = null;
			LabRun run = LabService.FromFrames(capture, DataOrigin.Measured, readings, c, DateTime.Now);
			run.Label = before ? "prima" : NoteBox.Text.Trim().Length > 0 ? NoteBox.Text.Trim() : "dopo";
			if (await LabService.SaveAsync(run) != null)
			{
				_labRuns[capture] = run;
			}
			LabNote.Text = "Salvata anche in «Storico e confronto»" + (readings.Count > 0 ? ", con i sensori letti durante la registrazione." : ".") + " Risoluzione e preset grafico sono quelli scritti nei dettagli qui sotto: se li correggi e premi «Confronta di nuovo» si aggiornano anche lì.";
		}
		catch (Exception ex)
		{
			LabNote.Text = "Non sono riuscito a salvarla in «Storico e confronto»: " + ex.Message;
		}
		LabNote.Visibility = Visibility.Visible;
	}

	/// <summary>Riporta nello storico i dettagli corretti a mano dopo la registrazione.</summary>
	private async Task UpdateLabAsync(params FrameCapture[] captures)
	{
		foreach (FrameCapture c in captures)
		{
			if (!_labRuns.TryGetValue(c, out LabRun? run))
			{
				continue;
			}
			string? resolution = c.Info.Resolution.Length > 0 ? c.Info.Resolution : null;
			string? preset = c.Info.Preset.Length > 0 ? c.Info.Preset : null;
			string label = c.Info.Note.Length > 0 ? c.Info.Note : run.Label;
			if (run.Conditions.Resolution == resolution && run.Conditions.Preset == preset && run.Label == label)
			{
				continue;
			}
			run.Conditions.Resolution = resolution;
			run.Conditions.Preset = preset;
			run.Label = label;
			try
			{
				await Task.Run(() => LabService.Store.Update(run));
			}
			catch (Exception ex)
			{
				LabNote.Text = "Dettagli non aggiornati in «Storico e confronto»: " + ex.Message;
				LabNote.Visibility = Visibility.Visible;
			}
		}
	}

	private void SetStatus(string text, string brush)
	{
		RecStatus.Text = text;
		RecStatus.SetResourceReference(TextBlock.ForegroundProperty, brush);
	}

	/// <summary>Conto alla rovescia a schermo: è una stima, la registrazione vera la fa PresentMon.</summary>
	private void StartCountdown(string label)
	{
		DateTime start = DateTime.Now;
		int total = PresentMonCommand.DelaySeconds + RecordSeconds;
		bool beeped = false;
		RecProgress.Value = 0;
		RecProgress.Visibility = Visibility.Visible;
		void Tick()
		{
			double elapsed = (DateTime.Now - start).TotalSeconds;
			RecProgress.Value = Math.Min(1.0, elapsed / total);
			if (elapsed < PresentMonCommand.DelaySeconds)
			{
				SetStatus("Torna nel gioco: la registrazione «" + label + "» parte tra " + Math.Ceiling(PresentMonCommand.DelaySeconds - elapsed) + " secondi.", "AccentTextBrush");
			}
			else if (elapsed < total)
			{
				if (!beeped)
				{
					beeped = true;
					System.Media.SystemSounds.Asterisk.Play();
				}
				SetStatus("Registrazione «" + label + "» in corso: ancora " + Math.Ceiling(total - elapsed) + " secondi. Continua a giocare.", "AccentTextBrush");
			}
			else
			{
				SetStatus("Quasi fatto: PresentMon sta salvando il file…", "TextBrush");
			}
		}
		_countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
		_countdown.Tick += (object? _, EventArgs _) => Tick();
		Tick();
		_countdown.Start();
	}

	private void StopCountdown()
	{
		_countdown?.Stop();
		_countdown = null;
		RecProgress.Visibility = Visibility.Collapsed;
	}

	// ---------- Registrazione a mano ----------

	private void GameExe_Changed(object sender, TextChangedEventArgs e)
	{
		UpdateCommands();
	}

	private void UpdateCommands()
	{
		// Con il nome del file trovato (cambia a ogni versione di PresentMon).
		string? exe = _pm?.Path;
		PmExeRun.Text = exe != null ? System.IO.Path.GetFileName(exe) : "PresentMon-versione-x64.exe, per esempio " + PresentMonCommand.Exe;
		CmdBeforeBox.Text = PresentMonCommand.Build(GameExeBox.Text, "prima.csv", exePath: exe);
		CmdAfterBox.Text = PresentMonCommand.Build(GameExeBox.Text, "dopo.csv", exePath: exe);
	}

	private void CopyCmd_Click(object sender, RoutedEventArgs e)
	{
		bool before = (sender as Button)?.Tag as string == "before";
		try
		{
			Clipboard.SetText(before ? CmdBeforeBox.Text : CmdAfterBox.Text);
			CopyStatus.Text = "Comando «" + (before ? "prima" : "dopo") + "» copiato: incollalo nel Terminale con Ctrl+V.";
		}
		catch
		{
			CopyStatus.Text = "Non sono riuscito a copiare: seleziona il comando e premi Ctrl+C.";
		}
	}

	// ---------- Confronto ----------

	private void OnCaptureChanged()
	{
		FrameCapture? any = BeforePanel.Capture ?? AfterPanel.Capture;
		if (GameBox.Text.Length == 0 && any != null && any.Application.Length > 0)
		{
			GameBox.Text = System.IO.Path.GetFileNameWithoutExtension(any.Application);
		}
		bool both = BeforePanel.Capture != null && AfterPanel.Capture != null;
		CompareHint.Text = both
			? "Hai corretto gioco, risoluzione o preset? Premi «Confronta di nuovo»."
			: "Il confronto parte da solo appena ci sono le due registrazioni.";
		CompareButton.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
		CompareHint.Margin = new Thickness(both ? 12 : 0, 0, 0, 0);
		UpdateRecordButtons();
		if (both)
		{
			Compare();
		}
	}

	private CaptureInfo Info(bool before) => new CaptureInfo
	{
		Game = GameBox.Text.Trim(),
		Resolution = ResolutionBox.Text.Trim(),
		Preset = (PresetBox.SelectedItem as ComboBoxItem)?.Content as string ?? "",
		WindowsBuild = (before ? BuildBeforeBox : BuildAfterBox).Text.Trim(),
		Driver = (before ? DriverBeforeBox : DriverAfterBox).Text.Trim(),
		Note = before ? "" : NoteBox.Text.Trim()
	};

	private void Compare_Click(object sender, RoutedEventArgs e)
	{
		Compare();
	}

	private void Compare()
	{
		FrameCapture? b = BeforePanel.Capture;
		FrameCapture? a = AfterPanel.Capture;
		if (b == null || a == null)
		{
			return;
		}
		b.Info = Info(before: true);
		a.Info = Info(before: false);
		CaptureComparison c = CaptureComparison.Compare(b, a);
		ShowResult(c);
		try
		{
			// Stesse due registrazioni di prima (per esempio dettagli corretti): aggiorna il confronto salvato.
			bool same = ReferenceEquals(_savedPair.Before, b) && ReferenceEquals(_savedPair.After, a);
			_store.Add(c, replaceLatest: same);
			_savedPair = (b, a);
		}
		catch
		{
		}
		ShowHistory(_store.Load());
		_ = UpdateLabAsync(b, a);
		ResultCard.BringIntoView();
	}

	private void ShowResult(CaptureComparison c)
	{
		ResultCard.Visibility = Visibility.Visible;
		(string icon, Brush brush) = c.Outcome switch
		{
			ComparisonOutcome.Better => ("✓", (Brush)Palette.Ok),
			ComparisonOutcome.Worse => ("✗", Palette.Warn),
			ComparisonOutcome.Mixed => ("±", Palette.Warn),
			ComparisonOutcome.Same => ("=", Palette.Sub),
			_ => ("!", Palette.Warn)
		};
		OutcomeIcon.Text = icon;
		OutcomeIcon.Foreground = brush;
		OutcomeTitle.Text = c.Headline;
		OutcomeTitle.Foreground = brush;
		VerdictText.Text = c.Comparable ? Explain(c) : string.Join(" ", c.Blocking) + " Rifai le due registrazioni con gli stessi valori.";

		MetricDelta avg = c.Metrics[0];
		MetricDelta low = c.Metrics[1];
		Tiles.Visibility = c.Comparable ? Visibility.Visible : Visibility.Collapsed;
		AvgValues.Text = avg.Before.ToString("0", It) + "  →  " + avg.After.ToString("0", It);
		LowValues.Text = low.Before.ToString("0", It) + "  →  " + low.After.ToString("0", It);
		SetChange(AvgChange, avg);
		SetChange(LowChange, low);

		List<string> problems = c.Comparable ? c.Warnings : c.Warnings.Where((string w) => !c.Blocking.Contains(w)).ToList();
		ProblemPanel.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
		ProblemList.ItemsSource = problems;
		MetricList.ItemsSource = c.Metrics.Select((MetricDelta m) => new MetricRow(m.Name, Num(m.Before, m.Unit), Num(m.After, m.Unit), Pct(m.ChangePercent), Color(m))).ToList();
	}

	/// <summary>La spiegazione in una frase, senza ripetere i numeri già nei riquadri.</summary>
	private static string Explain(CaptureComparison c)
	{
		string s = c.Outcome switch
		{
			ComparisonOutcome.Better => "La modifica ha aiutato.",
			ComparisonOutcome.Worse => "La modifica ha peggiorato le cose: puoi annullarla.",
			ComparisonOutcome.Mixed => "Una misura è migliorata e l'altra è peggiorata: guarda soprattutto l'1% low, è quello che si sente.",
			_ => "Le differenze sono sotto il 3%, cioè dentro la normale variabilità tra due prove: la modifica non ha cambiato niente di misurabile."
		};
		if (c.Warnings.Count > 0)
		{
			s += " Controlla però i punti qui sotto: il risultato è meno sicuro.";
		}
		return s;
	}

	private static void SetChange(TextBlock t, MetricDelta m)
	{
		bool noise = Math.Abs(m.ChangePercent) < CaptureComparison.NoisePercent;
		t.Text = Pct(m.ChangePercent) + (noise ? "  (nessuna differenza reale)" : m.Improved ? "  meglio" : "  peggio");
		t.Foreground = Color(m);
	}

	private static Brush Color(MetricDelta m) => Math.Abs(m.ChangePercent) < CaptureComparison.NoisePercent ? Palette.Sub : m.Improved ? Palette.Ok : Palette.Warn;

	private static string Pct(double v) => (v >= 0 ? "+" : "") + v.ToString("0.0", It) + "%";

	private static string Num(double v, string unit) => unit == "" ? v.ToString("0", It) : v.ToString("0.0", It) + " " + unit;

	private void ShowHistory(List<SavedComparison> saved)
	{
		List<SavedRow> rows = saved.Take(10).Select((SavedComparison s) => new SavedRow(
			s.Date.ToString("d MMM yyyy, HH:mm", It) + "  •  " + (s.Before.Info.Game.Length > 0 ? s.Before.Info.Game : s.Before.Application)
				+ (s.Before.Info.Resolution.Length > 0 ? ", " + s.Before.Info.Resolution : "") + (s.Before.Info.Preset.Length > 0 ? ", " + s.Before.Info.Preset : ""),
			(s.After.Info.Note.Length > 0 ? "Modifica: " + s.After.Info.Note + "  •  " : "")
				+ (s.Comparable ? "" : "Non confrontabili  •  ")
				+ "FPS medi " + s.Before.Stats.AverageFps.ToString("0", It) + " → " + s.After.Stats.AverageFps.ToString("0", It)
				+ ", 1% low " + s.Before.Stats.OnePercentLowFps.ToString("0", It) + " → " + s.After.Stats.OnePercentLowFps.ToString("0", It))).ToList();
		HistoryList.ItemsSource = rows;
		HistoryEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
	}
}
