using System;

namespace TurboPC.Core;

public class HistoryEntry
{
	public DateTime Time { get; init; }

	public string Category { get; init; } = "";

	public string Message { get; init; } = "";

	public string TimeText => Time.ToString("dd/MM/yyyy HH:mm");
}
