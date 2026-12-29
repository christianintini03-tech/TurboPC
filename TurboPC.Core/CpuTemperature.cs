using System.Collections.Generic;
using System.Linq;

namespace TurboPC.Core;

/// <summary>
/// Temperatura della CPU per Home, barra in basso e avvisi. Una sola lettura della memoria di MSI Afterburner (vedi AfterburnerSource),
/// la stessa usata dai sensori: null se non è aperto o se i suoi valori sono vecchi.
/// </summary>
public static class CpuTemperature
{
	private static readonly AfterburnerSource Afterburner = new AfterburnerSource();

	/// <summary>Da dove arriva l'ultima lettura riuscita (per i suggerimenti dell'interfaccia).</summary>
	public static string Source { get; private set; } = "";

	/// <summary>Temperatura in °C, oppure null se nessuna fonte è disponibile.</summary>
	public static double? Read()
	{
		IReadOnlyList<SensorReading> all = Afterburner.Read();
		SensorReading? t = all.FirstOrDefault((SensorReading r) => r.Key.StartsWith("cpu_temp", System.StringComparison.Ordinal));
		Source = t?.Source ?? "";
		return t?.Value;
	}
}
