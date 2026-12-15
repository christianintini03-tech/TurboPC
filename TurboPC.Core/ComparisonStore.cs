using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Win32;

namespace TurboPC.Core;

/// <summary>Una acquisizione salvata: file di origine, dati della prova e statistiche (non i singoli fotogrammi).</summary>
public sealed class SavedCapture
{
	public string File { get; set; } = "";

	public string Application { get; set; } = "";

	public string Format { get; set; } = "";

	public CaptureInfo Info { get; set; } = new CaptureInfo();

	public FrameStats Stats { get; set; } = new FrameStats();

	public double DurationSeconds { get; set; }
}

/// <summary>Un confronto salvato nella cronologia dei confronti.</summary>
public sealed class SavedComparison
{
	public DateTime Date { get; set; }

	public SavedCapture Before { get; set; } = new SavedCapture();

	public SavedCapture After { get; set; } = new SavedCapture();

	public bool Comparable { get; set; }

	public string Verdict { get; set; } = "";

	public List<string> Warnings { get; set; } = new List<string>();
}

/// <summary>Salva i confronti in un file JSON nella cartella dei dati di TurboPC (nei test: una cartella temporanea).</summary>
public sealed class ComparisonStore
{
	private readonly string _file;

	public ComparisonStore(string? file = null)
	{
		_file = file ?? Path.Combine(History.DataDir, "confronti-fps.json");
	}

	public List<SavedComparison> Load()
	{
		try
		{
			return System.IO.File.Exists(_file) ? JsonSerializer.Deserialize<List<SavedComparison>>(System.IO.File.ReadAllText(_file)) ?? new List<SavedComparison>() : new List<SavedComparison>();
		}
		catch
		{
			return new List<SavedComparison>();
		}
	}

	/// <param name="replaceLatest">Vero per aggiornare l'ultimo confronto salvato (stesse registrazioni, dettagli corretti) invece di aggiungerne uno.</param>
	public SavedComparison Add(CaptureComparison c, DateTime? now = null, bool replaceLatest = false)
	{
		static SavedCapture Save(FrameCapture f) => new SavedCapture
		{
			File = f.SourceFile,
			Application = f.Application,
			Format = f.Format,
			Info = f.Info,
			Stats = f.Stats,
			DurationSeconds = f.Stats.DurationSeconds
		};
		var saved = new SavedComparison
		{
			Date = now ?? DateTime.Now,
			Before = Save(c.Before),
			After = Save(c.After),
			Comparable = c.Comparable,
			Verdict = c.Verdict,
			Warnings = c.Blocking.Concat(c.Warnings).ToList()
		};
		List<SavedComparison> all = Load();
		if (replaceLatest && all.Count > 0)
		{
			all.RemoveAt(0);
		}
		all.Insert(0, saved);
		if (all.Count > 50)
		{
			all.RemoveRange(50, all.Count - 50);
		}
		string tmp = _file + ".tmp";
		System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
		System.IO.File.Move(tmp, _file, overwrite: true);
		return saved;
	}
}

/// <summary>Dati del PC letti al momento dell'importazione (sola lettura).</summary>
public static class SystemFacts
{
	/// <summary>Build di Windows, per esempio «24H2 (26100.4349)».</summary>
	public static string WindowsBuild()
	{
		try
		{
			using RegistryKey? k = Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion");
			string build = k?.GetValue("CurrentBuild")?.ToString() ?? "";
			string ubr = k?.GetValue("UBR")?.ToString() ?? "";
			string display = k?.GetValue("DisplayVersion")?.ToString() ?? "";
			string num = ubr.Length > 0 ? build + "." + ubr : build;
			return display.Length > 0 ? display + " (" + num + ")" : num;
		}
		catch
		{
			return "";
		}
	}

	/// <summary>Driver della scheda video dedicata (o della prima trovata).</summary>
	public static string GpuDriver()
	{
		try
		{
			List<DisplayDriver> list = GpuMonitor.DisplayDrivers();
			DisplayDriver? d = list.FirstOrDefault((DisplayDriver x) => x.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || x.Name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || x.Name.Contains("Arc", StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault();
			return d == null ? "" : d.Name + " " + d.FriendlyVersion;
		}
		catch
		{
			return "";
		}
	}
}
