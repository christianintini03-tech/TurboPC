using System.Windows.Media;
using TurboPC.Core;

namespace TurboPC.Views;

public class DriveItem
{
	public string Title { get; init; } = "";

	/// <summary>Percorso da analizzare («C:\»).</summary>
	public string Root { get; init; } = "";

	public string PercentText { get; init; } = "";

	public string Detail { get; init; } = "";

	public double UsedPercent { get; init; }

	public Brush BarBrush { get; init; } = Palette.Accent;
}
