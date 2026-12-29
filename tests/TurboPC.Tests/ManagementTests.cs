using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Scheda video e frequenza dello schermo nei profili: tutto simulato, niente registro né schermo veri.</summary>
public class ReversibleProfileTests : IDisposable
{
	private const string Exe = "D:\\giochi\\gioco.exe";

	private readonly FakeGameSystem _sys = new FakeGameSystem();

	private readonly IGameModeSystem _real = GameMode.Sys;

	public ReversibleProfileTests()
	{
		GameMode.ResetForTests();
		GameMode.Sys = _sys;
	}

	public void Dispose()
	{
		GameMode.ResetForTests();
		GameMode.Sys = _real;
	}

	private static GameModeOptions Options(bool gpu = true, bool refresh = true) => new GameModeOptions(false, false, false, true) { HighPerformanceGpuFor = gpu ? Exe : null, MaxRefresh = refresh };

	[Fact]
	public void Attiva_e_rimette_tutto_com_era()
	{
		GameMode.Activate(Options());
		Assert.Equal("GpuPreference=2;", _sys.GpuPreferences[Exe]);
		Assert.Equal(240, _sys.Screen!.Hz);
		GameModeState saved = _sys.SavedState!;
		Assert.Null(saved.GpuPreference!.Previous);
		Assert.Equal(60, saved.Refresh!.PreviousHz);
		GameMode.Deactivate();
		Assert.Empty(_sys.GpuPreferences);
		Assert.Equal(60, _sys.Screen!.Hz);
		Assert.Null(_sys.StateJson);
	}

	[Fact]
	public void Le_altre_opzioni_grafiche_del_gioco_restano()
	{
		_sys.GpuPreferences[Exe] = "SwapEffectUpgradeEnable=1;GpuPreference=1;";
		GameMode.Activate(Options(refresh: false));
		Assert.Equal("SwapEffectUpgradeEnable=1;GpuPreference=2;", _sys.GpuPreferences[Exe]);
		GameMode.Deactivate();
		Assert.Equal("SwapEffectUpgradeEnable=1;GpuPreference=1;", _sys.GpuPreferences[Exe]);
	}

	[Fact]
	public void Una_scelta_fatta_nel_frattempo_dall_utente_non_viene_sovrascritta()
	{
		GameMode.Activate(Options());
		_sys.GpuPreferences[Exe] = "GpuPreference=1;";
		_sys.Screen = _sys.Screen! with { Hz = 120 };
		GameMode.Deactivate();
		Assert.Equal("GpuPreference=1;", _sys.GpuPreferences[Exe]);
		Assert.Equal(120, _sys.Screen!.Hz);
		Assert.Null(_sys.StateJson);
	}

	[Fact]
	public void Niente_cambia_se_lo_stato_non_si_salva()
	{
		_sys.WritesBeforeFailure = 1;
		string text = GameMode.Activate(Options());
		Assert.Contains("Non riuscito", text);
		Assert.Empty(_sys.GpuPreferences);
		Assert.Equal(60, _sys.Screen!.Hz);
	}

	[Fact]
	public void Ripristino_non_riuscito_resta_in_attesa_e_si_riprova()
	{
		GameMode.Activate(Options());
		_sys.FailRefresh = true;
		_sys.FailGpuWrites = true;
		Assert.Contains("ripristino incompleto", GameMode.Deactivate());
		Assert.True(GameMode.RestorePending);
		Assert.Contains("frequenza dello schermo", GameMode.PendingText);
		Assert.Contains("scheda video", GameMode.PendingText);
		_sys.FailRefresh = false;
		_sys.FailGpuWrites = false;
		GameMode.Deactivate();
		Assert.False(GameMode.IsActive);
		Assert.Equal(60, _sys.Screen!.Hz);
		Assert.Empty(_sys.GpuPreferences);
	}

	[Fact]
	public void Schermo_gia_al_massimo_o_non_leggibile_non_si_tocca()
	{
		_sys.Screen = _sys.Screen! with { Hz = 239 };
		GameMode.Activate(Options(gpu: false));
		Assert.Empty(_sys.RefreshSet);
		GameMode.Deactivate();
		_sys.Screen = null;
		Assert.Contains("Non riuscito", GameMode.Activate(Options(gpu: false)));
		Assert.Empty(_sys.RefreshSet);
	}

