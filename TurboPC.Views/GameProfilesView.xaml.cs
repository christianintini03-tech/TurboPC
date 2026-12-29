using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using TurboPC.Core;

namespace TurboPC.Views;

public sealed record EnvRow(string Label, string Value);

public sealed class CloseChoice : INotifyPropertyChanged
{
	public GameCandidate Candidate { get; init; } = new GameCandidate();

	public string DisplayName => Candidate.DisplayName;

	public string Detail => "  " + Candidate.MemoryText;

	private bool _chosen;

	public bool Chosen
	{
		get => _chosen;
		set
		{
			_chosen = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Chosen)));
		}
	}

	public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Pagina «Profili per gioco», a passi: scegli il gioco, cosa trova TurboPC (sola lettura), scelte, anteprima e applica.
/// Un profilo nuovo non viene salvato finché l'utente non cambia una scelta; le scelte si salvano da sole.
/// </summary>
public partial class GameProfilesView : UserControl, IPage
{
	private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

	private readonly GameProfileStore _store = new GameProfileStore();

	private GameProfile? _profile;

	private bool _saved;

	private bool _loading;

	private List<GameCandidate> _closeable = new List<GameCandidate>();

	private HashSet<string> _running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private List<CloseChoice> _choices = new List<CloseChoice>();

	private DisplayModeInfo? _display;

	public GameProfilesView()
	{
		InitializeComponent();
		NeverText.Text = "Non vengono mai toccati: " + string.Join(", ", ProfilePlan.NeverTouched) + ".";
	}

	public async void OnShown()
	{
		await RefreshList();
		if (_profile != null)
		{
			UpdatePlan();
		}
	}

	// ---------- 1. Scegli il gioco ----------

	private async Task RefreshList()
	{
		try
		{
			List<GameProfile> saved = _store.Load();
			List<(string Name, string Title)> windows = await Task.Run(GameChoices.OpenWindows);
			List<GameChoice> list = GameChoices.Build(saved, windows);
			_loading = true;
			GameList.ItemsSource = list;
			GameList.SelectedItem = _profile == null ? null : list.FirstOrDefault((GameChoice c) => c.Exe.Equals(_profile.Exe, StringComparison.OrdinalIgnoreCase));
			_loading = false;
			ListHint.Text = list.Count == 0
				? "Nessun gioco aperto e nessun profilo salvato: apri il gioco e premi «Aggiorna elenco», oppure scrivi il nome qui sotto."
				: "Scegli il gioco: nell'elenco ci sono i profili salvati e i programmi aperti adesso con una finestra.";
			// Prima apertura: sceglie da solo solo se non ci sono dubbi (vedi GameChoices.AutoPick). Aprire un profilo nuovo non salva niente.
			GameChoice? auto = _profile != null ? null : GameChoices.AutoPick(list);
			if (auto != null)
			{
				GameList.SelectedItem = auto;
				ListHint.Text = auto.Running
					? "Scelto da solo perché è aperto adesso. Non è il gioco giusto? Scegline un altro dall'elenco."
					: "Aperto il tuo profilo salvato. Per un altro gioco, aprilo e premi «Aggiorna elenco».";
			}
		}
		catch (Exception ex)
		{
			_loading = false;
			ListHint.Text = "Elenco non disponibile: " + ex.Message;
		}
	}

	private async void RefreshList_Click(object sender, RoutedEventArgs e)
	{
		await RefreshList();
	}

	private async void GameList_Changed(object sender, SelectionChangedEventArgs e)
	{
		if (!_loading && GameList.SelectedItem is GameChoice c)
		{
			await OpenProfile(c.Exe, c.Label.Split(" (")[0]);
		}
	}

	private async void Manual_Click(object sender, RoutedEventArgs e)
	{
		string exe = GameProfileStore.Normalize(ManualBox.Text ?? "");
		if (exe.Length > 0)
		{
			await OpenProfile(exe, null);
		}
	}

