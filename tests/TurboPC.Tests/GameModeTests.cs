using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TurboPC.Core;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TurboPC.Tests;

/// <summary>Simulazione del PC per la modalità gioco: niente registro, powercfg o programmi veri.</summary>
internal sealed class FakeGameSystem : IGameModeSystem
{
	public string? StateJson;
	public bool FailWrites;
	public int WritesBeforeFailure = -1; // se >= 0, dopo questo numero di scritture riuscite le successive falliscono

	public string ActiveScheme = "aaaaaaaa-0000-0000-0000-000000000001";
	public string? FastestName = "Prestazioni eccellenti";
	public bool FailSetScheme;
	public int SetSchemeCalls;

	public Dictionary<string, string?> Registry = new Dictionary<string, string?>();
	public bool FailRegistryWrites;
	public int RegistryWrites;

	public List<GameCandidate> Running = new List<GameCandidate>();
	public Dictionary<string, CloseResult> CloseResults = new Dictionary<string, CloseResult>();
	public List<string> Closed = new List<string>();
	public List<string> Started = new List<string>();
	public List<string> Log = new List<string>();

	public DateTime BootTime { get; set; } = new DateTime(2026, 12, 14, 8, 0, 0);

	public GameModeOptions Options { get; set; } = new GameModeOptions(true, true, false, true);

	public string? ReadState() => StateJson;

	public bool WriteState(string? json)
	{
		if (FailWrites || WritesBeforeFailure == 0)
		{
			return false;
		}
		if (WritesBeforeFailure > 0)
		{
			WritesBeforeFailure--;
		}
		StateJson = json;
		return true;
	}

	public GameModeState? SavedState => StateJson == null ? null : JsonSerializer.Deserialize<GameModeState>(StateJson);

	public string? GetActivePowerScheme() => ActiveScheme;

	public bool SetActivePowerScheme(string guid)
	{
		SetSchemeCalls++;
		if (FailSetScheme)
		{
			return false;
		}
		ActiveScheme = guid;
		return true;
	}

	public string? ActivateFastestPowerScheme()
	{
		if (FastestName == null)
		{
			return null;
		}
		ActiveScheme = "ffffffff-0000-0000-0000-00000000000f";
		return FastestName;
	}

	public string? GetPauseValue(string name) => Registry.TryGetValue(name, out string? v) ? v : null;

	public void SetPauseValue(string name, string value)
	{
		if (FailRegistryWrites)
		{
			throw new UnauthorizedAccessException("simulato");
		}
		RegistryWrites++;
		Registry[name] = value;
	}

	public void DeletePauseValue(string name)
	{
		if (FailRegistryWrites)
		{
			throw new UnauthorizedAccessException("simulato");
		}
		RegistryWrites++;
		Registry.Remove(name);
	}

	public Dictionary<string, string> GpuPreferences = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
	public bool FailGpuWrites;
	public string? BlockedReason;

	public string? Blocked => BlockedReason;

	public string? GetGpuPreference(string exePath) => GpuPreferences.TryGetValue(exePath, out string? v) ? v : null;

	public void SetGpuPreference(string exePath, string? value)
	{
		if (FailGpuWrites)
		{
			throw new UnauthorizedAccessException("simulato");
		}
		if (value == null)
		{
			GpuPreferences.Remove(exePath);
		}
		else
		{
			GpuPreferences[exePath] = value;
		}
	}

	public DisplayModeInfo? Screen = new DisplayModeInfo("SCHERMO1", 2560, 1440, 60, 240);
	public bool FailRefresh;
	public List<int> RefreshSet = new List<int>();

	public DisplayModeInfo? GetDisplayMode(string? device = null) => Screen;

	public bool SetRefresh(string device, int width, int height, int hz)
	{
		if (FailRefresh)
		{
			return false;
		}
		RefreshSet.Add(hz);
		Screen = Screen! with { Hz = hz };
		return true;
	}

