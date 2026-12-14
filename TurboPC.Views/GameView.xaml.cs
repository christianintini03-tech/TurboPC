using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Un programma nell'elenco «Programmi da chiudere».</summary>
public sealed class GameProgram : INotifyPropertyChanged
{
	private bool _selected;

	public string Name { get; init; } = "";

	public string Title { get; init; } = "";

	public string Detail { get; init; } = "";

	public string MemoryText { get; init; } = "";

	public bool IsSelected
	{
		get => _selected;
		set
		{
			_selected = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
		}
	}

	public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class GameView : UserControl, IPage
{
	private bool _busy;

	private bool _loading = true;

	public GameView()
	{
		InitializeComponent();
		Loaded += (object _, RoutedEventArgs _) => GameMode.Changed += OnGameModeChanged;
		Unloaded += (object _, RoutedEventArgs _) => GameMode.Changed -= OnGameModeChanged;
	}

	public void OnShown()
	{
		AppSettings s = AppSettings.Current;
		_loading = true;
		OptPower.IsChecked = s.GamePower;
		OptUpdates.IsChecked = s.GamePauseUpdates;
		OptRam.IsChecked = s.GameBoostRam;
		OptReopen.IsChecked = s.GameReopen;
		_loading = false;
		UpdateState(null);
		_ = LoadProgramsAsync();
	}

	private void OnGameModeChanged()
	{
		Dispatcher.InvokeAsync(() => UpdateState(null));
	}

	private void UpdateState(string? detail)
	{
		bool on = GameMode.IsActive;
		bool pending = GameMode.RestorePending;
		StateTitle.Text = pending ? "Ripristino incompleto" : on ? "Attiva dalle " + GameMode.State!.Since.ToString("HH:mm") : "Spenta";
		StateText.Text = detail ?? (pending
			? "Non è ancora tornato com'era: " + GameMode.PendingText + ". Di solito servono i permessi di amministratore: premi «Riprova ripristino»."
			: on
			? "Quando hai finito di giocare premi «Disattiva»: torna il piano energetico di prima e riprendono gli aggiornamenti."
			: "Quando la attivi, TurboPC fa le cose accese qui sotto. Si disattiva da sola quando spegni o riavvii il PC.");
		ActionButton.Content = _busy ? (on ? (pending ? "Riprovo…" : "Disattivo…") : "Attivo…") : (pending ? "Riprova ripristino" : on ? "Disattiva" : "Attiva modalità gioco");
		ActionButton.IsEnabled = !_busy;
		StateIcon.SetResourceReference(Border.BackgroundProperty, on ? "AccentSoftBrush" : "BadgeBgBrush");
		StateGlyph.SetResourceReference(TextBlock.ForegroundProperty, on ? "AccentBrush" : "SubBrush");
	}

	private async void Toggle_Click(object sender, RoutedEventArgs e)
	{
		if (_busy)
		{
			return;
		}
		_busy = true;
		UpdateState(null);
		string? result = null;
		try
		{
			result = await App.Current.ToggleGameModeAsync(Window.GetWindow(this));
		}
		catch (Exception ex)
		{
			result = "Non riuscito: " + ex.Message;
		}
		finally
		{
			_busy = false;
		}
		UpdateState(string.IsNullOrEmpty(result) ? null : char.ToUpper(result[0]) + result.Substring(1) + ".");
		_ = LoadProgramsAsync();
	}

	private void Option_Click(object sender, RoutedEventArgs e)
	{
		if (_loading)
		{
			return;
		}
		AppSettings s = AppSettings.Current;
		s.GamePower = OptPower.IsChecked == true;
		s.GamePauseUpdates = OptUpdates.IsChecked == true;
		s.GameBoostRam = OptRam.IsChecked == true;
		s.GameReopen = OptReopen.IsChecked == true;
		s.Save();
	}

	private void Refresh_Click(object sender, RoutedEventArgs e)
	{
		_ = LoadProgramsAsync();
	}

	private async Task LoadProgramsAsync()
	{
		List<GameCandidate> running = await Task.Run(() =>
		{
			List<GameCandidate> c = GameCandidates.Load();
			GameCandidates.RemoveProtectedChoices(c);
			return c;
		});
		HashSet<string> chosen = new HashSet<string>(AppSettings.Current.GameCloseList, StringComparer.OrdinalIgnoreCase);
		List<GameProgram> list = running.Select((GameCandidate p) => new GameProgram
		{
			Name = p.Name,
			Title = p.DisplayName,
			Detail = (p.Kind == GameCloseKind.Suggested ? "Consigliato: gira in background e si chiude senza problemi" : "Programma aperto: salva prima il lavoro") + "  •  " + p.Name + ".exe",
			MemoryText = p.MemoryText,
			IsSelected = chosen.Contains(p.Name)
		}).ToList();
		// Programmi scelti ma chiusi in questo momento: restano in elenco per poterli togliere.
		foreach (string name in chosen.Where((string n) => !running.Any((GameCandidate p) => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase))))
		{
			list.Add(new GameProgram { Name = name, Title = name, Detail = name + ".exe  •  non aperto ora", MemoryText = "", IsSelected = true });
		}
		foreach (GameProgram p in list)
		{
			p.PropertyChanged += (object? _, PropertyChangedEventArgs _) => SaveChoice(p);
		}
		ProgramList.ItemsSource = list;
		EmptyList.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
	}

	private static void SaveChoice(GameProgram p)
	{
		{
			List<string> l = AppSettings.Current.GameCloseList;
			l.RemoveAll((string n) => n.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
			if (p.IsSelected)
			{
				l.Add(p.Name);
			}
			AppSettings.Current.Save();
		}
	}
}
