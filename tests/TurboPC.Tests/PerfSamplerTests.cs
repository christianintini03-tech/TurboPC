using System;
using System.Collections.Generic;
using System.Linq;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Diagnosi «Cosa rallenta il PC» con fotografie finte: nessun processo vero letto.</summary>
public class PerfSamplerTests
{
	private static readonly DateTime T0 = new DateTime(2026, 12, 14, 21, 0, 0);

	private static ProcSnapshot P(int pid, string name, double cpuSec, ulong io = 0, DateTime? start = null, bool readable = true)
		=> new ProcSnapshot(pid, name, @"C:\Programmi\" + name + ".exe", start ?? T0.AddHours(-1), readable ? TimeSpan.FromSeconds(cpuSec) : null, readable ? io : null);

	/// <summary>Due fotografie a distanza di «seconds» su un PC con 4 processori logici. busyPercent è il carico totale del PC.</summary>
	private static (SystemSnapshot A, SystemSnapshot B) Pair(double seconds, double? busyPercent, ProcSnapshot[] before, ProcSnapshot[] after)
	{
		const int cpus = 4;
		TimeSpan total = TimeSpan.FromSeconds(seconds * cpus);
		TimeSpan? busy = busyPercent.HasValue ? TimeSpan.FromSeconds(seconds * cpus * busyPercent.Value / 100.0) : null;
		var a = new SystemSnapshot(T0, busyPercent.HasValue ? TimeSpan.Zero : null, busyPercent.HasValue ? TimeSpan.Zero : null, before);
		var b = new SystemSnapshot(T0.AddSeconds(seconds), busy, busyPercent.HasValue ? total : null, after);
		return (a, b);
	}

	private static PerfReport Run(double seconds, double? busy, ProcSnapshot[] before, ProcSnapshot[] after, IEnumerable<StartupEntry>? startup = null, DiskActivity? disk = null)
	{
		(SystemSnapshot a, SystemSnapshot b) = Pair(seconds, busy, before, after);
		return PerfSampler.Analyze(a, b, 4, startup ?? Array.Empty<StartupEntry>(), disk ?? new DiskActivity(10, 1000));
	}

	[Fact]
	public void Misura_troppo_breve_non_attribuisce()
	{
		PerfReport r = Run(5, 90, new[] { P(10, "Gioco", 0) }, new[] { P(10, "Gioco", 18) });
		Assert.False(r.CanAttribute);
		Assert.Contains("troppo breve", r.Verdict);
		Assert.Equal(TimeSpan.FromSeconds(5), r.Duration);
		Assert.Equal(T0, r.Start);
	}

	[Fact]
	public void Cpu_totale_non_leggibile_non_attribuisce()
	{
		PerfReport r = Run(30, null, new[] { P(10, "Gioco", 0) }, new[] { P(10, "Gioco", 60) });
		Assert.False(r.CanAttribute);
		Assert.Null(r.TotalCpuPercent);
		Assert.Contains("Non è stato possibile leggere", r.Verdict);
		Assert.Single(r.Apps); // i dati dei singoli programmi restano visibili
	}

	[Fact]
	public void Pc_poco_carico_non_attribuisce()
	{
		PerfReport r = Run(30, 8, new[] { P(10, "Chrome", 0) }, new[] { P(10, "Chrome", 6) });
		Assert.False(r.CanAttribute);
		Assert.Contains("poco carico", r.Verdict);
	}

	[Fact]
	public void Molta_cpu_non_leggibile_non_attribuisce_e_lo_dice()
	{
		// PC all'80%, ma i processi leggibili spiegano solo il 25%: il resto viene da processi protetti.
		var before = new[] { P(10, "Chrome", 0), P(20, "Antivirus", 0, readable: false) };
		var after = new[] { P(10, "Chrome", 30), P(20, "Antivirus", 0, readable: false) };
		PerfReport r = Run(30, 80, before, after);
		Assert.False(r.CanAttribute);
		Assert.Contains("non bastano", r.Verdict);
		Assert.Equal(1, r.Unreadable);
		Assert.Contains(r.Notes, (string n) => n.Contains("non leggibili"));
		Assert.Equal(55, r.UnattributedCpuPercent!.Value, 1);
	}

	[Fact]
	public void Dati_sufficienti_indica_chi_ha_consumato_di_piu_con_prudenza()
	{
		// 30 s su 4 processori = 120 s di capacità. Gioco 60 s (50%), Discord 6 s (5%), PC al 57%.
		var before = new[] { P(10, "Gioco", 100, 0), P(20, "Discord", 10, 0) };
		var after = new[] { P(10, "Gioco", 160, 30UL * 1024 * 1024 * 30), P(20, "Discord", 16, 0) };
		PerfReport r = Run(30, 57, before, after);
		Assert.True(r.CanAttribute);
		Assert.Equal("Gioco", r.Apps[0].Name);
		Assert.Equal(50, r.Apps[0].CpuPercent, 1);
		Assert.Equal(5, r.Apps[1].CpuPercent, 1);
		Assert.Equal(30.0 * 1024 * 1024, r.Apps[0].IoBytesPerSecond, 0);
		Assert.Contains("«Gioco»", r.Verdict);
		Assert.Contains("non una prova", r.Verdict);
	}

	[Fact]
	public void Avvio_automatico_distinto_da_misurato()
	{
		var startup = new[]
		{
			new StartupEntry("Discord", "Discord", true),
			new StartupEntry("Spotify", "Spotify", true),
			new StartupEntry("Steam", "steam", false)
		};
		var before = new[] { P(10, "Discord", 0), P(20, "Gioco", 0) };
		var after = new[] { P(10, "Discord", 12), P(20, "Gioco", 50) };
		PerfReport r = Run(30, 55, before, after, startup);

		StartupUsage discord = r.Startup.Single((StartupUsage s) => s.Name == "Discord");
		StartupUsage spotify = r.Startup.Single((StartupUsage s) => s.Name == "Spotify");
		StartupUsage steam = r.Startup.Single((StartupUsage s) => s.Name == "Steam");
		Assert.True(discord.Measured);
		Assert.Equal(10, discord.CpuPercent!.Value, 1);
		Assert.False(spotify.Measured); // configurato per l'avvio ma non aperto: niente consumo inventato
		Assert.Null(spotify.CpuPercent);
		Assert.False(steam.Enabled);
		Assert.True(r.Apps.Single((AppUsage a) => a.Name == "Discord").IsStartup);
		Assert.False(r.Apps.Single((AppUsage a) => a.Name == "Gioco").IsStartup);
	}

	[Fact]
	public void Numero_di_processo_riusato_conta_come_processo_nuovo()
	{
		// Il PID 10 era «Vecchio» con 500 s di CPU; durante la misura è finito e il numero è stato dato a «Nuovo».
		var before = new[] { P(10, "Vecchio", 500) };
		var after = new[] { P(10, "Nuovo", 3, start: T0.AddSeconds(5)) };
		PerfReport r = Run(30, 30, before, after);
		AppUsage nuovo = r.Apps.Single();
		Assert.Equal("Nuovo", nuovo.Name);
		Assert.Equal(2.5, nuovo.CpuPercent, 1); // 3 s su 120, non un valore negativo o sottratto da «Vecchio»
	}

	[Fact]
	public void Processo_partito_durante_la_misura_conta_tutto_il_suo_consumo()
	{
		var before = new[] { P(10, "Gioco", 0) };
		var after = new[] { P(10, "Gioco", 30), P(30, "Updater", 12, start: T0.AddSeconds(10)) };
		PerfReport r = Run(30, 40, before, after);
		Assert.Equal(10, r.Apps.Single((AppUsage a) => a.Name == "Updater").CpuPercent, 1);
	}

	[Fact]
	public void Processo_gia_aperto_ma_illeggibile_all_inizio_non_viene_contato()
	{
		// Non c'era nella prima fotografia ma era partito prima: il suo consumo dall'avvio non va attribuito all'intervallo.
		var before = new[] { P(10, "Gioco", 0) };
		var after = new[] { P(10, "Gioco", 30), P(40, "Servizio", 900, start: T0.AddHours(-3)) };
		PerfReport r = Run(30, 40, before, after);
		Assert.DoesNotContain(r.Apps, (AppUsage a) => a.Name == "Servizio");
		Assert.Equal(1, r.Unreadable);
	}

	[Fact]
	public void Processi_chiusi_durante_la_misura_sono_segnalati()
	{
		var before = new[] { P(10, "Gioco", 0), P(50, "Installer", 5) };
		var after = new[] { P(10, "Gioco", 40) };
		PerfReport r = Run(30, 40, before, after);
		Assert.Equal(1, r.EndedDuring);
		Assert.Contains(r.Notes, (string n) => n.Contains("chiusi durante la misura"));
	}

	[Fact]
	public void Senza_dati_del_disco_lo_dice()
	{
		(SystemSnapshot a, SystemSnapshot b) = Pair(30, 40, new[] { P(10, "Gioco", 0) }, new[] { P(10, "Gioco", 40) });
		PerfReport r = PerfSampler.Analyze(a, b, 4, Array.Empty<StartupEntry>(), null);
		Assert.Null(r.Disk);
		Assert.Contains(r.Notes, (string n) => n.Contains("disco non disponibile"));
	}

	[Theory]
	[InlineData("\"C:\\Program Files\\Discord\\Update.exe\" --processStart Discord.exe", "Update")]
	[InlineData("C:\\Program Files\\Steam\\steam.exe -silent", "steam")]
	[InlineData("\"C:\\Tools\\app.exe\"", "app")]
	[InlineData("rundll32.exe shell32.dll,Control_RunDLL", "rundll32")]
	[InlineData("C:\\script.cmd", null)]
	[InlineData("", null)]
	public void Nome_exe_dal_comando_di_avvio(string command, string? expected)
	{
		Assert.Equal(expected, PerfSampler.ExeNameFromCommand(command));
	}
}
