using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Media;

namespace TurboPC.Core;

public class Tweak : INotifyPropertyChanged
{
	private bool _isOn;

	public string Id { get; init; } = "";

	public string Category { get; init; } = "";

	public string Title { get; init; } = "";

	public string WhatItDoes { get; init; } = "";

	public string Benefit { get; init; } = "";

	public string Note { get; init; } = "";

	public Risk Risk { get; init; }

	public bool Recommended { get; init; }

	public bool Win11Only { get; init; }

	public string RestartText { get; init; } = "";

	public List<RegSet> Reg { get; init; } = new List<RegSet>();

	public List<SvcSet> Services { get; init; } = new List<SvcSet>();

	public Func<bool>? CustomCheck { get; init; }

	public Action? CustomApply { get; init; }

	public Action? CustomRevert { get; init; }

	public string RiskText => Risk.ToString();

	public Brush RiskBrush => Palette.For(Risk);

	public bool HasNote => Note.Length > 0;

	public bool HasRestart => RestartText.Length > 0;

	public bool IsAvailable
	{
		get
		{
			if (Win11Only)
			{
				return SystemInfo.IsWindows11;
			}
			return true;
		}
	}

	public bool IsOn => _isOn;

	public event PropertyChangedEventHandler? PropertyChanged;

	public void SetState(bool on)
	{
		_isOn = on;
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsOn"));
	}

	public bool Check()
	{
		try
		{
			bool result = false;
			foreach (RegSet item in Reg)
			{
				result = true;
				object obj = RegUtil.Get(item.Hive, item.Path, item.Name);
				if (obj == null)
				{
					if (!item.OnIfMissing)
					{
						return false;
					}
				}
				else if (!RegUtil.Matches(obj, item.On))
				{
					return false;
				}
			}
			foreach (SvcSet service in Services)
			{
				int? start = Svc.GetStart(service.Name);
				if (start.HasValue)
				{
					result = true;
					if (start != 4)
					{
						return false;
					}
				}
			}
			if (CustomCheck != null)
			{
				result = true;
				if (!CustomCheck())
				{
					return false;
				}
			}
			return result;
		}
		catch
		{
			return false;
		}
	}

	public void Apply()
	{
		foreach (RegSet item in Reg)
		{
			RegUtil.Set(item.Hive, item.Path, item.Name, item.On, item.Kind);
		}
		foreach (SvcSet service in Services)
		{
			Svc.Disable(service.Name);
		}
		CustomApply?.Invoke();
	}

	public void Revert()
	{
		foreach (RegSet item in Reg)
		{
			if (item.Off == null)
			{
				RegUtil.Delete(item.Hive, item.Path, item.Name);
			}
			else
			{
				RegUtil.Set(item.Hive, item.Path, item.Name, item.Off, item.Kind);
			}
		}
		foreach (SvcSet service in Services)
		{
			Svc.Restore(service.Name, service.DefaultStart);
		}
		CustomRevert?.Invoke();
	}
}
