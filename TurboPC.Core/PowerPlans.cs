using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace TurboPC.Core;

public static class PowerPlans
{
	public const string UltimateTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

	private static readonly Regex GuidLine = new Regex("([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\\s*\\(([^)]*)\\)");

	private static bool IsUltimateName(string name)
	{
		return name.Contains("eccellent", StringComparison.OrdinalIgnoreCase) || name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase);
	}

	public static bool IsUltimateActive()
	{
		Match m = GuidLine.Match(Cmd.Run("powercfg.exe", "/getactivescheme").Output);
		return m.Success && (m.Groups[1].Value.Equals(UltimateTemplate, StringComparison.OrdinalIgnoreCase) || IsUltimateName(m.Groups[2].Value));
	}

	public static void ActivateUltimate()
	{
		string? guid = GuidLine.Matches(Cmd.Run("powercfg.exe", "-list").Output).Cast<Match>().Where((Match m) => m.Groups[1].Value.Equals(UltimateTemplate, StringComparison.OrdinalIgnoreCase) || IsUltimateName(m.Groups[2].Value)).Select((Match m) => m.Groups[1].Value).FirstOrDefault();
		if (guid == null)
		{
			Match created = GuidLine.Match(Cmd.Run("powercfg.exe", "-duplicatescheme " + UltimateTemplate).Output);
			guid = created.Success ? created.Groups[1].Value : null;
		}
		if (guid == null || Cmd.Run("powercfg.exe", "/setactive " + guid).ExitCode != 0)
		{
			throw new InvalidOperationException("Il piano «Prestazioni eccellenti» non è disponibile su questo dispositivo (succede su alcuni portatili con Modern Standby). Usa «Prestazioni elevate».");
		}
	}
}