	[Fact]
	public void Con_la_modalita_gioco_attiva_altrove_non_si_attiva()
	{
		_sys.BlockedReason = "già attiva";
		Assert.StartsWith("non attivata", GameMode.Activate(Options()));
		Assert.Null(_sys.StateJson);
		Assert.Equal(60, _sys.Screen!.Hz);
	}

	[Fact]
	public void Un_profilo_vecchio_resta_tutto_spento_e_l_anteprima_dice_cosa_cambia()
	{
		GameProfile p = JsonSerializer.Deserialize<GameProfile>("{\"Exe\":\"cod\",\"DisplayName\":\"C\u200B\u200BoD\",\"Power\":false,\"CloseList\":[]}")!;
		Assert.False(p.MaxRefresh || p.HighPerformanceGpu);
		Assert.True(ProfilePlan.Build(p, new List<GameCandidate>(), new HashSet<string>()).IsEmpty);
		Assert.Equal("CoD", GameChoices.Clean(p.DisplayName));
		p.MaxRefresh = true;
		p.HighPerformanceGpu = true;
		// Senza percorso la scheda video non si può scegliere: non compare e non si applica.
		ProfilePlan plan = ProfilePlan.Build(p, new List<GameCandidate>(), new HashSet<string>(), _sys.Screen);
		Assert.Contains("da 60 a 240 Hz", Assert.Single(plan.Changes).Text);
		Assert.Null(p.ToOptions().HighPerformanceGpuFor);
		p.ExePath = Exe;
		Assert.Equal(new[] { ProfileAction.GpuPreference, ProfileAction.RefreshRate }, ProfilePlan.Build(p, new List<GameCandidate>(), new HashSet<string>(), _sys.Screen).Changes.Select((PlannedChange c) => c.Action));
	}

	[Theory]
	[InlineData("sunshine", "C:\\Program Files\\Sunshine\\sunshine.exe")]
	[InlineData("Moonlight", "C:\\Program Files\\Moonlight Game Streaming\\Moonlight.exe")]
	[InlineData("gioco", "C:\\Program Files\\Sunshine\\sunshine.exe")]
	public void Un_profilo_non_cambia_la_scheda_video_di_Sunshine_e_Moonlight(string exe, string path)
	{
		var p = new GameProfile { Exe = exe, ExePath = path, HighPerformanceGpu = true };
		Assert.Null(p.ToOptions().HighPerformanceGpuFor);
		Assert.True(ProfilePlan.Build(p, new List<GameCandidate>(), new HashSet<string>()).IsEmpty);
		// Anche chiamando direttamente la modalità gioco.
		GameMode.Activate(new GameModeOptions(false, false, false, true) { HighPerformanceGpuFor = path });
		Assert.Empty(_sys.GpuPreferences);
	}

	[Theory]
	[InlineData("Sunshine")]
	[InlineData("sunshinesvc")]
	[InlineData("Moonlight")]
	public void Sunshine_e_Moonlight_non_si_possono_chiudere(string name)
	{
		var p = new GameProfile { Exe = "gioco", CloseList = { name } };
		ProfilePlan plan = ProfilePlan.Build(p, new[] { new GameCandidate { Name = name } }, new HashSet<string> { name });
		Assert.True(plan.IsEmpty);
		Assert.Contains("protetto", Assert.Single(plan.NotClosed));
	}
}

public class DriverVerificationTests
{
	private static readonly DateTime Now = new DateTime(2026, 12, 29);

	private static PnpDriver Dev(string id, string name, string cls, string provider, string version, params string[] hw) => new PnpDriver(id, name, cls, provider, version, new DateTime(2026, 1, 1), hw);

	private static readonly List<DriverGroup> Installed = DeviceInventory.Group(new[]
	{
		Dev("PCI\\1", "NVIDIA GeForce RTX 5070 Ti", "DISPLAY", "NVIDIA", "32.0.16.2147", "PCI\\VEN_10DE"),
		Dev("PCI\\2", "Realtek Audio", "MEDIA", "Realtek", "6.0.1.1", "HDAUDIO\\X"),
		Dev("PCI\\3", "AMD PSP", "SYSTEM", "Advanced Micro Devices, Inc.", "5.1.0.0", "PCI\\VEN_1022&DEV_1"),
		Dev("PCI\\4", "AMD GPIO", "SYSTEM", "Advanced Micro Devices, Inc.", "2.2.0.1", "PCI\\VEN_1022&DEV_2"),
		Dev("ROOT\\1", "Schermo virtuale", "DISPLAY", "Altri", "1.0.0.0", "ROOT\\V"),
		Dev("PCI\\5", "Controller standard", "HDC", "Microsoft", "10.0.0.1", "PCI\\Z")
	});

