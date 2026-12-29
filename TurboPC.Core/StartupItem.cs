using System.ComponentModel;
using Microsoft.Win32;

namespace TurboPC.Core;

public class StartupItem : INotifyPropertyChanged
{
	private bool _enabled;

	public string Name { get; init; } = "";

	public string Command { get; init; } = "";

	public string Source { get; init; } = "";

	public RegistryHive ApprovedHive { get; init; }

	public string ApprovedKey { get; init; } = "Run";

	public string ApprovedName { get; init; } = "";

	/// <summary>Falso per le voci che TurboPC non tocca mai.</summary>
	public bool CanChange => !StreamingApps.Is(Name, Command, ApprovedName);

	public string? LockReason => CanChange ? null : StreamingApps.Reason;

	public bool IsEnabled
	{
		get
		{
			return _enabled;
		}
		set
		{
			_enabled = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsEnabled"));
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("StateText"));
		}
	}

	public string StateText
	{
		get
		{
			if (!_enabled)
			{
				return "Disattivata";
			}
			return "Attiva";
		}
	}

	public event PropertyChangedEventHandler? PropertyChanged;
}