	private async Task OpenProfile(string exe, string? displayName)
	{
		GameProfile? found = _store.Find(exe);
		_saved = found != null;
		// Un profilo già salvato si apre com'è; uno nuovo nasce tutto spento e si salva solo quando scegli qualcosa.
		_profile = found ?? GameProfileStore.New(exe, displayName);
		_choices = new List<CloseChoice>();
		_closeable = new List<GameCandidate>();
		CloseList.ItemsSource = null;
		ProfilePanel.Visibility = Visibility.Visible;
		ChoicesTitle.Text = "Cosa fare quando giochi a " + GameChoices.Clean(_profile.DisplayName);
		ProfileState.Text = _saved
			? "Profilo salvato: queste sono le scelte che avevi fatto."
			: "Profilo nuovo: è tutto spento. Accendi solo quello che ti serve; le scelte si salvano da sole.";
		_loading = true;
		PowerSwitch.IsChecked = _profile.Power;
		UpdatesSwitch.IsChecked = _profile.PauseUpdates;
		RamSwitch.IsChecked = _profile.BoostRam;
		ReopenSwitch.IsChecked = _profile.Reopen;
		RefreshSwitch.IsChecked = _profile.MaxRefresh;
		GpuSwitch.IsChecked = _profile.HighPerformanceGpu;
		_loading = false;
		ShowGpuHint(null);
		ShowSaved();
		ApplyResult.Text = "";
		await Detect();
	}

	// ---------- 2. Cosa trova TurboPC ----------

	private async void Detect_Click(object sender, RoutedEventArgs e)
	{
		await Detect();
	}

	private async Task Detect()
	{
		try
		{
			await DetectCore();
		}
		catch (Exception ex)
		{
			DetectButton.IsEnabled = true;
			DetectStatus.Text = "Controllo non riuscito: " + ex.Message;
		}
	}

	private async Task DetectCore()
	{
		if (_profile == null)
		{
			return;
		}
		DetectButton.IsEnabled = false;
		DetectStatus.Text = "Controllo in corso (circa 1 secondo)…";
		string exe = _profile.Exe;
		(GameEnvironment env, List<GameCandidate> closeable, HashSet<string> running, string? scheme, DisplayModeInfo? display) = await Task.Run(() =>
		{
			GameEnvironment env = GameEnvironmentProbe.Probe(exe);
			List<GameCandidate> c = GameCandidates.Load().Where((GameCandidate x) => !x.Name.Equals(exe, StringComparison.OrdinalIgnoreCase)).ToList();
			var running = new HashSet<string>(System.Diagnostics.Process.GetProcesses().Select((System.Diagnostics.Process p) =>
			{
				using (p)
				{
					return p.ProcessName;
				}
			}), StringComparer.OrdinalIgnoreCase);
			string? scheme = null;
			try
			{
				scheme = GameMode.Sys.GetActivePowerScheme();
			}
			catch
			{
			}
			DisplayModeInfo? display = null;
			try
			{
				display = GameMode.Sys.GetDisplayMode();
			}
			catch
			{
			}
			return (env, c, running, scheme, display);
		});
		if (_profile == null || _profile.Exe != exe)
		{
			return; // nel frattempo è stato scelto un altro gioco
		}
		_closeable = closeable;
		_running = running;
		_display = display;
		if (env.ExePath != null && !string.Equals(env.ExePath, _profile.ExePath, StringComparison.OrdinalIgnoreCase))
		{
			// Il percorso si ricorda solo se il profilo è già salvato: aprire un profilo nuovo non salva niente.
			_profile.ExePath = env.ExePath;
			if (_saved)
			{
				_store.Save(_profile);
			}
		}
		ShowGpuHint(env);
		DetectButton.IsEnabled = true;
		DetectStatus.Text = env.GameRunning
			? "Controllato alle " + DateTime.Now.ToString("HH:mm:ss") + " con il gioco aperto."
			: "Controllato alle " + DateTime.Now.ToString("HH:mm:ss") + ": il gioco non è aperto, quindi scheda video e schermo del gioco non si possono verificare. Aprilo e premi «Controlla di nuovo».";
		string refresh = env.RefreshHz is int hz
			? hz + " Hz" + (env.MaxRefreshHz is int max && max >= hz + ProfileAdvisor.MinRefreshGapHz ? " (lo schermo arriva a " + max + " Hz)" : "")
			: GameEnvironment.NotVerified;
		if (env.MeasuredRefreshHz is double m)
		{
			refresh += "; misurata da Windows: " + m.ToString("0.##", It) + " Hz";
		}
		EnvList.ItemsSource = new List<EnvRow>
		{
			new EnvRow("Scheda video usata dal gioco", GameEnvironment.Show(env.GpuName)),
			new EnvRow("Scheda video scelta in Windows", GameEnvironment.Show(env.WindowsGpuPreference)),
			new EnvRow("Schermo", GameEnvironment.Show(env.MonitorName) + (env.Resolution != null ? ", " + env.Resolution : "")),
			new EnvRow("Frequenza dello schermo", refresh),
			new EnvRow("G-SYNC / FreeSync", GameEnvironment.Show(env.MonitorVrr)),
			new EnvRow("Frequenza variabile di Windows", GameEnvironment.Show(env.WindowsVrrSetting))
		};
		EnvNotes.ItemsSource = env.Notes.Where((string n) => !n.StartsWith("Il gioco non è aperto", StringComparison.Ordinal)).ToList();

		List<Recommendation> advice = ProfileAdvisor.Advise(env, PerfSampler.Last, closeable, scheme, DateTime.Now);
		AdviceList.ItemsSource = advice;
		AdviceEmpty.Text = advice.Count == 0 ? ProfileAdvisor.NothingToDo + ": TurboPC non ha misurato problemi da correggere." : "";
		AdviceEmpty.Visibility = advice.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		MeasureButton.Visibility = PerfSampler.Last == null || DateTime.Now - PerfSampler.Last.Start > ProfileAdvisor.FreshReport ? Visibility.Visible : Visibility.Collapsed;

		var chosen = new HashSet<string>(_profile.CloseList, StringComparer.OrdinalIgnoreCase);
		_choices = closeable.Select((GameCandidate c) => new CloseChoice { Candidate = c, Chosen = chosen.Contains(c.Name) }).ToList();
		CloseList.ItemsSource = _choices;
		CloseEmpty.Visibility = _choices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		UpdatePlan();
	}

