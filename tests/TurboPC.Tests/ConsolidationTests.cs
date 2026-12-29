using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Sunshine e Moonlight fuori da ogni azione di TurboPC.</summary>
public class StreamingAppsTests
{
	[Theory]
	[InlineData("Sunshine", true)]
	[InlineData("LizardByte.Sunshine", true)]
	[InlineData("\"C:\\Program Files\\Moonlight Game Streaming\\Moonlight.exe\" --x", true)]
	[InlineData("ViGEm Bus Driver", true)]
	[InlineData("Nefarius.ViGEmBus", true)]
	[InlineData("Mozilla Firefox", false)]
	[InlineData("Steam", false)]
	[InlineData("", false)]
	[InlineData(null, false)]
	public void Riconosciuti_dal_nome(string? text, bool expected) => Assert.Equal(expected, StreamingApps.Is("altro", text));

	[Fact]
	public void Winget_non_li_propone_e_lo_dice()
	{
		const string table = "Nome                       ID                                      Versione   Disponibile Origine\r\n"
			+ "---------------------------------------------------------------------------------------------------\r\n"
			+ "Mozilla Firefox            Mozilla.Firefox                         145.0      146.0       winget\r\n"
			+ "Sunshine                   LizardByte.Sunshine                     2026.1     2026.2      winget\r\n"
			+ "Moonlight Game Streaming…  MoonlightGameStreamingProject.Moonlight 6.1.0      6.2.0       winget\r\n"
			+ "3 aggiornamenti disponibili.\r\n";
		AppsSearch r = UpdateCenter.ParseApps(table);
		Assert.Null(r.Error);
		Assert.Equal("Mozilla.Firefox", Assert.Single(r.Items).Id);
		Assert.Equal(new[] { "Sunshine", "Moonlight Game Streaming" }, r.Excluded);
	}

	[Fact]
	public async System.Threading.Tasks.Task Aggiornarne_uno_viene_rifiutato_senza_avviare_niente()
	{
		string log = "";
		Assert.False(await UpdateCenter.InstallAppAsync(new UpdateItem { Source = UpdateSource.App, Id = "LizardByte.Sunshine", Title = "Sunshine" }, (string s) => log += s));
		Assert.Contains("non si toccano", log);
	}

	[Fact]
	public void Nessun_comando_aggiorna_tutto_alla_cieca()
	{
		// «winget upgrade --all» aggiornerebbe anche Sunshine e Moonlight.
		Assert.All(SiteMapTests.Sources(), (string f) => Assert.DoesNotContain("upgrade --all", File.ReadAllText(f)));
	}
}

/// <summary>Una ricerca sola su Windows Update per aggiornamenti e stato dei driver.</summary>
public class WindowsSearchTests
{
	private static WindowsSearch Parse(string json)
	{
		using JsonDocument d = JsonDocument.Parse(json);
		return UpdateCenter.ParseWindows(d.RootElement.Clone());
	}

	[Fact]
	public void Dice_cosa_installare_e_cosa_serve_per_i_driver()
	{
		WindowsSearch r = Parse("""
			{"ok":true,"items":[
			{"Id":"a","Title":"Aggiornamento cumulativo","Type":1,"Browse":false,"Input":false,"Size":9999999,"Class":"","Date":"","Hw":""},
			{"Id":"b","Title":"Realtek - MEDIA - 6.0.9.9","Type":2,"Browse":false,"Input":false,"Size":1048576,"Class":"MEDIA","Date":"2026-06-01","Hw":"HDAUDIO\\X"},
			{"Id":"c","Title":"Intel - net - 24.1.2.3","Type":2,"Browse":true,"Input":true,"Size":0,"Class":"NET","Date":"2026-07-01","Hw":"PCI\\Y"}]}
			""");
		Assert.Null(r.Error);
		Assert.Equal(new[] { "a", "b" }, r.Items.Select((UpdateItem u) => u.Id));
		// Un driver che chiede conferma non si installa da qui, ma conta per lo stato: altrimenti sembrerebbe «non propone altro».
		Assert.Equal("c", Assert.Single(r.NeedUser).Id);
		Assert.Equal(new[] { "b", "c" }, r.Drivers!.Select((UpdateItem u) => u.Id));
		Assert.Equal((new DateTime(2026, 6, 1), "HDAUDIO\\X"), (r.Items[1].Date, r.Items[1].HardwareId));
		Assert.Contains("driver del 01/06/2026", r.Items[1].Details);
	}

	[Fact]
	public void Se_non_risponde_i_driver_restano_non_verificati()
	{
		WindowsSearch r = Parse("""{"ok":false,"err":"boh","code":"0x80072EE2"}""");
		Assert.Contains("0x80072EE2", r.Error);
		Assert.Contains("connessione", r.Error);
		Assert.Null(r.Drivers);
	}
}

public class SharedActionsTests
{
	[Fact]
	public void I_pulsanti_che_aprono_una_scheda_portano_a_quella_giusta()
	{
		Assert.Equal("disks", Fixes.DiskHealth().Page);
		Assert.Equal("drivers", Fixes.Winget().Page);
		Assert.Equal("drivers", Fixes.OptionalDrivers().Page);
		Assert.All(new[] { "disks", "drivers" }, (string k) => Assert.Equal("pc", SiteMap.Find(k)!.Section));
	}

	[Theory]
	[InlineData(3, "questo mese")]
	[InlineData(45, "1 mese fa")]
	[InlineData(200, "6 mesi fa")]
	[InlineData(500, "più di 1 anno fa")]
	[InlineData(1200, "3 anni fa")]
	public void Eta_a_parole(int days, string expected)
	{
		var now = new DateTime(2026, 12, 30);
		Assert.Equal(expected, Fmt.Ago(now.AddDays(-days), now));
	}

	[Fact]
	public void Un_evento_diventa_un_episodio_con_il_suo_dettaglio()
	{
		var t = new DateTime(2026, 12, 29, 10, 0, 0);
		string P(int i) => i == 0 ? "gioco.exe" : i == 3 ? "nvwgf2umx.dll" : "";
		Assert.Equal(new StabilityEvent(t, StabilityKind.AppCrash, "gioco.exe (modulo nvwgf2umx.dll)"), StabilityReport.Of(t, "Application Error", 1000, 2, P));
		Assert.Null(StabilityReport.Of(t, "Service Control Manager", 7000, 2, P));
		Assert.Null(StabilityReport.Of(null, "Application Error", 1000, 2, P));
	}
}
