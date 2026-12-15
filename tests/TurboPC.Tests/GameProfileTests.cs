using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Profili per gioco: valori iniziali, preferenze salvate, anteprima, consigli. File solo in una cartella temporanea.</summary>
public class GameProfileTests : IDisposable
{
	private readonly string _dir = Path.Combine(Path.GetTempPath(), "turbopc-test-profili-" + Guid.NewGuid().ToString("N"));

	private readonly string _file;

	public GameProfileTests()
	{
		Directory.CreateDirectory(_dir);
		_file = Path.Combine(_dir, "profili-gioco.json");
	}

	public void Dispose()
	{
		try
		{
			Directory.Delete(_dir, recursive: true);
		}
		catch
		{
		}
	}

	private static GameCandidate Cand(string name) => new GameCandidate { Name = name, DisplayName = name, Kind = GameCloseKind.App, Pids = new List<int> { 1 }, Path = @"C:\Programmi\" + name + ".exe" };

	// ---------- Archivio ----------

	[Fact]
	public void Profilo_nuovo_ha_tutto_spento()
	{
		var store = new GameProfileStore(_file);
		GameProfile p = store.GetOrCreate("RainbowSix.exe");
		Assert.Equal("RainbowSix", p.Exe);
		Assert.False(p.BoostRam);
		Assert.False(p.PauseUpdates);
		Assert.False(p.Power);
		Assert.Empty(p.CloseList);
		Assert.True(ProfilePlan.Build(p, new[] { Cand("Discord") }, new HashSet<string> { "Discord" }).IsEmpty);
	}

	[Fact]
	public void Preferenze_salvate_non_vengono_sovrascritte()
	{
		var store = new GameProfileStore(_file);
		GameProfile p = store.GetOrCreate("RainbowSix");
		p.BoostRam = true;
		p.PauseUpdates = true;
		p.Reopen = false;
		p.CloseList = new List<string> { "Discord" };
		store.Save(p);
		string saved = File.ReadAllText(_file);

		// Riaprire il profilo (anche scritto in un altro modo) restituisce le scelte salvate e non riscrive il file.
		GameProfile again = new GameProfileStore(_file).GetOrCreate("\"C:\\Giochi\\RainbowSix.EXE\"");
		Assert.True(again.BoostRam);
		Assert.True(again.PauseUpdates);
		Assert.False(again.Reopen);
		Assert.Equal(new[] { "Discord" }, again.CloseList);
		Assert.Equal(saved, File.ReadAllText(_file));
	}

	[Fact]
	public void Salvare_un_profilo_non_tocca_gli_altri()
	{
		var store = new GameProfileStore(_file);
		GameProfile r6 = store.GetOrCreate("RainbowSix");
		r6.Power = true;
		store.Save(r6);
		GameProfile cs = store.GetOrCreate("cs2");
		cs.BoostRam = true;
		store.Save(cs);

		List<GameProfile> all = store.Load();
		Assert.Equal(2, all.Count);
		Assert.True(all.Single((GameProfile p) => p.Exe == "RainbowSix").Power);
		Assert.False(all.Single((GameProfile p) => p.Exe == "RainbowSix").BoostRam);
		Assert.True(all.Single((GameProfile p) => p.Exe == "cs2").BoostRam);

		store.Delete("cs2.exe");
		Assert.Equal("RainbowSix", store.Load().Single().Exe);
		Assert.Equal(new[] { "profili-gioco.json" }, Directory.GetFiles(_dir).Select(Path.GetFileName)); // nessun altro file
	}

	[Fact]
	public void File_dei_profili_rovinato_non_blocca()
	{
		File.WriteAllText(_file, "[ { rovinato");
		var store = new GameProfileStore(_file);
		Assert.Empty(store.Load());
		Assert.False(store.GetOrCreate("RainbowSix").BoostRam);
	}

	// ---------- Anteprima ----------

	[Fact]
	public void Anteprima_elenca_modifiche_e_programmi_da_chiudere()
	{
		var p = new GameProfile { Exe = "RainbowSix", Power = true, PauseUpdates = true, BoostRam = true, Reopen = true, CloseList = new List<string> { "Discord", "Spotify" } };
		ProfilePlan plan = ProfilePlan.Build(p, new[] { Cand("Discord"), Cand("Spotify"), Cand("Chrome") }, new HashSet<string> { "Discord", "Spotify", "Chrome" });
		Assert.Equal(new[] { ProfileAction.PowerPlan, ProfileAction.PauseUpdates, ProfileAction.BoostRam, ProfileAction.CloseApps }, plan.Changes.Select((PlannedChange c) => c.Action));
		Assert.Equal(new[] { "Discord", "Spotify" }, plan.ToClose.Select((GameCandidate c) => c.Name)); // Chrome non scelto: non si chiude
		Assert.Contains("riaperti alla fine", plan.Changes.Last().Text);
	}

	[Fact]
	public void Anteprima_esclude_protetti_non_aperti_e_non_chiudibili()
	{
		var p = new GameProfile { Exe = "RainbowSix", CloseList = new List<string> { "sunshine", "tailscale-ipn", "WaveLink", "StreamDeck", "Steam", "Spotify", "Chrome" } };
		// Sunshine aperto e (per errore) nell'elenco dei chiudibili: resta protetto comunque.
		ProfilePlan plan = ProfilePlan.Build(p, new[] { Cand("sunshine") }, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "sunshine", "Steam", "Chrome" });
		Assert.Empty(plan.ToClose);
		Assert.True(plan.IsEmpty);
		Assert.Equal(5, plan.NotClosed.Count((string s) => s.Contains("protetto"))); // anche Steam: chiuderlo chiuderebbe il gioco
		Assert.Contains(plan.NotClosed, (string s) => s == "Spotify: non aperto ora");
		Assert.Contains(plan.NotClosed, (string s) => s == "Chrome: aperto ma non chiudibile in sicurezza");
	}

