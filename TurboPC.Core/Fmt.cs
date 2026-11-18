namespace TurboPC.Core;

public static class Fmt
{
	private static readonly string[] Units = new string[5] { "B", "KB", "MB", "GB", "TB" };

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
