using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace TurboPC.Core;

public class CleanCategory : INotifyPropertyChanged
{
	private bool _selected;

	private long _size = -1L;

	public string Key { get; init; } = "";

	public string Icon { get; init; } = "\ue74d";

	public string Name { get; init; } = "";

	public string WhatItDoes { get; init; } = "";

	public string Benefit { get; init; } = "";

	public bool DefaultSelected { get; init; }

	public bool IsRecycleBin { get; init; }

	public TimeSpan MinAge { get; init; }

	public List<CleanPath> Paths { get; init; } = new List<CleanPath>();

	public Func<List<CleanPath>>? DynamicPaths { get; init; }

	public Action? Before { get; init; }

	public int Count { get; set; }

	/// <summary>File trovati nell'anteprima ma lasciati stare (troppo recenti o non leggibili).</summary>
	public int Ignored { get; set; }

	public bool IsSelected
	{
		get
		{
			return _selected;
		}
		set
		{
			_selected = value;
			Raise("IsSelected");
		}
	}

	public long Size
	{
		get
		{
			return _size;
		}
		set
		{
			_size = value;
			Raise("Size");
			Raise("SizeText");
		}
	}

	public string SizeText
	{
		get
		{
			if (_size >= 0)
			{
				return Fmt.Bytes(_size);
			}
			return "…";
		}
	}

	public event PropertyChangedEventHandler? PropertyChanged;

	private void Raise(string name)
	{
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
	}
}
