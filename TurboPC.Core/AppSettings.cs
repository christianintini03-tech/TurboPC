using System.IO;
using System.Text.Json;

namespace TurboPC.Core;

public class AppSettings
{
	public bool SmartBoost { get; set; }

	public int SmartBoostThreshold { get; set; } = 85;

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
