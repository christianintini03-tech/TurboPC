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

	/// <summary>Imposta i colori per il tema chiaro (A) o grafite (B); con glass l'accento è il blu del tema Vetro.</summary>
	public static void Apply(bool light, bool glass = false)
	{
		Ok.Color = Hex(light ? "#11733A" : "#4ADE80");
		Warn.Color = Hex(light ? "#A14A06" : "#FBBF24");
		Danger.Color = Hex(light ? "#C81E1E" : "#F87171");
		Accent.Color = Hex(light ? "#2B5CE6" : "#C6F24E");
		if (glass)
		{
			Accent.Color = Hex(light ? "#0071E3" : "#0A84FF");
		}
		Text.Color = Hex(light ? "#0F172A" : "#EDEDED");
		Sub.Color = Hex(light ? "#3E4A5C" : "#9A9A9A");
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
