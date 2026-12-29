using System;
using System.Threading.Tasks;
using System.Windows.Media;

namespace TurboPC.Core;

public class ActionItem
{
	public string Icon { get; init; } = "\ue90f";

	public string Title { get; init; } = "";

	public string WhatItDoes { get; init; } = "";

	public string Benefit { get; init; } = "";

	public string ButtonText { get; init; } = "Esegui";

	public Risk Risk { get; init; }

	public string? Confirm { get; init; }

	public bool IsQuick { get; init; }

	/// <summary>Scheda di TurboPC da aprire al posto di eseguire un comando (chiave di SiteMap).</summary>
	public string? Page { get; init; }

	public Func<Action<string>, Task> Run { get; init; } = (Action<string> _) => Task.CompletedTask;

	public string RiskText => Risk.ToString();

	public Brush RiskBrush => Palette.For(Risk);

	public bool ShowRisk => !IsQuick;
}
