using System;

namespace TurboPC.Core;

public static class Fmt
{
	private static readonly string[] Units = new string[5] { "B", "KB", "MB", "GB", "TB" };

	/// <summary>Quanto tempo è passato, a parole: «questo mese», «5 mesi fa», «3 anni fa».</summary>
	public static string Ago(DateTime d, DateTime? now = null)
	{
		int days = (int)((now ?? DateTime.Today).Date - d.Date).TotalDays;
		return days < 31 ? "questo mese" : days < 60 ? "1 mese fa" : days < 365 ? days / 30 + " mesi fa" : days < 730 ? "più di 1 anno fa" : days / 365 + " anni fa";
	}

	public static string Bytes(long bytes)
	{
		if (bytes < 0)
		{
			bytes = 0L;
		}
		double num = bytes;
		int num2 = 0;
		while (num >= 1024.0 && num2 < Units.Length - 1)
		{
			num /= 1024.0;
			num2++;
		}
		if (num2 == 0)
		{
			return $"{num:0} {Units[num2]}";
		}
		return $"{num:0.##} {Units[num2]}";
	}
}
