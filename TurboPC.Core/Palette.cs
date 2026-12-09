using System.Windows.Media;

namespace TurboPC.Core;

/// <summary>
/// Colori di stato usati dal codice (badge di rischio, salute dischi, grafici…).
/// Sono pennelli non congelati: al cambio di tema cambia solo il loro colore, così
/// tutto ciò che li usa si aggiorna da solo. Vanno creati e modificati sul thread
/// dell'interfaccia: <see cref="Apply"/> è chiamato all'avvio da ThemeManager.
/// </summary>
public static class Palette
{
	public static readonly SolidColorBrush Ok = new SolidColorBrush();

	public static readonly SolidColorBrush Warn = new SolidColorBrush();

	public static readonly SolidColorBrush Danger = new SolidColorBrush();

	public static readonly SolidColorBrush Accent = new SolidColorBrush();

	/// <summary>Testo principale e secondario (come TextBrush e SubBrush del tema).</summary>
	public static readonly SolidColorBrush Text = new SolidColorBrush();

	public static readonly SolidColorBrush Sub = new SolidColorBrush();

	static Palette()
	{
		Apply(light: false);
	}

	/// <summary>Imposta i colori per il tema chiaro (A) o grafite (B).</summary>
	public static void Apply(bool light)
	{
		Ok.Color = Hex(light ? "#15803D" : "#4ADE80");
		Warn.Color = Hex(light ? "#B45309" : "#FBBF24");
		Danger.Color = Hex(light ? "#DC2626" : "#F87171");
		Accent.Color = Hex(light ? "#3B6FF5" : "#C6F24E");
		Text.Color = Hex(light ? "#1B2230" : "#EDEDED");
		Sub.Color = Hex(light ? "#5A6475" : "#9A9A9A");
	}

	private static Color Hex(string hex)
	{
		return (Color)ColorConverter.ConvertFromString(hex);
	}

	public static Brush For(Risk r)
	{
		return r switch
		{
			Risk.Sicuro => Ok,
			Risk.Moderato => Warn,
			_ => Danger,
		};
	}
}
