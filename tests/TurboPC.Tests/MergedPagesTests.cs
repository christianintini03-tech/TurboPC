using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using TurboPC.Core;
using TurboPC.Views;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Le schede unite: una scansione sola per le cartelle, un solo elenco dei programmi, Sunshine e Moonlight protetti ovunque.</summary>
public class MergedPagesTests
{
	private static void Write(TempDir d, string name, int bytes, byte fill)
	{
		string f = d.File(name);
		Directory.CreateDirectory(Path.GetDirectoryName(f)!);
		File.WriteAllBytes(f, Enumerable.Repeat(fill, bytes).ToArray());
	}

	[Fact]
	public void Una_sola_scansione_per_file_grandi_e_duplicati()
	{
		using var dir = new TempDir();
		Write(dir, "a.bin", 300_000, 1);
		Write(dir, "sub\\copia.bin", 300_000, 1);
		Write(dir, "sub\\altro.bin", 300_000, 2);
		Write(dir, "piccolo.bin", 5_000, 1);
		FolderReport r = FolderAnalyzer.Analyze(dir.Path, CancellationToken.None);
		Assert.Equal(4, r.FileCount);
		Assert.True(r.DuplicatesSearched);
		Assert.Equal(2, Assert.Single(r.Duplicates).Files.Count);
		Assert.Equal(300_000, r.DuplicateWaste);
		// La soglia filtra quello che c'è già.
		Assert.Equal(3, FolderAnalyzer.LargestOver(r, 100_000).Count);
		Assert.Equal(4, FolderAnalyzer.LargestOver(r, 0).Count);
	}

	[Fact]
	public void Senza_duplicati_lo_dice_e_non_li_cerca()
	{
		using var dir = new TempDir();
		Write(dir, "a.bin", 300_000, 1);
		Write(dir, "b.bin", 300_000, 1);
		FolderReport r = FolderAnalyzer.Analyze(dir.Path, CancellationToken.None, duplicates: false);
		Assert.Empty(r.Duplicates);
		Assert.False(r.DuplicatesSearched);
		Assert.Equal(2, r.Largest.Count);
	}

	[Fact]
	public void I_file_grandi_arrivano_fino_a_duecento()
	{
		using var dir = new TempDir();
		for (int i = 0; i < FolderAnalyzer.MaxLargest + 5; i++)
		{
			Write(dir, i + ".bin", 100 + i, 0);
		}
		FolderReport r = FolderAnalyzer.Analyze(dir.Path, CancellationToken.None, duplicates: false);
		Assert.Equal(FolderAnalyzer.MaxLargest, r.Largest.Count);
		Assert.Equal(100 + FolderAnalyzer.MaxLargest + 4, r.Largest[0].Size);
	}

	[Fact]
	public void Sunshine_e_Moonlight_non_si_chiudono_non_si_disattivano_e_non_si_disinstallano()
	{
		// Il numero di processo è inventato: se la protezione non ci fosse, Kill proverebbe a usarlo.
		var p = new ProcInfo { Name = "sunshine", Pids = { int.MaxValue } };
		Assert.False(p.CanClose);
		Assert.Equal(0, ProcessManager.Kill(p));
		Assert.False(new ProcInfo { Name = "Moonlight", Description = "Moonlight Game Streaming Client" }.CanClose);
		Assert.True(new ProcInfo { Name = "chrome", Description = "Google Chrome" }.CanClose);

		var s = new StartupItem { Name = "Avvio", Command = "\"C:\\Program Files\\Sunshine\\sunshine.exe\"", ApprovedKey = "Run", ApprovedName = "TurboPC-test-inesistente" };
		Assert.Throws<InvalidOperationException>(() => StartupManager.SetEnabled(s, false));
		Assert.True(new StartupItem { Name = "Steam", Command = "steam.exe" }.CanChange);

		var a = new InstalledApp { Name = "Sunshine", UninstallString = "" };
		Assert.Throws<InvalidOperationException>(() => AppManager.Uninstall(a));
		Assert.NotNull(a.LockReason);
		Assert.True(new InstalledApp { Name = "7-Zip" }.CanUninstall);
	}

	[Fact]
	public void Reinstalla_programmi_lascia_fuori_Sunshine_e_Moonlight()
	{
		const string json = "{\"Sources\":[{\"Packages\":[{\"PackageIdentifier\":\"LizardByte.Sunshine\"},{\"PackageIdentifier\":\"7zip.7zip\"}],\"SourceDetails\":{\"Name\":\"winget\"}}]}";
		using JsonDocument d = JsonDocument.Parse(ReinstallBackup.WithoutStreaming(json)!);
		JsonElement source = d.RootElement.GetProperty("Sources")[0];
		Assert.Equal("7zip.7zip", Assert.Single(source.GetProperty("Packages").EnumerateArray()).GetProperty("PackageIdentifier").GetString());
		Assert.Equal("winget", source.GetProperty("SourceDetails").GetProperty("Name").GetString());
		Assert.Null(ReinstallBackup.WithoutStreaming("{\"Sources\":[{\"Packages\":[{\"PackageIdentifier\":\"7zip.7zip\"}]}]}"));
	}

	[Fact]
	public void Un_programma_scelto_ma_chiuso_resta_in_elenco()
	{
		var closed = new CloseChoice("Teams");
		Assert.True(closed.Chosen);
		Assert.Contains("non aperto ora", closed.Detail);
		var open = new CloseChoice(new GameCandidate { Name = "OneDrive", DisplayName = "Microsoft OneDrive", Kind = GameCloseKind.Suggested, Memory = 1 << 20 }, false);
		Assert.Equal("Microsoft OneDrive", open.Title);
		Assert.StartsWith("Consigliato", open.Detail);
	}
}
