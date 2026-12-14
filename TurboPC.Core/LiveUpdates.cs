using System;

namespace TurboPC.Core;

/// <summary>
/// Ritmo degli aggiornamenti dal vivo (barra di stato, Home): veloce con la finestra in primo piano,
/// più lento quando è dietro altre finestre, fermo quando è ridotta a icona. Così TurboPC non
/// consuma risorse per disegnare dati che nessuno sta guardando.
/// </summary>
public static class LiveUpdates
{
	public static readonly TimeSpan Fast = TimeSpan.FromSeconds(2.0);

	public static readonly TimeSpan Slow = TimeSpan.FromSeconds(5.0);

	public static TimeSpan Interval { get; private set; } = Fast;

	public static bool Paused { get; private set; }

	/// <summary>Chiamato quando cambia il ritmo o la pausa.</summary>
	public static event Action? Changed;

	public static void Set(bool paused, bool slow)
	{
		TimeSpan interval = slow ? Slow : Fast;
		if (paused == Paused && interval == Interval)
		{
			return;
		}
		Paused = paused;
		Interval = interval;
		Changed?.Invoke();
	}
}