	public List<string>? LastCloseNames;

	public List<GameCandidate> RunningToClose(IReadOnlyCollection<string>? names = null)
	{
		LastCloseNames = names?.ToList();
		return names == null ? Running.ToList() : Running.Where((GameCandidate c) => names.Contains(c.Name, StringComparer.OrdinalIgnoreCase)).ToList();
	}

	public CloseResult Close(GameCandidate program)
	{
		CloseResult r = CloseResults.TryGetValue(program.Name, out CloseResult x) ? x : CloseResult.Closed;
		if (r == CloseResult.Closed)
		{
			Closed.Add(program.Name);
		}
		return r;
	}

	public bool Start(string exePath)
	{
		Started.Add(exePath);
		return true;
	}

	public long BoostRam() => 0;

	void IGameModeSystem.Log(string text) => Log.Add(text);
}

public class GameModeTests : IDisposable
{
	private readonly FakeGameSystem _sys = new FakeGameSystem();
	private readonly IGameModeSystem _real = GameMode.Sys;

	public GameModeTests()
	{
		GameMode.ResetForTests();
		GameMode.Sys = _sys;
		// Valori di partenza: una pausa scaduta impostata dall'utente in passato, il resto assente.
		_sys.Registry["PauseUpdatesStartTime"] = "2020-01-01T00:00:00Z";
		_sys.Registry["PauseUpdatesExpiryTime"] = "2020-01-08T00:00:00Z";
		_sys.Running.Add(new GameCandidate { Name = "OneDrive", DisplayName = "OneDrive", Kind = GameCloseKind.Suggested, Pids = new List<int> { 10 }, Path = @"C:\Programmi\OneDrive.exe" });
	}

	public void Dispose()
	{
		GameMode.ResetForTests();
		GameMode.Sys = _real;
	}

	private const string Original = "aaaaaaaa-0000-0000-0000-000000000001";

	[Fact]
	public void Ripristino_riuscito_rimette_tutto_e_cancella_lo_stato()
	{
		GameMode.Activate();
		Assert.True(GameMode.IsActive);
		Assert.NotEqual(Original, _sys.ActiveScheme);
		Assert.NotEqual("2020-01-08T00:00:00Z", _sys.Registry["PauseUpdatesExpiryTime"]);
		Assert.Equal(new[] { "OneDrive" }, _sys.Closed);

		string text = GameMode.Deactivate();

		Assert.False(GameMode.IsActive);
		Assert.Null(_sys.StateJson); // stato eliminato
		Assert.Equal(Original, _sys.ActiveScheme);
		Assert.Equal("2020-01-01T00:00:00Z", _sys.Registry["PauseUpdatesStartTime"]);
		Assert.Equal("2020-01-08T00:00:00Z", _sys.Registry["PauseUpdatesExpiryTime"]);
		Assert.False(_sys.Registry.ContainsKey("PauseQualityUpdatesEndTime")); // non c'era: tolto
		Assert.Equal(new[] { @"C:\Programmi\OneDrive.exe" }, _sys.Started);
		Assert.DoesNotContain("incompleto", text);
	}

	[Fact]
	public void Se_lo_stato_non_si_salva_non_attiva_niente()
	{
		_sys.FailWrites = true;

		string text = GameMode.Activate();

		Assert.False(GameMode.IsActive);
		Assert.Contains("non attivata", text);
		Assert.Equal(Original, _sys.ActiveScheme);
		Assert.Equal(0, _sys.RegistryWrites);
		Assert.Empty(_sys.Closed);
	}

	[Fact]
	public void Se_lo_stato_non_si_salva_prima_di_un_passo_quel_passo_non_si_fa()
	{
		_sys.WritesBeforeFailure = 1; // riesce solo il primo salvataggio (inizio), poi più nulla

		GameMode.Activate();

		Assert.Equal(Original, _sys.ActiveScheme); // piano non cambiato
		Assert.Equal(0, _sys.RegistryWrites);       // pausa non messa
		Assert.Empty(_sys.Closed);                  // programma non chiuso
	}

