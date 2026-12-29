using System.Linq;

namespace TurboPC.Core;

public class InstalledApp
{
	public string Name { get; init; } = "";

	public string Version { get; init; } = "";

	public string Publisher { get; init; } = "";

	public long SizeBytes { get; init; }

	public string UninstallString { get; init; } = "";

	/// <summary>Falso per i programmi che TurboPC non tocca mai.</summary>
	public bool CanUninstall => !StreamingApps.Is(Name, Publisher, UninstallString);

	public string? LockReason => CanUninstall ? null : StreamingApps.Reason;

	public string SizeText
	{
		get
		{
			if (SizeBytes <= 0)
			{
				return "—";
			}
			return Fmt.Bytes(SizeBytes);
		}
	}

	public string Details => string.Join("  •  ", new string[2]
	{
		Publisher,
		(Version.Length > 0) ? ("v" + Version) : ""
	}.Where((string s) => s.Length > 0));
}
