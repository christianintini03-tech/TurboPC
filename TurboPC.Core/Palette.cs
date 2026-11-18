using System.Windows;
using System.Windows.Media;

namespace TurboPC.Core;

public static class Palette
{
	public static readonly Brush Ok = Make("#34D399");

	public static readonly Brush Warn = Make("#FBBF24");

	public static readonly Brush Danger = Make("#F87171");

	public static readonly Brush Accent = Make("#4C8DFF");

	private static Brush Make(string hex)
	{
		SolidColorBrush solidColorBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
		((Freezable)solidColorBrush).Freeze();
		return solidColorBrush;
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
