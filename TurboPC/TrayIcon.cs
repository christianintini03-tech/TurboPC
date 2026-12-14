using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TurboPC;

/// <summary>Una voce del menu dell'icona (Id 0 = linea di separazione).</summary>
public sealed record TrayMenuItem(int Id, string Text, bool Checked = false, bool Default = false, bool Enabled = true);

/// <summary>
/// Icona nell'area di notifica (vicino all'orologio) con menu e avvisi.
/// Usa direttamente le funzioni di Windows (Shell_NotifyIcon e menu nativo):
/// niente WinForms, quindi nessuna libreria in più caricata in memoria.
/// </summary>
public sealed class TrayIcon : IDisposable
{
	private const int WM_NULL = 0x0000;
	private const int WM_CONTEXTMENU = 0x007B;
	private const int WM_TRAY = 0x8000 + 0x51; // WM_APP + 0x51
	private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
	private const int NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
	private const int NIIF_WARNING = 0x02, NIIF_USER = 0x04, NIIF_LARGE_ICON = 0x20;
	private const int NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401, NIN_BALLOONUSERCLICK = 0x0405;
	private const int MF_STRING = 0x0000, MF_GRAYED = 0x0001, MF_CHECKED = 0x0008, MF_SEPARATOR = 0x0800;
	private const int TPM_RIGHTBUTTON = 0x0002, TPM_RETURNCMD = 0x0100, TPM_BOTTOMALIGN = 0x0020;

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct NOTIFYICONDATA
	{
		public int cbSize;
		public nint hWnd;
		public int uID;
		public int uFlags;
		public int uCallbackMessage;
		public nint hIcon;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string szTip;
		public int dwState;
		public int dwStateMask;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
		public string szInfo;
		public int uVersion;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
		public string szInfoTitle;
		public int dwInfoFlags;
		public Guid guidItem;
		public nint hBalloonIcon;
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int RegisterWindowMessage(string name);

	[DllImport("user32.dll")]
	private static extern bool ChangeWindowMessageFilterEx(nint hwnd, int message, int action, nint filter);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int PrivateExtractIcons(string file, int index, int cx, int cy, nint[] icons, int[]? ids, int count, int flags);

	[DllImport("user32.dll")]
	private static extern bool DestroyIcon(nint icon);

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int index);

	[DllImport("user32.dll")]
	private static extern nint CreatePopupMenu();

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool AppendMenu(nint menu, int flags, nint id, string? text);

	[DllImport("user32.dll")]
	private static extern bool SetMenuDefaultItem(nint menu, int item, int byPosition);

	[DllImport("user32.dll")]
	private static extern int TrackPopupMenuEx(nint menu, int flags, int x, int y, nint hwnd, nint tpm);

