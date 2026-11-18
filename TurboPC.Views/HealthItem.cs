using System.Windows.Media;
using TurboPC.Core;

namespace TurboPC.Views;

public class HealthItem
{
	public string Icon { get; init; } = "\ue73e";

	public string Title { get; init; } = "";

	public string Detail { get; init; } = "";

	public string ButtonText { get; init; } = "";

	public string Target { get; init; } = "";

	public Brush StateBrush { get; init; } = Palette.Ok;

	public bool HasAction => Target.Length > 0;
}
