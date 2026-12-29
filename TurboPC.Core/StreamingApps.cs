using System;
using System.Linq;

namespace TurboPC.Core;

/// <summary>
/// Sunshine e Moonlight (e i driver che Sunshine usa per schermo e controller virtuali): TurboPC non li chiude, non li toglie
/// dall'avvio, non li aggiorna e non li disinstalla. È un elenco volutamente corto: qui dentro finisce solo ciò che serve allo streaming.
/// </summary>
public static class StreamingApps
{
	public const string Reason = "Sunshine e Moonlight non si toccano da TurboPC";

	private static readonly string[] Names = { "sunshine", "moonlight", "vigembus", "sudovda", "sudomaker" };

	/// <summary>Vero se uno dei testi (nome, percorso, comando, produttore, id winget) parla di Sunshine o Moonlight.</summary>
	public static bool Is(params string?[] texts) => texts.Any((string? t) =>
	{
		if (string.IsNullOrWhiteSpace(t))
		{
			return false;
		}
		string squeezed = new string(t.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
		return Names.Any((string n) => squeezed.Contains(n, StringComparison.Ordinal));
	});
}
