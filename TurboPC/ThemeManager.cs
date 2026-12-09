using System;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using TurboPC.Core;

namespace TurboPC;

/// <summary>
/// Gestisce il tema: «light» = A Chiaro, «dark» = B Grafite, «auto» = segue Windows
/// (app in modalità chiara → A, scura → B). Il cambio avviene dal vivo scambiando la
/// palette nelle risorse dell'app: le operazioni in corso non vengono interrotte.
/// </summary>
public static class ThemeManager
{
	public const string Auto = "auto";

	public const string Light = "light";

	public const string Dark = "dark";

	private static ResourceDictionary? _current;

	/// <summary>Vero se il tema attivo è quello chiaro (A).</summary>
	public static bool IsLight { get; private set; }

	/// <summary>Chiamato dopo ogni cambio di tema effettivo.</summary>
	public static event Action? Changed;

	/// <summary>Da chiamare in OnStartup, prima di aprire la finestra.</summary>
	public static void Init()
	{
		Apply(force: true);
		SystemEvents.UserPreferenceChanged += (object _, UserPreferenceChangedEventArgs e) =>
		{
			// Nessun filtro sulla categoria: se il tema non è cambiato Apply non fa nulla.
			if (Preference == Auto)
			{
				Application.Current?.Dispatcher.BeginInvoke(() => Apply(force: false));
			}
		};
	}

	/// <summary>Preferenza salvata: auto, light o dark.</summary>
	public static string Preference
	{
		get
		{
			string p = AppSettings.Current.Theme ?? Auto;
			return p is Light or Dark ? p : Auto;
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
		if (!force && light == IsLight && _current != null)
		{
			return;
		}
		IsLight = light;
		Palette.Apply(light);
		var dict = new ResourceDictionary
		{
			Source = new Uri("pack://application:,,,/TurboPC;component/themes/" + (light ? "palette-light.xaml" : "palette-dark.xaml"), UriKind.Absolute)
		};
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

	/// <summary>Nome leggibile della preferenza, per l'interfaccia.</summary>
	public static string Describe(string preference)
	{
		return preference switch
		{
			Light => "Chiaro",
			Dark => "Grafite",
			_ => "Segui Windows (" + (WindowsUsesLight() ? "Chiaro" : "Grafite") + ")"
		};
	}
}
