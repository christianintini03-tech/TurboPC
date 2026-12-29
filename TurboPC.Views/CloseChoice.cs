using System.ComponentModel;
using TurboPC.Core;

namespace TurboPC.Views;

/// <summary>Un programma che si può scegliere di chiudere, nella modalità gioco e nei profili per gioco.</summary>
public sealed class CloseChoice : INotifyPropertyChanged
{
	private bool _chosen;

	public string Name { get; }

	public string Title { get; }

	public string Detail { get; }

	public string MemoryText { get; }

	public CloseChoice(GameCandidate c, bool chosen)
	{
		Name = c.Name;
		Title = c.DisplayName;
		Detail = (c.Kind == GameCloseKind.Suggested ? "Consigliato: gira in background e si chiude senza problemi" : "Programma aperto: salva prima il lavoro") + "  •  " + c.Name + ".exe";
		MemoryText = c.MemoryText;
		_chosen = chosen;
	}

	/// <summary>Un programma scelto in passato ma chiuso in questo momento: resta in elenco per poterlo togliere.</summary>
	public CloseChoice(string name)
	{
		Name = Title = name;
		Detail = name + ".exe  •  non aperto ora";
		MemoryText = "";
		_chosen = true;
	}

	public bool Chosen
	{
		get => _chosen;
		set
		{
			_chosen = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Chosen)));
		}
	}

	public event PropertyChangedEventHandler? PropertyChanged;
}