	private static UpdateCenter.NvidiaCheck Nv(string? latest, string? error = null) => new UpdateCenter.NvidiaCheck("RTX", "621.47", latest, "", "", error);

	private static DriverVerdict? V(Dictionary<string, DriverVerdict> r, string name) => r.GetValueOrDefault(Installed.First((DriverGroup g) => g.Name.StartsWith(name)).Key);

	[Fact]
	public void Gruppi_per_produttore_senza_driver_generici()
	{
		Assert.Equal(4, Installed.Count);
		DriverGroup amd = Installed.Single((DriverGroup g) => g.Provider.StartsWith("Advanced"));
		Assert.Equal(2, amd.Count);
		Assert.Equal("2.2.0.1, 5.1.0.0", amd.Version);
	}

	[Fact]
	public void Nvidia_dal_sito_ufficiale()
	{
		Assert.Equal(DriverStatus.UpToDate, V(DriverVerification.Evaluate(Installed, null, Nv("621.47"), Now), "NVIDIA")!.Status);
		DriverVerdict v = V(DriverVerification.Evaluate(Installed, null, Nv("625.10"), Now), "NVIDIA")!;
		Assert.Equal((DriverStatus.UpdateAvailable, "625.10", DriverVerification.NvidiaSource), (v.Status, v.Latest, v.Source));
	}

	[Fact]
	public void Fonte_non_raggiunta_vuol_dire_non_verificato()
	{
		Assert.Empty(DriverVerification.Evaluate(Installed, null, Nv(null, "offline"), Now));
	}

	[Fact]
	public void Windows_Update_che_tace_non_vuol_dire_aggiornato()
	{
		DriverVerdict v = V(DriverVerification.Evaluate(Installed, new List<UpdateItem>(), null, Now), "Realtek")!;
		Assert.Equal(DriverStatus.NothingOffered, v.Status);
		Assert.Null(v.Latest);
	}

	[Fact]
	public void Offerta_abbinata_per_ID_hardware_e_mai_piu_vecchia()
	{
		UpdateItem Offer(string hw, string title) => new UpdateItem { Source = UpdateSource.Driver, HardwareId = hw, Title = title, Date = new DateTime(2026, 6, 1) };
		var r = DriverVerification.Evaluate(Installed, new[] { Offer("hdaudio\\x", "Realtek - MEDIA - 6.0.9.9"), Offer("PCI\\ALTRO", "Boh - 99.0.0.0") }, null, Now);
		Assert.Equal((DriverStatus.UpdateAvailable, "6.0.9.9"), (V(r, "Realtek")!.Status, V(r, "Realtek")!.Latest));
		Assert.Equal(DriverStatus.NothingOffered, V(r, "NVIDIA")!.Status);
		Assert.Equal(DriverStatus.NothingOffered, V(DriverVerification.Evaluate(Installed, new[] { Offer("HDAUDIO\\X", "Realtek - MEDIA - 5.0.0.0") }, null, Now), "Realtek")!.Status);
		// I dispositivi virtuali (per esempio schermi creati da altri programmi) non si verificano.
		Assert.Null(V(r, "Schermo virtuale"));
	}

	[Theory]
	[InlineData("Advanced Micro Devices, Inc. - Display - 32.0.21044.64", "32.0.21044.64")]
	[InlineData("Intel Corporation - Bluetooth (2.0) - 23.40.0.2", "23.40.0.2")]
	[InlineData("Aggiornamento driver", null)]
	public void Versione_nel_titolo(string title, string? expected) => Assert.Equal(expected, DriverVerification.VersionInTitle(title));

	[Fact]
	public void L_esito_scade_se_il_driver_cambia()
	{
		using var dir = new TempDir();
		var store = new DriverVerdictStore(dir.File("d.json"));
		Dictionary<string, DriverVerdict> all = store.Merge(DriverVerification.Evaluate(Installed, null, Nv("621.47"), Now));
		DriverGroup g = Installed.First((DriverGroup x) => x.Name.StartsWith("NVIDIA"));
		Assert.NotNull(DriverVerdictStore.For(g, store.Load()));
		Assert.Null(DriverVerdictStore.For(g with { Version = "32.0.16.2510" }, all));
	}