	[DllImport("user32.dll")]
	private static extern bool DestroyMenu(nint menu);

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint hwnd);

	[DllImport("user32.dll")]
	private static extern bool PostMessage(nint hwnd, int msg, nint w, nint l);

	[DllImport("user32.dll")]
	private static extern bool GetCursorPos(out POINT p);

	[DllImport("uxtheme.dll", EntryPoint = "#135")]
	private static extern int SetPreferredAppMode(int mode);

	[DllImport("uxtheme.dll", EntryPoint = "#136")]
	private static extern void FlushMenuThemes();

	private struct POINT
	{
		public int X;
		public int Y;
	}

	private readonly HwndSource _window;
	private readonly int _taskbarCreated;
	private nint _icon;
	private string _tip;
	private bool _added;

	/// <summary>Clic sinistro sull'icona.</summary>
	public event Action? Open;

	/// <summary>Voce del menu scelta (Id della voce).</summary>
	public event Action<int>? Command;

	/// <summary>Clic sull'avviso mostrato con <see cref="Notify"/>.</summary>
	public event Action? NotificationClicked;

	/// <summary>Costruisce le voci del menu ogni volta che si apre (così rispecchiano lo stato attuale).</summary>
	public Func<IReadOnlyList<TrayMenuItem>>? MenuItems { get; set; }

	public TrayIcon(string tip)
	{
		_tip = tip;
		// Finestra invisibile che riceve i clic dell'icona.
		var p = new HwndSourceParameters("TurboPC.Tray")
		{
			Width = 0,
			Height = 0,
			WindowStyle = 0,
			ExtendedWindowStyle = 0x80 // WS_EX_TOOLWINDOW
		};
		_window = new HwndSource(p);
		_window.AddHook(WndProc);
		_taskbarCreated = RegisterWindowMessage("TaskbarCreated");
		// TurboPC gira come amministratore: senza questi permessi Esplora file (non amministratore)
		// non potrebbe avvisarlo dei clic né di quando si riavvia.
		ChangeWindowMessageFilterEx(_window.Handle, _taskbarCreated, 1, 0);
		ChangeWindowMessageFilterEx(_window.Handle, WM_TRAY, 1, 0);
		try
		{
			SetPreferredAppMode(1); // menu scuro se Windows è in modalità scura
			FlushMenuThemes();
		}
		catch
		{
		}
		_icon = LoadAppIcon();
		Add();
	}

	private static nint LoadAppIcon()
	{
		try
		{
			string? exe = Environment.ProcessPath;
			if (exe != null)
			{
				int size = Math.Max(16, GetSystemMetrics(49)); // SM_CXSMICON
				nint[] icons = new nint[1];
				if (PrivateExtractIcons(exe, 0, size, size, icons, null, 1, 0) > 0 && icons[0] != 0)
				{
					return icons[0];
				}
			}
		}
		catch
		{
		}
		return 0;
	}

	private NOTIFYICONDATA Data(int flags)
	{
		return new NOTIFYICONDATA
		{
			cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
			hWnd = _window.Handle,
			uID = 1,
			uFlags = flags,
			uCallbackMessage = WM_TRAY,
			hIcon = _icon,
			szTip = _tip,
			szInfo = "",
			szInfoTitle = ""
		};
	}

	private void Add()
	{
		NOTIFYICONDATA d = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
		_added = Shell_NotifyIcon(NIM_ADD, ref d);
		d.uVersion = 4; // NOTIFYICON_VERSION_4
		Shell_NotifyIcon(NIM_SETVERSION, ref d);
	}

	/// <summary>Testo che compare passando il mouse sull'icona.</summary>
	public string Tooltip
	{
		get => _tip;
		set
		{
			_tip = value.Length > 127 ? value.Substring(0, 127) : value;
			NOTIFYICONDATA d = Data(NIF_TIP | NIF_SHOWTIP);
			Shell_NotifyIcon(NIM_MODIFY, ref d);
		}
	}

	/// <summary>Avviso di Windows (sulle versioni recenti compare come notifica nel centro notifiche).</summary>
	public bool Notify(string title, string text, bool warning = false)
	{
		if (!_added)
		{
			Add();
		}
		NOTIFYICONDATA d = Data(NIF_INFO);
		d.szInfoTitle = title.Length > 63 ? title.Substring(0, 63) : title;
		d.szInfo = text.Length > 255 ? text.Substring(0, 254) + "…" : text;
		d.dwInfoFlags = warning ? NIIF_WARNING : (NIIF_USER | NIIF_LARGE_ICON);
		d.hBalloonIcon = _icon;
		return Shell_NotifyIcon(NIM_MODIFY, ref d);
	}

	private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg == _taskbarCreated && _taskbarCreated != 0)
		{
			// Esplora file è ripartito (per esempio con «Riavvia Esplora file»): l'icona va rimessa.
			Add();
			return 0;
		}
		if (msg != WM_TRAY)
		{
			return 0;
		}
		int ev = (int)((long)lParam & 0xFFFF);
		switch (ev)
		{
		case NIN_SELECT:
		case NIN_KEYSELECT:
			Open?.Invoke();
			handled = true;
			break;
		case WM_CONTEXTMENU:
			ShowMenu();
			handled = true;
			break;
		case NIN_BALLOONUSERCLICK:
			NotificationClicked?.Invoke();
			handled = true;
			break;
		}
		return 0;
	}

	private void ShowMenu()
	{
		IReadOnlyList<TrayMenuItem>? items = MenuItems?.Invoke();
		if (items == null || items.Count == 0)
		{
			return;
		}
		nint menu = CreatePopupMenu();
		if (menu == 0)
		{
			return;
		}
		try
		{
			foreach (TrayMenuItem it in items)
			{
				if (it.Id == 0)
				{
					AppendMenu(menu, MF_SEPARATOR, 0, null);
					continue;
				}
				int flags = MF_STRING | (it.Checked ? MF_CHECKED : 0) | (it.Enabled ? 0 : MF_GRAYED);
				AppendMenu(menu, flags, it.Id, it.Text);
				if (it.Default)
				{
					SetMenuDefaultItem(menu, it.Id, 0);
				}
			}
			GetCursorPos(out POINT pt);
			// Senza questi due passaggi il menu non si chiude cliccando altrove (comportamento noto di Windows).
			SetForegroundWindow(_window.Handle);
			int cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, pt.X, pt.Y, _window.Handle, 0);
			PostMessage(_window.Handle, WM_NULL, 0, 0);
			if (cmd != 0)
			{
				Command?.Invoke(cmd);
			}
		}
		finally
		{
			DestroyMenu(menu);
		}
	}

	public void Dispose()
	{
		NOTIFYICONDATA d = Data(0);
		Shell_NotifyIcon(NIM_DELETE, ref d);
		_added = false;
		if (_icon != 0)
		{
			DestroyIcon(_icon);
			_icon = 0;
		}
		_window.Dispose();
	}
}