	/// <summary>La scelta della scheda video ha senso solo con due schede e se si conosce il percorso del gioco.</summary>
	private void ShowGpuHint(GameEnvironment? env)
	{
		bool known = !string.IsNullOrEmpty(_profile?.ExePath);
		bool two = env == null || env.HasDedicatedGpu;
		bool locked = _profile?.Protected == true;
		GpuSwitch.IsEnabled = known && two && !locked || GpuSwitch.IsChecked == true;
		GpuHint.Text = locked ? "Programma protetto (streaming, periferiche o sistema): TurboPC non cambia le sue impostazioni."
			: !two ? "Su questo PC non c'è una scelta da fare: TurboPC non ha trovato una scheda video dedicata."
			: !known ? "Apri il gioco almeno una volta e premi «Controlla di nuovo»: TurboPC deve sapere dove si trova."
			: "Dice a Windows di usare la scheda dedicata per questo gioco, dal suo prossimo avvio. Di solito Windows la sceglie già da solo: serve se nel passo 2 il gioco risulta sulla scheda integrata.";
	}

	// ---------- 3. Scelte (salvate da sole) ----------

	/// <summary>Legge le scelte della pagina nel profilo. I programmi scelti ma non aperti adesso restano nel profilo.</summary>
	private void ReadChoices()
	{
		if (_profile == null)
		{
			return;
		}
		_profile.Power = PowerSwitch.IsChecked == true;
		_profile.PauseUpdates = UpdatesSwitch.IsChecked == true;
		_profile.BoostRam = RamSwitch.IsChecked == true;
		_profile.Reopen = ReopenSwitch.IsChecked == true;
		_profile.MaxRefresh = RefreshSwitch.IsChecked == true;
		_profile.HighPerformanceGpu = GpuSwitch.IsChecked == true;
		var shown = new HashSet<string>(_choices.Select((CloseChoice c) => c.Candidate.Name), StringComparer.OrdinalIgnoreCase);
		_profile.CloseList = _profile.CloseList.Where((string n) => !shown.Contains(n))
			.Concat(_choices.Where((CloseChoice c) => c.Chosen).Select((CloseChoice c) => c.Candidate.Name))
			.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
	}

	private void Option_Changed(object sender, RoutedEventArgs e)
	{
		ChoiceChanged();
	}

	/// <summary>Le scelte che aiutano quasi sempre e si annullano da sole alla fine. Non sceglie programmi da chiudere e non applica niente.</summary>
	private void Recommended_Click(object sender, RoutedEventArgs e)
	{
		if (_profile == null)
		{
			return;
		}
		_loading = true;
		PowerSwitch.IsChecked = true;
		UpdatesSwitch.IsChecked = true;
		ReopenSwitch.IsChecked = true;
		_loading = false;
		ChoiceChanged();
	}