	[Theory]
	[InlineData("@oem3.inf,%x%;Realtek Audio", "Realtek Audio")]
	[InlineData("NVIDIA", "NVIDIA")]
	[InlineData(null, "")]
	public void Nomi_del_registro(string? raw, string expected) => Assert.Equal(expected, DeviceInventory.Clean(raw));

	[Fact]
	public void Siti_ufficiali()
	{
		Assert.Equal("NVIDIA", DriverVerification.OfficialSite("NVIDIA", "ASUS")!.Value.Name);
		Assert.Equal("AMD", DriverVerification.OfficialSite("Advanced Micro Devices, Inc.", "ASUS")!.Value.Name);
		Assert.Equal("ASUS", DriverVerification.OfficialSite("Realtek", "ASUSTeK COMPUTER INC.")!.Value.Name);
		Assert.Null(DriverVerification.OfficialSite("Realtek", "Sconosciuto"));
		Assert.Null(DriverVerification.OfficialSite("Logitech", "ASUSTeK COMPUTER INC."));
	}
}

public class StabilityTests
{
	private static readonly DateTime Now = new DateTime(2026, 12, 29, 12, 0, 0);

	private static StabilityReport Build(DateTime? sys, DateTime? app, params StabilityEvent[] e) => StabilityReport.Build(e, 30, Now, sys, app);

	[Fact]
	public void Una_schermata_blu_si_conta_una_volta()
	{
		DateTime t = Now.AddDays(-2);
		StabilityReport r = Build(Now.AddDays(-60), Now.AddDays(-60),
			new StabilityEvent(t, StabilityKind.Bsod, ""), new StabilityEvent(t.AddSeconds(5), StabilityKind.PowerLoss, ""), new StabilityEvent(t.AddMinutes(1), StabilityKind.Bsod, "0x00000124"),
			new StabilityEvent(t.AddDays(1), StabilityKind.PowerLoss, ""), new StabilityEvent(t.AddDays(1).AddSeconds(3), StabilityKind.PowerLoss, ""));
		Assert.Equal(1, r.Count(StabilityKind.Bsod));
		Assert.Equal(1, r.Count(StabilityKind.PowerLoss));
		Assert.Equal("0x00000124", r.Events.Single((StabilityEvent e) => e.Kind == StabilityKind.Bsod).Detail);
		Assert.False(r.Partial);
	}

	[Fact]
	public void Registro_svuotato_o_illeggibile_si_dichiara()
	{
		StabilityReport r = Build(Now.AddDays(-14), null);
		Assert.True(r.Partial);
		Assert.Equal(14, r.CoveredDays(StabilityKind.Bsod), 3);
		Assert.Equal(0, r.Count(StabilityKind.Bsod));
		Assert.Null(r.Count(StabilityKind.AppCrash));
		Assert.Contains("partono dal 15/12/2026", r.Coverage);
		Assert.Contains("«Applicazioni» non leggibile", r.Coverage);
	}

	[Theory]
	[InlineData("Microsoft-Windows-Kernel-Power", 41, 1, "0", StabilityKind.PowerLoss)]
	[InlineData("Microsoft-Windows-Kernel-Power", 41, 1, "292", StabilityKind.Bsod)]
	[InlineData("Microsoft-Windows-WHEA-Logger", 18, 2, "", StabilityKind.Whea)]
	[InlineData("Microsoft-Windows-WHEA-Logger", 17, 3, "", StabilityKind.WheaCorrected)]
	[InlineData("Application Error", 1000, 2, "x.exe", StabilityKind.AppCrash)]
	[InlineData("Service Control Manager", 7000, 2, "", null)]
	[InlineData("Microsoft-Windows-Kernel-Power", 109, 4, "", null)]
	public void Classificazione(string provider, int id, int level, string p0, StabilityKind? expected) =>
		Assert.Equal(expected, StabilityReport.Classify(provider, id, level, (int i) => i == 0 ? p0 : ""));
}

public class DataBackupTests
{
	private static string Setup(TempDir dir)
	{
		string data = Directory.CreateDirectory(dir.File("dati")).FullName;
		Directory.CreateDirectory(Path.Combine(data, "lab"));
		File.WriteAllText(Path.Combine(data, "benchmark.json"), "{\"a\":1}");
		File.WriteAllText(Path.Combine(data, "lab", "prove.json"), "[]");
		File.WriteAllText(Path.Combine(data, "modalita-gioco.json"), "{}");
		return data;
	}