	[Fact]
	public void Un_profilo_non_puo_toccare_Defender_firewall_o_Integrita_della_memoria()
	{
		string[] forbidden = { "defender", "firewall", "integrity", "integrita", "hvci", "antivirus", "smartscreen", "vbs" };
		bool Bad(string s) => forbidden.Any((string f) => s.Contains(f, StringComparison.OrdinalIgnoreCase));

		// Le uniche azioni possibili.
		Assert.DoesNotContain(Enum.GetNames<ProfileAction>(), Bad);
		// Né il profilo né il sistema della modalità gioco hanno un'opzione o un metodo per queste protezioni.
		Assert.DoesNotContain(typeof(GameProfile).GetProperties().Select((PropertyInfo x) => x.Name), Bad);
		Assert.DoesNotContain(typeof(IGameModeSystem).GetMethods().Select((MethodInfo m) => m.Name), Bad);
		Assert.DoesNotContain(typeof(GameModeOptions).GetProperties().Select((PropertyInfo x) => x.Name), Bad);
		// Anche con tutto acceso, l'anteprima non le nomina.
		var all = new GameProfile { Exe = "x", Power = true, PauseUpdates = true, BoostRam = true, CloseList = new List<string> { "Discord" } };
		ProfilePlan plan = ProfilePlan.Build(all, new[] { Cand("Discord") }, new HashSet<string> { "Discord" });
		Assert.DoesNotContain(plan.Changes.Select((PlannedChange c) => c.Text), Bad);
		Assert.Contains("Microsoft Defender", ProfilePlan.NeverTouched);
	}

	// ---------- Consigli ----------

	private static PerfReport Report(DateTime start, bool canAttribute, params AppUsage[] apps) => new PerfReport
	{
		Start = start,
		Duration = TimeSpan.FromSeconds(30),
		CanAttribute = canAttribute,
		Apps = apps.ToList()
	};

	private static readonly DateTime Now = new DateTime(2026, 12, 14, 21, 0, 0);

