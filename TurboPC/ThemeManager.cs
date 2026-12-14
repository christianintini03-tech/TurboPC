using System;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC;

/// <summary>
/// Gestisce il tema: «light» = A Chiaro, «dark» = B Grafite, «auto» = segue Windows
/// (app in modalità chiara → A, scura → B), «glass» = Vetro, traslucido sopra lo sfondo
/// sfocato di Windows, chiaro o scuro come la modalità di Windows. Il cambio avviene dal vivo scambiando la
/// palette nelle risorse dell'app: le operazioni in corso non vengono interrotte.
/// La trasparenza è una scelta a parte, valida con ogni stile: rende traslucide le superfici
/// della palette e la finestra mostra dietro lo sfondo sfocato di Windows (acrilico).
/// </summary>
public static class ThemeManager
{
	public const string Auto = "auto";

	public const string Light = "light";

	public const string Dark = "dark";

	public const string Glass = "glass";

	private static ResourceDictionary? _current;

	/// <summary>Vero se il tema attivo è quello chiaro (A).</summary>
	public static bool IsLight { get; private set; }

	/// <summary>Vero se lo stile attivo è Vetro.</summary>
	public static bool IsGlass { get; private set; }

	/// <summary>Vero se la trasparenza è attiva (con qualsiasi stile).</summary>
	public static bool IsTransparent { get; private set; }

	/// <summary>Sfondo pieno della finestra per lo stile attivo: si usa se Windows non offre l'effetto acrilico.</summary>
	public static System.Windows.Media.Brush? OpaqueWindowBackground { get; private set; }

	/// <summary>La sfocatura dietro la finestra richiede Windows 10 (1809) o successivo.</summary>
	public static bool TransparencySupported => Environment.OSVersion.Version.Build >= 17763;

	/// <summary>Intensità della trasparenza attiva, da 10 (quasi pieno) a 100 (massima).</summary>
	public static int TransparencyLevel { get; private set; }

	public static void SetTransparency(bool on)
	{
		AppSettings.Current.Transparency = on;
		AppSettings.Current.Save();
		Apply(force: false);
	}

	/// <summary>Con la trasparenza: sfondo dietro la finestra sfocato (true) o nitido (false).</summary>
	public static bool IsBlur { get; private set; } = true;

	public static void SetTransparencyBlur(bool blur)
	{
		AppSettings.Current.TransparencyBlur = blur;
		AppSettings.Current.Save();
		Apply(force: false);
	}

	public static void SetTransparencyLevel(int level)
	{
		AppSettings.Current.TransparencyLevel = Math.Clamp(level, 10, 100);
		AppSettings.Current.Save();
		Apply(force: false);
	}

	/// <summary>Chiamato dopo ogni cambio di tema effettivo.</summary>
	public static event Action? Changed;

	/// <summary>Da chiamare in OnStartup, prima di aprire la finestra.</summary>
	public static void Init()
	{
		Apply(force: true);
		SystemEvents.UserPreferenceChanged += (object _, UserPreferenceChangedEventArgs e) =>
		{
			// Nessun filtro sulla categoria: se il tema non è cambiato Apply non fa nulla.
			if (Preference is Auto or Glass)
			{
				Application.Current?.Dispatcher.BeginInvoke(() => Apply(force: false));
			}
		};
	}

	/// <summary>Preferenza salvata: auto, light, dark o glass.</summary>
	public static string Preference
	{
		get
		{
			string p = AppSettings.Current.Theme ?? Auto;
			return p is Light or Dark or Glass ? p : Auto;
		}
	}

	public static void SetPreference(string preference)
	{
		AppSettings.Current.Theme = preference;
		AppSettings.Current.Save();
		Apply(force: false);
	}

	/// <summary>Windows usa la modalità chiara per le app?</summary>
	public static bool WindowsUsesLight()
	{
		try
		{
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize");
			return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
		}
		catch
		{
			return false;
		}
	}

