using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TurboPC.Core;

public class AppSettings
{
	public bool SmartBoost { get; set; }

	public int SmartBoostThreshold { get; set; } = 85;

	/// <summary>Menu laterale ridotto alle sole icone.</summary>
	public bool SidebarCollapsed { get; set; }

	/// <summary>Tema: "auto" (segue Windows), "light" (A Chiaro) o "dark" (B Grafite).</summary>
	public string Theme { get; set; } = "auto";

	/// <summary>Finestra trasparente (si vede cosa c'è dietro), con qualsiasi stile.</summary>
	public bool Transparency { get; set; }

	/// <summary>Intensità della trasparenza, da 0 (piena) a 100 (massima).</summary>
	public int TransparencyLevel { get; set; } = 85;

	// ---------- In background ----------

	/// <summary>Chiudendo la finestra TurboPC resta attivo vicino all'orologio.</summary>
	public bool KeepInTray { get; set; } = true;

	/// <summary>Il primo avviso «TurboPC è ancora attivo qui» è già stato mostrato.</summary>
	public bool TrayHintShown { get; set; }

	/// <summary>Avvia TurboPC (ridotto vicino all'orologio) quando accedi a Windows.</summary>
	public bool StartWithWindows { get; set; }

	public bool AlertTemperature { get; set; } = true;

	public bool AlertDiskSpace { get; set; } = true;

	public bool AlertSsdHealth { get; set; } = true;

	public bool AlertUpdates { get; set; } = true;

	/// <summary>Ultimi controlli giornalieri (salute SSD, aggiornamenti) e cosa è già stato segnalato, per non ripetere lo stesso avviso.</summary>
	public DateTime LastSsdCheck { get; set; }

	public string SsdAlerted { get; set; } = "";

	public DateTime LastUpdateCheck { get; set; }

	public string UpdatesAlerted { get; set; } = "";

	public string VersionAlerted { get; set; } = "";

	/// <summary>PresentMon scelto o trovato per «FPS dei giochi» (vuoto = cercalo nelle cartelle solite).</summary>
	public string PresentMonPath { get; set; } = "";

	// ---------- Modalità gioco ----------

	public bool GamePower { get; set; } = true;

	public bool GamePauseUpdates { get; set; } = true;

	public bool GameBoostRam { get; set; } = true;

	public bool GameReopen { get; set; } = true;

	/// <summary>Programmi (nome del processo) che la modalità gioco chiude: li sceglie l'utente, nessuno in partenza.</summary>
	public List<string> GameCloseList { get; set; } = new List<string>();

	public static AppSettings Current { get; private set; } = new AppSettings();

	private static string FilePath => Path.Combine(History.DataDir, "impostazioni.json");

	public static void Load()
	{
		try
		{
			if (File.Exists(FilePath))
			{
				Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
			}
		}
		catch
		{
			Current = new AppSettings();
		}
	}

	/// <summary>Dopo un ripristino dei dati: rilegge le impostazioni, ma quelle che agiscono sul PC restano com'erano.</summary>
	public static void ReloadAfterRestore()
	{
		AppSettings before = Current;
		Load();
		Current.StartWithWindows = before.StartWithWindows;
		Current.SmartBoost = before.SmartBoost;
		Current.SmartBoostThreshold = before.SmartBoostThreshold;
		Current.Save();
	}

	public void Save()
	{
		try
		{
			File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions
			{
				WriteIndented = true
			}));
		}
		catch
		{
		}
	}
}
