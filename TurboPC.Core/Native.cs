using System.Runtime.InteropServices;

namespace TurboPC.Core;

internal static class Native
{
	public struct MEMORYSTATUSEX
	{
		public uint dwLength;

		public uint dwMemoryLoad;

		public ulong ullTotalPhys;

		public ulong ullAvailPhys;

		public ulong ullTotalPageFile;

		public ulong ullAvailPageFile;

		public ulong ullTotalVirtual;

		public ulong ullAvailVirtual;

		public ulong ullAvailExtendedVirtual;
	}

	public struct SHQUERYRBINFO
	{
		public int cbSize;

		public long i64Size;

		public long i64NumItems;
	}

	public const uint SHERB_NOCONFIRMATION = 1u;

	public const uint SHERB_NOPROGRESSUI = 2u;

	public const uint SHERB_NOSOUND = 4u;

	public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

	[DllImport("kernel32.dll")]
	public static extern uint GetOEMCP();

	[DllImport("psapi.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool EmptyWorkingSet(nint hProcess);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	public static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	public static extern int SHEmptyRecycleBin(nint hwnd, string? pszRootPath, uint dwFlags);

	[DllImport("dwmapi.dll")]
	public static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

	[StructLayout(LayoutKind.Sequential)]
	private struct DwmBlurBehind
	{
		public int Flags;

		public int Enable;

		public nint Region;

		public int Transition;
	}

	[DllImport("dwmapi.dll")]
	private static extern int DwmEnableBlurBehindWindow(nint hwnd, ref DwmBlurBehind bb);

	[DllImport("gdi32.dll")]
	private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteObject(nint obj);

	/// <summary>
	/// Rende la finestra trasparente pixel per pixel (dove il contenuto è trasparente si vede cosa c'è dietro),
	/// lasciando la barra del titolo di Windows. Restituisce false se Windows non lo accetta.
	/// </summary>
	public static bool SetSeeThrough(nint hwnd, bool on)
	{
		// Regione vuota: Windows non sfoca nulla ma usa la trasparenza del contenuto della finestra.
		nint region = on ? CreateRectRgn(0, 0, -1, -1) : 0;
		try
		{
			DwmBlurBehind bb = new DwmBlurBehind { Flags = on ? 3 : 1, Enable = on ? 1 : 0, Region = region };
			return DwmEnableBlurBehindWindow(hwnd, ref bb) == 0;
		}
		catch
		{
			return false;
		}
		finally
		{
			if (region != 0)
			{
				DeleteObject(region);
			}
		}
	}
}