	private static void Apply(bool force)
	{
		bool light = Preference switch
		{
			Light => true,
			Dark => false,
			_ => WindowsUsesLight()
		};
		bool glass = Preference == Glass;
		bool transparent = AppSettings.Current.Transparency && TransparencySupported;
		int level = Math.Clamp(AppSettings.Current.TransparencyLevel, 10, 100);
		bool blur = AppSettings.Current.TransparencyBlur;
		if (!force && light == IsLight && glass == IsGlass && transparent == IsTransparent && level == TransparencyLevel && blur == IsBlur && _current != null)
		{
			return;
		}
		IsBlur = blur;
		IsLight = light;
		IsGlass = glass;
		IsTransparent = transparent;
		TransparencyLevel = level;
		Palette.Apply(light, glass);
		string file = glass ? (light ? "palette-glass-light.xaml" : "palette-glass-dark.xaml") : (light ? "palette-light.xaml" : "palette-dark.xaml");
		var dict = new ResourceDictionary
		{
			Source = new Uri("pack://application:,,,/TurboPC;component/themes/" + file, UriKind.Absolute)
		};
		OpaqueWindowBackground = dict["WindowBgBrush"] as System.Windows.Media.Brush;
		if (transparent)
		{
			MakeTranslucent(dict, light, level);
		}
		var merged = Application.Current.Resources.MergedDictionaries;
		if (_current != null)
		{
			merged.Remove(_current);
		}
		// La palette va prima degli stili, che la leggono.
		merged.Insert(0, dict);
		_current = dict;
		Changed?.Invoke();
	}

	/// <summary>
	/// Rende traslucide le superfici della palette: lo sfondo delle pagine sparisce, finestra, barre e
	/// riquadri lasciano passare lo sfondo sfocato. I colori già semitrasparenti (Vetro) restano come sono,
	/// testi e accenti restano pieni per la leggibilità.
	/// </summary>
	private static void MakeTranslucent(ResourceDictionary dict, bool light, int level)
	{
		// Opacità di ogni superficie alla trasparenza massima (100); a intensità minore si va verso il pieno.
		(string Key, double Light, double Dark)[] surfaces =
		{
			("WindowBgBrush", 0.0, 0.0),
			("SidebarBrush", 0.04, 0.03),
			("CardBrush", 0.20, 0.12),
			("CardAltBrush", 0.14, 0.08),
			("CardHoverBrush", 0.38, 0.26),
			("HeroBrush", 0.20, 0.12),
			("FieldBrush", 0.18, 0.12),
			("BadgeBgBrush", 0.14, 0.08)
		};
		double t = level / 100.0;
		// Il riquadro principale della Home resta pieno quando è colorato (es. lime di Grafite): solo se è un riquadro normale diventa vetro.
		bool heroIsCard = dict["HeroBrush"] is System.Windows.Media.SolidColorBrush hero && dict["CardBrush"] is System.Windows.Media.SolidColorBrush card && hero.Color == card.Color;
		foreach ((string key, double l, double d) in surfaces)
		{
			if (key == "HeroBrush" && !heroIsCard)
			{
				continue;
			}
			if (dict[key] is System.Windows.Media.Brush b)
			{
				double min = light ? l : d;
				dict[key] = WithAlpha(b, 1.0 - t * (1.0 - min));
			}
		}
		dict["BgBrush"] = System.Windows.Media.Brushes.Transparent;
	}

	private static System.Windows.Media.Brush WithAlpha(System.Windows.Media.Brush brush, double factor)
	{
		System.Windows.Media.Color Fade(System.Windows.Media.Color c)
		{
			// I colori pieni prendono l'opacità calcolata; quelli già trasparenti (Vetro) la tengono se è già più bassa.
			byte target = (byte)Math.Round(255 * factor);
			return System.Windows.Media.Color.FromArgb((c.A == 255) ? target : Math.Min(c.A, target), c.R, c.G, c.B);
		}
		switch (brush)
		{
			case System.Windows.Media.SolidColorBrush s:
				{
					var r = new System.Windows.Media.SolidColorBrush(Fade(s.Color));
					r.Freeze();
					return r;
				}
			case System.Windows.Media.GradientBrush g:
				{
					var r = g.CloneCurrentValue();
					foreach (System.Windows.Media.GradientStop stop in r.GradientStops)
					{
						stop.Color = Fade(stop.Color);
					}
					r.Freeze();
					return r;
				}
			default:
				return brush;
		}
	}

	/// <summary>Nome leggibile della preferenza, per l'interfaccia.</summary>
	public static string Describe(string preference)
	{
		return preference switch
		{
			Light => "Chiaro",
			Dark => "Grafite",
			Glass => "Vetro (" + (WindowsUsesLight() ? "chiaro" : "scuro") + ")",
			_ => "Segui Windows (" + (WindowsUsesLight() ? "Chiaro" : "Grafite") + ")"
		};
	}
}
