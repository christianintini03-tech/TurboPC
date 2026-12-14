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
	public struct MARGINS
	{
		public int Left;

		public int Right;

		public int Top;

		public int Bottom;
	}

	[DllImport("dwmapi.dll")]
	public static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref MARGINS margins);

	[StructLayout(LayoutKind.Sequential)]
	private struct AccentPolicy
	{
		public int AccentState;

		public int AccentFlags;

		public uint GradientColor;

		public int AnimationId;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct WindowCompositionAttributeData
	{
		public int Attribute;

		public nint Data;

		public int SizeOfData;
	}

	[DllImport("user32.dll")]
	private static extern int SetWindowCompositionAttribute(nint hwnd, ref WindowCompositionAttributeData data);

	/// <summary>
	/// Sfondo dietro la finestra: sfocato (senza il velo dell'acrilico) oppure nitido, cioè vetro
	/// completamente trasparente. Con on = false lo toglie. Restituisce false se Windows non lo accetta.
	/// </summary>
	public static bool SetBlurBehind(nint hwnd, bool on, bool blur = true)
	{
		// 3 = sfocatura; 2 = sfumatura trasparente (colore 0 = nessun velo); 0 = nessun effetto.
		AccentPolicy accent = on ? (blur ? new AccentPolicy { AccentState = 3 } : new AccentPolicy { AccentState = 2, AccentFlags = 2, GradientColor = 0 }) : new AccentPolicy { AccentState = 0 };
		int size = Marshal.SizeOf<AccentPolicy>();
		nint ptr = Marshal.AllocHGlobal(size);
		try
		{
			Marshal.StructureToPtr(accent, ptr, fDeleteOld: false);
			WindowCompositionAttributeData data = new WindowCompositionAttributeData { Attribute = 19, Data = ptr, SizeOfData = size };
			return SetWindowCompositionAttribute(hwnd, ref data) != 0;
		}
		catch
		{
			return false;
		}
		finally
		{
			Marshal.FreeHGlobal(ptr);
		}
	}
}