	[Fact]
	public void Errore_parziale_conserva_solo_le_operazioni_da_rifare_e_poi_il_nuovo_tentativo_completa()
	{
		GameMode.Activate();
		_sys.FailSetScheme = true;

		string first = GameMode.Deactivate();

		// Il piano non è tornato: lo stato resta, ma solo con il piano.
		Assert.True(GameMode.IsActive);
		Assert.True(GameMode.RestorePending);
		Assert.Contains("ripristino incompleto", first);
		GameModeState saved = _sys.SavedState!;
		Assert.Equal(Original, saved.PreviousPowerScheme);
		Assert.False(saved.PausedUpdates);
		Assert.Empty(saved.Closed);
		Assert.True(saved.RestoreIncomplete);
		Assert.Equal("2020-01-08T00:00:00Z", _sys.Registry["PauseUpdatesExpiryTime"]); // la pausa invece è già tolta
		Assert.Single(_sys.Started); // riaperto una volta

		int registryWritesAfterFirst = _sys.RegistryWrites;
		_sys.FailSetScheme = false;

		string second = GameMode.Deactivate(); // «Riprova ripristino»

		Assert.False(GameMode.IsActive);
		Assert.Null(_sys.StateJson);
		Assert.Equal(Original, _sys.ActiveScheme);
		Assert.Equal(registryWritesAfterFirst, _sys.RegistryWrites); // la pausa, già ripristinata, non si rifà
		Assert.Single(_sys.Started); // i programmi non si riaprono una seconda volta
		Assert.Contains(_sys.Log, (string l) => l.StartsWith("Ripristino completato"));
		Assert.DoesNotContain("incompleto", second);
	}

	[Fact]
	public void Errore_sulla_pausa_resta_in_sospeso_e_non_ripete_il_piano()
	{
		GameMode.Activate();
		_sys.FailRegistryWrites = true;

		GameMode.Deactivate();

		Assert.True(GameMode.RestorePending);
		GameModeState saved = _sys.SavedState!;
		Assert.Null(saved.PreviousPowerScheme); // il piano è già tornato
		Assert.True(saved.PausedUpdates);
		Assert.Equal("2020-01-08T00:00:00Z", saved.PreviousPause["PauseUpdatesExpiryTime"]);
		int schemeCalls = _sys.SetSchemeCalls;

		_sys.FailRegistryWrites = false;
		GameMode.Deactivate();

		Assert.False(GameMode.IsActive);
		Assert.Equal(schemeCalls, _sys.SetSchemeCalls); // il piano non viene reimpostato di nuovo
		Assert.Equal("2020-01-08T00:00:00Z", _sys.Registry["PauseUpdatesExpiryTime"]);
	}

	[Fact]
	public void Ripristino_incompleto_sopravvive_al_riavvio_di_TurboPC()
	{
		GameMode.Activate();
		_sys.FailSetScheme = true;
		GameMode.Deactivate();
		string json = _sys.StateJson!;

		// TurboPC si riapre dopo un riavvio del PC: prova di nuovo da solo, senza riaprire programmi.
		GameMode.ResetForTests();
		_sys.StateJson = json;
		_sys.BootTime = _sys.BootTime.AddHours(5);
		_sys.FailSetScheme = false;
		string? text = GameMode.LoadAsync().GetAwaiter().GetResult();

		Assert.NotNull(text);
		Assert.False(GameMode.IsActive);
		Assert.Equal(Original, _sys.ActiveScheme);
		Assert.Single(_sys.Started);
	}