	[Fact]
	public void Copia_anteprima_e_ripristino()
	{
		using var dir = new TempDir();
		string data = Setup(dir);
		var b = new DataBackup(data);
		string zip = dir.File("copia.zip");
		Assert.Equal(2, b.Create(zip, "2.9.0"));
		using (ZipArchive z = ZipFile.OpenRead(zip))
		{
			Assert.DoesNotContain(z.Entries, (ZipArchiveEntry e) => e.FullName.Contains("modalita-gioco"));
		}
		File.WriteAllText(Path.Combine(data, "benchmark.json"), "{\"a\":2}");
		File.Delete(Path.Combine(data, "lab", "prove.json"));
		(BackupManifest m, List<RestoreItem> items) = b.Preview(zip);
		Assert.Equal("2.9.0", m.Version);
		Assert.Equal(new[] { RestoreAction.Replace, RestoreAction.Add }, items.Select((RestoreItem i) => i.Action));
		Assert.Equal("{\"a\":2}", File.ReadAllText(Path.Combine(data, "benchmark.json"))); // l'anteprima non tocca niente
		string safety = b.Restore(zip, "2.9.0");
		Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(data, "benchmark.json")));
		Assert.True(File.Exists(Path.Combine(data, "lab", "prove.json")));
		// Tornando alla copia di sicurezza si riottengono i dati di prima del ripristino.
		b.Restore(safety, "2.9.0");
		Assert.Equal("{\"a\":2}", File.ReadAllText(Path.Combine(data, "benchmark.json")));
	}

	[Theory]
	[InlineData("../fuori.json", "{}")]
	[InlineData("modalita-gioco.json", "{}")]
	[InlineData("benchmark.json", "{ rotto")]
	public void Copie_alterate_rifiutate_senza_toccare_i_dati(string name, string content)
	{
		using var dir = new TempDir();
		string data = Setup(dir);
		string zip = dir.File("x.zip");
		using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
		{
			using (var w = new StreamWriter(z.CreateEntry(name).Open()))
			{
				w.Write(content);
			}
			var m = new BackupManifest { Files = { [name] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content))) } };
			using var mw = new StreamWriter(z.CreateEntry("turbopc-backup.json").Open());
			mw.Write(JsonSerializer.Serialize(m));
		}
		Assert.Throws<InvalidDataException>(() => new DataBackup(data).Restore(zip, "x"));
		Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(data, "benchmark.json")));
		Assert.False(File.Exists(dir.File("fuori.json")));
	}

	[Fact]
	public void File_rovinato_o_non_zip()
	{
		using var dir = new TempDir();
		string data = Setup(dir);
		File.WriteAllText(dir.File("no.zip"), "ciao");
		Assert.Contains("archivio", Assert.Throws<InvalidDataException>(() => new DataBackup(data).Preview(dir.File("no.zip"))).Message);
		string zip = dir.File("c.zip");
		new DataBackup(data).Create(zip, "1");
		using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Update))
		{
			z.GetEntry("benchmark.json")!.Delete();
			using var w = new StreamWriter(z.CreateEntry("benchmark.json").Open());
			w.Write("{\"a\":9}");
		}
		Assert.Contains("rovinato", Assert.Throws<InvalidDataException>(() => new DataBackup(data).Preview(zip)).Message);
	}
}

public class PcReportTests
{
	[Fact]
	public void Il_rapporto_dice_cosa_non_e_verificato_e_non_contiene_dati_personali()
	{
		var g = DeviceInventory.Group(new[] { new PnpDriver("PCI\\1", "Rete", "NET", "Intel", "1.2.3.4", null, new[] { "PCI\\A" }) });
		string t = PcReport.Build("2.9.0", new[] { ("Processore", "CPU di prova") }, g, new Dictionary<string, DriverVerdict>(), StabilityReport.Build(Array.Empty<StabilityEvent>(), 30, DateTime.Now, null, DateTime.Now.AddDays(-40)), new List<SensorReading>(), DateTime.Now);
		Assert.Contains("1.2.3.4", t);
		Assert.Contains("non verificato", t);
		Assert.Contains("Schermate blu: non leggibile", t);
		Assert.Contains("Temperatura CPU: non disponibile", t);
		Assert.DoesNotContain(Environment.MachineName, t);
		Assert.DoesNotContain(Environment.UserName, t);
	}
}
