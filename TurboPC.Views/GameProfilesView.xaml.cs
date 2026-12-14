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

/// <summary>Pagina «Profili per gioco»: rilevazione in sola lettura, consigli da dati misurati, anteprima prima di applicare.</summary>
public partial class GameProfilesView : UserControl, IPage
{
	private readonly GameProfileStore _store = new GameProfileStore();

	private GameProfile? _profile;

	private List<GameCandidate> _closeable = new List<GameCandidate>();

	private HashSet<string> _running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private List<CloseChoice> _choices = new List<CloseChoice>();

	private GameEnvironment? _env;

	public GameProfilesView()
	{
		InitializeComponent();
		NeverText.Text = "Non vengono mai toccati: " + string.Join(", ", ProfilePlan.NeverTouched) + ".";
	}

	public void OnShown()
	{
		string current = GameBox.Text;
		GameBox.ItemsSource = _store.Load().Select((GameProfile p) => p.Exe).ToList();
		GameBox.Text = current;
	}

	private async void Open_Click(object sender, RoutedEventArgs e)
	{
		string exe = GameProfileStore.Normalize(GameBox.Text ?? "");
		if (exe.Length == 0)
		{
			return;
		}
		// Un profilo già salvato si apre com'è; uno nuovo nasce con tutto spento.
		bool existed = _store.Load().Any((GameProfile p) => p.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
		_profile = _store.GetOrCreate(exe);
		ProfilePanel.Visibility = Visibility.Visible;
		ProfileTitle.Text = "Profilo di " + _profile.DisplayName;
		ProfileState.Text = existed ? "Profilo salvato: le tue scelte sono quelle che vedi." : "Profilo nuovo: tutto spento finché non scegli tu.";
		PowerCheck.IsChecked = _profile.Power;
		UpdatesCheck.IsChecked = _profile.PauseUpdates;
		RamCheck.IsChecked = _profile.BoostRam;
		ReopenCheck.IsChecked = _profile.Reopen;
		OnShown();
		GameBox.Text = exe;
		await Detect();
	}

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
			DetectStatus.Text = "Rilevazione non riuscita: " + ex.Message;
		}
	}

	private async Task DetectCore()
	{
		if (_profile == null)
		{
			return;
		}
		DetectButton.IsEnabled = false;
		DetectStatus.Text = "Rilevo (circa 1 secondo)…";
		string exe = _profile.Exe;
		(GameEnvironment env, List<GameCandidate> closeable, HashSet<string> running, string? scheme) = await Task.Run(() =>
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
			return (env, c, running, scheme);
		});
		_env = env;
		_closeable = closeable;
		_running = running;
		DetectButton.IsEnabled = true;
		DetectStatus.Text = "Rilevato alle " + DateTime.Now.ToString("HH:mm:ss") + (env.GameRunning ? " con il gioco aperto." : ": il gioco non è aperto.");
		string refresh = env.RefreshHz is int hz ? hz + " Hz" + (env.MaxRefreshHz is int max && max >= hz + ProfileAdvisor.MinRefreshGapHz ? " (il monitor arriva a " + max + " Hz)" : "") : GameEnvironment.NotVerified;
		if (env.MeasuredRefreshHz is double m)
		{
			refresh += ", misurata da Windows: " + m.ToString("0.##", CultureInfo.GetCultureInfo("it-IT")) + " Hz";
		}
		EnvList.ItemsSource = new List<EnvRow>
		{
			new EnvRow("Scheda video usata dal gioco", GameEnvironment.Show(env.GpuName)),
			new EnvRow("Preferenza grafica di Windows", GameEnvironment.Show(env.WindowsGpuPreference)),
			new EnvRow("Monitor", GameEnvironment.Show(env.MonitorName)),
			new EnvRow("Risoluzione", GameEnvironment.Show(env.Resolution)),
			new EnvRow("Frequenza effettiva", refresh),
			new EnvRow("VRR del monitor (G-SYNC / FreeSync)", GameEnvironment.Show(env.MonitorVrr)),
			new EnvRow("Opzione VRR di Windows", GameEnvironment.Show(env.WindowsVrrSetting))
		};
		EnvNotes.ItemsSource = env.Notes;

		List<Recommendation> advice = ProfileAdvisor.Advise(env, PerfSampler.Last, closeable, scheme, DateTime.Now);
		AdviceList.ItemsSource = advice;
		AdviceEmpty.Text = advice.Count == 0 ? ProfileAdvisor.NothingToDo + "." : "";
		AdviceEmpty.Visibility = advice.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

		var chosen = new HashSet<string>(_profile.CloseList, StringComparer.OrdinalIgnoreCase);
		_choices = closeable.Select((GameCandidate c) => new CloseChoice { Candidate = c, Chosen = chosen.Contains(c.Name) }).ToList();
		CloseList.ItemsSource = _choices;
		CloseEmpty.Visibility = _choices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		UpdatePlan();
	}

	/// <summary>Legge le scelte della pagina nel profilo. I programmi scelti ma non aperti adesso restano nel profilo.</summary>
	private void ReadChoices()
	{
		if (_profile == null)
		{
			return;
		}
		_profile.Power = PowerCheck.IsChecked == true;
		_profile.PauseUpdates = UpdatesCheck.IsChecked == true;
		_profile.BoostRam = RamCheck.IsChecked == true;
		_profile.Reopen = ReopenCheck.IsChecked == true;
		var shown = new HashSet<string>(_choices.Select((CloseChoice c) => c.Candidate.Name), StringComparer.OrdinalIgnoreCase);
		_profile.CloseList = _profile.CloseList.Where((string n) => !shown.Contains(n))
			.Concat(_choices.Where((CloseChoice c) => c.Chosen).Select((CloseChoice c) => c.Candidate.Name))
			.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
	}

	private void Option_Click(object sender, RoutedEventArgs e)
	{
		ReadChoices();
		UpdatePlan();
	}

	private ProfilePlan? UpdatePlan()
	{
		if (_profile == null)
		{
			return null;
		}
		ProfilePlan plan = ProfilePlan.Build(_profile, _closeable, _running);
		PlanList.ItemsSource = plan.IsEmpty ? new List<string> { "Niente: il profilo non cambia nulla." } : plan.Changes.Select((PlannedChange c) => "• " + c.Text).ToList();
		PlanSkipped.ItemsSource = plan.NotClosed.Select((string s) => "Non chiuso — " + s).ToList();
		ApplyButton.IsEnabled = !plan.IsEmpty && !GameMode.IsActive;
		return plan;
	}

	private void Save_Click(object sender, RoutedEventArgs e)
	{
		if (_profile == null)
		{
			return;
		}
		ReadChoices();
		_store.Save(_profile);
		ProfileState.Text = "Profilo salvato alle " + DateTime.Now.ToString("HH:mm") + ".";
		OnShown();
	}

	private void Delete_Click(object sender, RoutedEventArgs e)
	{
		if (_profile == null)
		{
			return;
		}
		if (MessageBox.Show(Window.GetWindow(this), "Eliminare il profilo di " + _profile.DisplayName + "?", "TurboPC", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		_store.Delete(_profile.Exe);
		_profile = null;
		ProfilePanel.Visibility = Visibility.Collapsed;
		GameBox.Text = "";
		OnShown();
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
		string text = "Applicando il profilo di " + _profile.DisplayName + ":\n\n" + string.Join("\n", plan.Changes.Select((PlannedChange c) => "• " + c.Text))
			+ (plan.NotClosed.Count > 0 ? "\n\nNon verranno chiusi: " + string.Join("; ", plan.NotClosed) : "")
			+ "\n\nI programmi con un documento da salvare non vengono chiusi a forza. Continuare?";
		if (MessageBox.Show(Window.GetWindow(this), text, "Applica profilo", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
		{
			return;
		}
		_store.Save(_profile);
		ApplyButton.IsEnabled = false;
		ApplyResult.Text = "Applico…";
		List<string> names = plan.ToClose.Select((GameCandidate c) => c.Name).ToList();
		string result = await GameMode.ActivateAsync(_profile.ToOptions(), names);
		ApplyResult.Text = "Modalità gioco: " + result + ". Per tornare com'era usa la pagina «Modalità gioco» o l'icona vicino all'orologio.";
		UpdatePlan();
	}
}
