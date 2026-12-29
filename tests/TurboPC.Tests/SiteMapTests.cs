using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Sezioni, schede e collegamenti: niente deve portare a una pagina che non c'è o finire sulla Home per sbaglio.</summary>
public class SiteMapTests
{
	/// <summary>Tutte le chiavi delle pagine di TurboPC fino alla 2.9.0-collaudo.1.</summary>
	public static readonly string[] KeysBefore =
	{
		"clean", "storage", "folder", "apps", "tweaks", "startup", "processes", "game", "gameprofiles", "fps", "slow", "pc",
		"diagnosis", "drivers", "bench", "lab", "stress", "repair", "network", "tools", "history", "settings"
	};

	internal static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

	internal static IEnumerable<string> Sources() => new[] { "TurboPC", "TurboPC.Core", "TurboPC.Views" }.SelectMany((string d) => Directory.GetFiles(Path.Combine(Root(), d), "*.cs"));

	[Fact]
	public void Ogni_scheda_ha_una_sezione_e_una_chiave_sua()
	{
		Assert.Equal(SiteMap.Pages.Count, SiteMap.Pages.Select((SitePage p) => p.Key).Distinct().Count());
		Assert.All(SiteMap.Pages, (SitePage p) => Assert.NotNull(SiteMap.SectionOf(p)));
		Assert.All(SiteMap.Sections, (SiteSection s) => Assert.NotEmpty(SiteMap.Tabs(s.Key)));
	}

	[Fact]
	public void Le_chiavi_vecchie_portano_ancora_a_una_scheda()
	{
		foreach (string key in KeysBefore)
		{
			SitePage? p = SiteMap.Find(key);
			Assert.True(p != null && p.Key != "home", key);
		}
		Assert.All(SiteMap.OldKeys, (KeyValuePair<string, string> k) => Assert.Contains(SiteMap.Pages, (SitePage p) => p.Key == k.Value));
	}

	[Theory]
	[InlineData("Pulizia", "clean")]
	[InlineData("Archiviazione", "folder")]
	[InlineData("Analisi cartella", "folder")]
	[InlineData("Processi", "processes")]
	[InlineData("Cosa rallenta il PC", "processes")]
	[InlineData("Benchmark e salute", "bench")]
	[InlineData("Confronto FPS", "fps")]
	[InlineData("Benchmark Lab", "results")]
	[InlineData("Gestione PC", "hardware")]
	[InlineData("Diagnosi problemi", "diagnosis")]
	[InlineData("Strumenti", "tools")]
	[InlineData("Snapshot", "snapshots")]
	public void La_ricerca_trova_le_schede_anche_con_il_nome_vecchio(string old, string key)
	{
		SitePage p = SiteMap.Pages.First((SitePage x) => x.Key == key);
		Assert.Contains(old.ToLowerInvariant(), (p.Title + " " + p.Keywords).ToLowerInvariant());
	}

	[Fact]
	public void Una_chiave_sconosciuta_non_trova_niente()
	{
		Assert.Null(SiteMap.Find("non-esiste"));
	}

	[Fact]
	public void Tornando_su_una_sezione_si_ritrova_l_ultima_scheda()
	{
		Assert.Equal("stress", SiteMap.Find("lab", new Dictionary<string, string> { ["lab"] = "stress" })!.Key);
		Assert.Equal(SiteMap.Tabs("lab")[0].Key, SiteMap.Find("lab", new Dictionary<string, string> { ["lab"] = "clean" })!.Key);
	}

	[Fact]
	public void I_collegamenti_scritti_nel_codice_esistono()
	{
		var link = new Regex("(?:Navigate|Go|ShowMain|AddActions)\\(\"([a-z]+)\"|Target = \"([a-z]+)\"|Alert\\(.*\"([a-z]+)\", warning");
		var found = new List<string>();
		foreach (string file in Sources())
		{
			foreach (Match m in link.Matches(File.ReadAllText(file)))
			{
				string key = m.Groups.Cast<Group>().Skip(1).First((Group g) => g.Success).Value;
				found.Add(key);
				Assert.True(SiteMap.Find(key) != null, key + " in " + Path.GetFileName(file));
			}
		}
		Assert.True(found.Count >= 25, "Trovati solo " + found.Count + " collegamenti");
	}
}
