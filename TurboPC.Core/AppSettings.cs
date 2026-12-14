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

	/// <summary>Finestra trasparente con lo sfondo sfocato di Windows, con qualsiasi stile.</summary>
	public bool Transparency { get; set; }

	/// <summary>Intensità della trasparenza, da 10 a 100.</summary>
	public int TransparencyLevel { get; set; } = 85;

	/// <summary>Con la trasparenza: sfondo dietro la finestra sfocato (true) o nitido (false).</summary>
	public bool TransparencyBlur { get; set; } = true;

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
