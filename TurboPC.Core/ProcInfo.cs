using System.Collections.Generic;

namespace TurboPC.Core;

public class ProcInfo
{
	public string Name { get; init; } = "";

	public string Description { get; init; } = "";

	public int Count { get; init; }

	public long Memory { get; init; }

	public List<int> Pids { get; init; } = new List<int>();

	/// <summary>Falso per i programmi che TurboPC non tocca mai.</summary>
	public bool CanClose => !StreamingApps.Is(Name, Description);

	public string? LockReason => CanClose ? null : StreamingApps.Reason;

	public string MemoryText => Fmt.Bytes(Memory);

	public string CountText
	{
		get
		{
			if (Count <= 1)
			{
				return "1 processo";
			}
			return $"{Count} processi";
		}
	}

	public string DisplayName
	{
		get
		{
			if (Description.Length <= 0)
			{
				return Name;
			}
			return Description;
		}
	}
}