	[Fact]
	public void Non_si_puo_riattivare_finche_il_ripristino_e_incompleto()
	{
		GameMode.Activate();
		_sys.FailSetScheme = true;
		GameMode.Deactivate();
		int closedBefore = _sys.Closed.Count;

		string text = GameMode.Activate();

		Assert.Contains("ripristino", text);
		Assert.Equal(closedBefore, _sys.Closed.Count);
	}

	[Fact]
	public void Errore_nello_scrivere_la_pausa_annulla_quanto_scritto()
	{
		_sys.FailRegistryWrites = true;

		string text = GameMode.Activate();

		Assert.Contains("pausa degli aggiornamenti", text);
		// La pausa non si è potuta mettere né togliere: resta da ripristinare alla disattivazione.
		Assert.True(_sys.SavedState!.PausedUpdates);
		_sys.FailRegistryWrites = false;
		GameMode.Deactivate();
		Assert.False(GameMode.IsActive);
		Assert.Equal("2020-01-08T00:00:00Z", _sys.Registry["PauseUpdatesExpiryTime"]);
	}

	[Fact]
	public void App_che_chiede_di_salvare_resta_aperta_e_non_viene_riaperta()
	{
		_sys.Running.Add(new GameCandidate { Name = "Word", DisplayName = "Word", Kind = GameCloseKind.App, Pids = new List<int> { 20 }, Path = @"C:\Programmi\Word.exe" });
		_sys.CloseResults["Word"] = CloseResult.AsksToSave;

		string text = GameMode.Activate();

		Assert.Contains("Word (chiede di salvare)", text);
		Assert.DoesNotContain(@"C:\Programmi\Word.exe", _sys.SavedState!.Closed);
		GameMode.Deactivate();
		Assert.DoesNotContain(@"C:\Programmi\Word.exe", _sys.Started);
	}

	[Fact]
	public void Piano_attuale_illeggibile_non_viene_cambiato()
	{
		_sys.ActiveScheme = null!;

		string text = GameMode.Activate();

		Assert.Contains("piano energetico", text);
		Assert.Null(_sys.SavedState!.PreviousPowerScheme);
		Assert.Equal(0, _sys.SetSchemeCalls);
	}

	[Fact]
	public void Profilo_usa_le_sue_scelte_e_i_suoi_programmi_e_non_le_impostazioni_generali()
	{
		_sys.Running.Add(new GameCandidate { Name = "Discord", DisplayName = "Discord", Kind = GameCloseKind.App, Pids = new List<int> { 30 }, Path = @"C:\Programmi\Discord.exe" });
		// Profilo: solo piano energetico, niente pausa aggiornamenti, chiude solo Discord e non lo riapre.
		var profile = new GameModeOptions(Power: true, PauseUpdates: false, BoostRam: false, Reopen: false);

		GameMode.Activate(profile, new[] { "Discord" });

		Assert.Equal(new[] { "Discord" }, _sys.LastCloseNames);
		Assert.Equal(new[] { "Discord" }, _sys.Closed);
		Assert.Equal("2020-01-08T00:00:00Z", _sys.Registry["PauseUpdatesExpiryTime"]); // pausa non toccata
		Assert.Equal(0, _sys.RegistryWrites);
		Assert.NotEqual(Original, _sys.ActiveScheme);

		GameMode.Deactivate();
		Assert.Equal(Original, _sys.ActiveScheme);
		Assert.Empty(_sys.Started); // «riapri» spento nel profilo: anche se nelle impostazioni generali è acceso
	}

	[Fact]
	public void Profilo_con_riapri_acceso_riapre_anche_se_le_impostazioni_generali_lo_hanno_spento()
	{
		_sys.Options = new GameModeOptions(true, true, false, Reopen: false);
		GameMode.Activate(new GameModeOptions(false, false, false, Reopen: true), new[] { "OneDrive" });
		GameMode.Deactivate();
		Assert.Equal(new[] { @"C:\Programmi\OneDrive.exe" }, _sys.Started);
		Assert.Equal(0, _sys.SetSchemeCalls);
	}
}
