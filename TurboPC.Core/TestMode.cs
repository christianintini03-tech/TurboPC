using System;
using System.IO;

namespace TurboPC.Core;

/// <summary>
/// Copia di collaudo: si riconosce dal file «TurboPC-collaudo.txt» accanto all'exe. Tiene i suoi dati in una cartella
/// accanto all'exe e non tocca l'avvio automatico, così si può provare senza cambiare niente alla versione in uso.
/// </summary>
public static class TestMode
{
	public const string MarkerFile = "TurboPC-collaudo.txt";

	public const string DataFolder = "dati-collaudo";

	/// <summary>Dati copiati (mai spostati) dalla versione in uso al primo avvio, per provare con lo storico vero. Le impostazioni no.</summary>
	public static readonly string[] SeedFiles = { "benchmark.json", "benchmark-storico.json", "confronti-fps.json", "profili-gioco.json" };

	private static readonly Lazy<string?> _dir = new Lazy<string?>(() => FindDataDir(Path.GetDirectoryName(Environment.ProcessPath)));

	/// <summary>Cartella dei dati di collaudo, o null se è la versione normale.</summary>
	public static string? DataDir => _dir.Value;

	public static bool Active => DataDir != null;

	public static string? FindDataDir(string? exeFolder)
	{
		try
		{
			return exeFolder != null && File.Exists(Path.Combine(exeFolder, MarkerFile)) ? Path.Combine(exeFolder, DataFolder) : null;
		}
		catch
		{
			return null;
		}
	}

	/// <summary>Primo avvio: copia i dati di partenza. Non fa niente se la cartella c'è già. Restituisce quanti file ha copiato.</summary>
	public static int Seed(string realDir, string testDir)
	{
		if (Directory.Exists(testDir))
		{
			return 0;
		}
		Directory.CreateDirectory(testDir);
		int n = 0;
		foreach (string f in SeedFiles)
		{
			string from = Path.Combine(realDir, f);
			try
			{
				if (File.Exists(from))
				{
					File.Copy(from, Path.Combine(testDir, f), overwrite: false);
					n++;
				}
			}
			catch
			{
			}
		}
		return n;
	}
}