	[Fact]
	public void Senza_problemi_misurati_nessun_intervento()
	{
		Assert.Empty(ProfileAdvisor.Advise(null, null, Array.Empty<GameCandidate>(), null, Now));
		var env = new GameEnvironment { RefreshHz = 144, MaxRefreshHz = 144, GpuMeasured = true, GpuName = "RTX 4070", HasDedicatedGpu = true };
		var report = Report(Now.AddMinutes(-10), true, new AppUsage("Discord", null, 1, 1.0, 0, true));
		Assert.Empty(ProfileAdvisor.Advise(env, report, new[] { Cand("Discord") }, "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Now));
		Assert.Equal("Nessun intervento consigliato", ProfileAdvisor.NothingToDo);
	}

	[Fact]
	public void Consiglia_di_chiudere_solo_con_una_misura_attendibile_e_recente()
	{
		var heavy = new AppUsage("Discord", null, 3, 12.0, 0, true);
		Recommendation r = ProfileAdvisor.Advise(null, Report(Now.AddMinutes(-10), true, heavy), new[] { Cand("Discord") }, null, Now).Single();
		Assert.Contains("Discord", r.Text);
		Assert.Contains("12", r.Evidence);

		Assert.Empty(ProfileAdvisor.Advise(null, Report(Now.AddHours(-3), true, heavy), new[] { Cand("Discord") }, null, Now));   // vecchia
		Assert.Empty(ProfileAdvisor.Advise(null, Report(Now.AddMinutes(-10), false, heavy), new[] { Cand("Discord") }, null, Now)); // non attendibile
		Assert.Empty(ProfileAdvisor.Advise(null, Report(Now.AddMinutes(-10), true, new AppUsage("sunshine", null, 1, 30, 0, false)), Array.Empty<GameCandidate>(), null, Now)); // non chiudibile
	}

	[Fact]
	public void Consigli_su_monitor_scheda_video_e_risparmio_energia()
	{
		var env = new GameEnvironment { MonitorName = "LG", RefreshHz = 60, MaxRefreshHz = 165, GpuMeasured = true, GpuIsIntegrated = true, HasDedicatedGpu = true, GpuName = "Intel UHD" };
		List<Recommendation> list = ProfileAdvisor.Advise(env, null, Array.Empty<GameCandidate>(), "a1841308-3541-4fab-bc81-f71556f20b4a", Now);
		Assert.Equal(3, list.Count);
		Assert.Contains(list, (Recommendation r) => r.Text.Contains("165 Hz"));
		Assert.Contains(list, (Recommendation r) => r.Text.Contains("scheda video dedicata"));
		Assert.Contains(list, (Recommendation r) => r.Evidence.Contains("Risparmio di energia"));
	}

	[Fact]
	public void Dati_non_verificati_non_producono_consigli()
	{
		// Gioco chiuso: niente scheda misurata, frequenza sconosciuta.
		var env = new GameEnvironment { GameRunning = false, HasDedicatedGpu = true, GpuIsIntegrated = false };
		Assert.Empty(ProfileAdvisor.Advise(env, null, Array.Empty<GameCandidate>(), null, Now));
		Assert.Equal("non verificato", GameEnvironment.Show(env.GpuName));
		Assert.Equal("non verificato", GameEnvironment.Show(env.MonitorVrr));
	}

	// ---------- Rilevazione ----------

	[Fact]
	public void Scheda_video_scelta_in_base_all_uso()
	{
		Assert.Null(GameEnvironmentProbe.PickAdapter(new Dictionary<long, double>()));
		Assert.Null(GameEnvironmentProbe.PickAdapter(new Dictionary<long, double> { [1] = 0.2 }));
		Assert.Equal(2L, GameEnvironmentProbe.PickAdapter(new Dictionary<long, double> { [1] = 3, [2] = 70 })!.Value.luid);
	}

	[Fact]
	public void Rilevazione_con_gioco_chiuso_dice_non_verificato()
	{
		// Sola lettura: nessun processo con questo nome, quindi niente scheda video e un avviso chiaro.
		GameEnvironment env = GameEnvironmentProbe.Probe("gioco-inesistente-turbopc-test");
		Assert.False(env.GameRunning);
		Assert.Null(env.GpuName);
		Assert.False(env.GpuMeasured);
		Assert.Null(env.MonitorVrr);
		Assert.Contains(env.Notes, (string n) => n.Contains("non è aperto"));
	}

	[Theory]
	[InlineData(59, 60, false)]
	[InlineData(143, 144, false)]
	[InlineData(60, 144, true)]
	[InlineData(144, 165, true)]
	public void Frequenza_arrotondata_non_e_un_problema(int hz, int max, bool advice)
	{
		var env = new GameEnvironment { MonitorName = "LG", RefreshHz = hz, MaxRefreshHz = max };
		Assert.Equal(advice, ProfileAdvisor.Advise(env, null, Array.Empty<GameCandidate>(), null, Now).Count == 1);
	}

	[Fact]
	public void Aprire_un_profilo_nuovo_non_scrive_niente()
	{
		var store = new GameProfileStore(_file);
		Assert.Null(store.Find("RainbowSix"));
		GameProfile p = GameProfileStore.New("RainbowSix.exe", "Rainbow Six Siege");
		Assert.Equal("RainbowSix", p.Exe);
		Assert.Equal("Rainbow Six Siege", p.DisplayName);
		Assert.False(p.BoostRam || p.PauseUpdates || p.Power);
		Assert.False(File.Exists(_file)); // si salva solo alla prima scelta
		store.Save(p);
		Assert.NotNull(store.Find("RAINBOWSIX.exe"));
	}

	[Fact]
	public void Elenco_dei_giochi_profili_e_finestre_aperte()
	{
		var saved = new[] { new GameProfile { Exe = "RainbowSix", DisplayName = "RainbowSix" }, new GameProfile { Exe = "cs2", DisplayName = "cs2" } };
		var windows = new[]
		{
			("RainbowSix", "Rainbow Six Siege"),
			("explorer", "Esplora file"),
			("steam", "Steam"),          // launcher: protetto, non è il gioco
			("sunshine", "Sunshine"),    // protetto
			("Valorant", "VALORANT"),
			("Valorant", "VALORANT"),    // stesso programma due volte
			("TurboPC", "TurboPC")
		};
		List<GameChoice> list = GameChoices.Build(saved, windows);
		Assert.Equal(new[] { "RainbowSix", "Valorant", "cs2" }, list.Select((GameChoice c) => c.Exe));
		Assert.Contains("Rainbow Six Siege", list[0].Label);
		Assert.Contains("profilo salvato, aperto adesso", list[0].Label);
		Assert.True(list[1].Running && !list[1].Saved);
		Assert.True(list[2].Saved && !list[2].Running);
	}

	[Fact]
	public void Scelta_automatica_solo_senza_dubbi()
	{
		GameChoice Open(string n) => new GameChoice(n, n, false, true);
		GameChoice Saved(string n, bool running) => new GameChoice(n, n, true, running);
		// Due programmi aperti senza profilo (per esempio Discord e un editor): non sceglie.
		Assert.Null(GameChoices.AutoPick(new[] { Open("Discord"), Open("Code") }));
		Assert.Equal("RainbowSix", GameChoices.AutoPick(new[] { Open("RainbowSix") })!.Exe);
		// Un profilo salvato con il gioco aperto vince sugli altri programmi aperti.
		Assert.Equal("cs2", GameChoices.AutoPick(new[] { Saved("cs2", true), Open("Discord"), Open("Code") })!.Exe);
		// Niente aperto: l'unico profilo salvato; con due profili non sceglie.
		Assert.Equal("cs2", GameChoices.AutoPick(new[] { Saved("cs2", false) })!.Exe);
		Assert.Null(GameChoices.AutoPick(new[] { Saved("cs2", false), Saved("RainbowSix", false) }));
		Assert.Null(GameChoices.AutoPick(new[] { Saved("cs2", false), Open("Discord"), Open("Code") }));
		Assert.Null(GameChoices.AutoPick(Array.Empty<GameChoice>()));
	}
}