	private void CloseChoice_Click(object sender, RoutedEventArgs e)
	{
		ChoiceChanged();
	}

	private void ChoiceChanged()
	{
		if (_loading || _profile == null)
		{
			return;
		}
		ReadChoices();
		try
		{
			_store.Save(_profile);
			_saved = true;
		}
		catch (Exception ex)
		{
			SavedText.Text = "Non sono riuscito a salvare: " + ex.Message;
			UpdatePlan();
			return;
		}
		ShowSaved();
		UpdatePlan();
	}

	private void ShowSaved()
	{
		SavedText.Text = _saved ? "Le scelte sono salvate (ultimo salvataggio alle " + DateTime.Now.ToString("HH:mm") + ")." : "Non ancora salvato: si salva alla prima scelta.";
		DeleteButton.Visibility = _saved ? Visibility.Visible : Visibility.Collapsed;
	}

	private async void Delete_Click(object sender, RoutedEventArgs e)
	{
		if (_profile == null)
		{
			return;
		}
		if (MessageBox.Show(Window.GetWindow(this), "Eliminare il profilo di " + GameChoices.Clean(_profile.DisplayName) + "?\n\nSul PC non cambia niente: si cancellano solo le scelte salvate.", "TurboPC", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		_store.Delete(_profile.Exe);
		_profile = null;
		ProfilePanel.Visibility = Visibility.Collapsed;
		await RefreshList();
	}

	// ---------- 4. Anteprima e applica ----------

	private ProfilePlan? UpdatePlan()
	{
		if (_profile == null)
		{
			return null;
		}
		ProfilePlan plan = ProfilePlan.Build(_profile, _closeable, _running, _display);
		PlanList.ItemsSource = plan.IsEmpty
			? new List<string> { "Niente: nel passo 3 è tutto spento, quindi il profilo non cambierebbe nulla." }
			: plan.Changes.Select((PlannedChange c) => "•  " + c.Text).ToList();
		PlanSkipped.ItemsSource = plan.NotClosed.Select((string s) => "Non verrà chiuso: " + s).ToList();
		bool active = GameMode.IsActive;
		ActiveText.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
		ApplyButton.IsEnabled = !plan.IsEmpty && !active;
		ApplyButton.Content = "Applica il profilo di " + GameChoices.Clean(_profile.DisplayName);
		return plan;
	}

	private async void Apply_Click(object sender, RoutedEventArgs e)
	{
		if (_profile == null)
		{
			return;
		}
		ReadChoices();
		ProfilePlan? plan = UpdatePlan();
		if (plan == null || plan.IsEmpty)
		{
			return;
		}
		string text = "Applicando il profilo di " + GameChoices.Clean(_profile.DisplayName) + ":\n\n" + string.Join("\n", plan.Changes.Select((PlannedChange c) => "•  " + c.Text))
			+ (plan.NotClosed.Count > 0 ? "\n\nNon verranno chiusi: " + string.Join("; ", plan.NotClosed) : "")
			+ "\n\nI programmi che chiedono di salvare non vengono chiusi a forza. Quando hai finito di giocare, disattiva la modalità gioco per tornare com'eri.\n\nContinuare?";
		if (MessageBox.Show(Window.GetWindow(this), text, "Applica profilo", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		_store.Save(_profile);
		_saved = true;
		ShowSaved();
		ApplyButton.IsEnabled = false;
		ApplyResult.Text = "Applico…";
		List<string> names = plan.ToClose.Select((GameCandidate c) => c.Name).ToList();
		string result = await GameMode.ActivateAsync(_profile.ToOptions(), names);
		ApplyResult.Text = "Fatto. Modalità gioco: " + result + ". Quando hai finito di giocare, disattivala dalla pagina «Modalità gioco» o dall'icona vicino all'orologio: torna tutto com'era.";
		UpdatePlan();
	}

	// ---------- Collegamenti ad altre pagine ----------

	private void Go(string page)
	{
		(Window.GetWindow(this) as MainWindow)?.Navigate(page);
	}

	private void GoGame_Click(object sender, RoutedEventArgs e) => Go("game");

	private void GoFps_Click(object sender, RoutedEventArgs e) => Go("fps");

	private void GoSlow_Click(object sender, RoutedEventArgs e) => Go("slow");
}
