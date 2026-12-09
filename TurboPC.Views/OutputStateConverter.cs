using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>
/// Ricava lo stato di un'operazione dal titolo del pannello di output
/// («… in corso…», «… terminato», «… non riuscito») per mostrare
/// barra di avanzamento, icona e colore senza toccare il codice delle pagine.
/// ConverterParameter: "progress" (Visibility), "icon" (glifo), "brush" (colore).
/// </summary>
public sealed class OutputStateConverter : IValueConverter
{
	public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
	{
		string t = (value as string ?? "").ToLowerInvariant();
		bool running = t.Contains("in corso");
		bool failed = t.Contains("non riusc");
		switch (parameter as string)
		{
		case "progress":
			return running ? Visibility.Visible : Visibility.Collapsed;
		case "icon":
			return running ? "" : (failed ? "" : "");
		default:
			return running ? Palette.Accent : (failed ? Palette.Danger : Palette.Ok);
		}
	}

	public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
	{
		throw new NotSupportedException();
	}
}
