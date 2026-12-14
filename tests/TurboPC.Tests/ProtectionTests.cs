using System;
using System.Collections.Generic;
using System.Linq;
using TurboPC.Core;
using Xunit;

namespace TurboPC.Tests;

/// <summary>Processi simulati: nessun programma vero viene toccato.</summary>
internal sealed class FakeProcess
{
	public ProcessFacts Facts = new ProcessFacts("app", @"C:\Programmi\App\app.exe", "Esempio Srl", "App di esempio");
	public bool Running = true;
	public bool HasWindow;
	public bool PromptNow;           // mostra già una richiesta
	public bool PromptOnClose;       // alla richiesta di chiusura mostra «Salvare le modifiche?»
	public bool ClosesOnRequest;     // si chiude da sola alla richiesta di chiusura
	public bool ExitsWhenParentCloses; // processo di supporto che termina quando si chiude la finestra
	public bool HidesToTrayOnClose;   // alla richiesta di chiusura nasconde la finestra ma resta acceso
}

internal sealed class FakeOps : IProcessOps
{
	public Dictionary<int, FakeProcess> P = new Dictionary<int, FakeProcess>();
	public List<int> CloseRequests = new List<int>();
	public List<int> Killed = new List<int>();

	public ProcessFacts? Facts(int pid) => P.TryGetValue(pid, out FakeProcess? p) && p.Running ? p.Facts : null;

	public bool IsRunning(int pid) => P.TryGetValue(pid, out FakeProcess? p) && p.Running;

	public bool HasWindows(int pid) => IsRunning(pid) && P[pid].HasWindow;

	public void RequestClose(int pid)
	{
		CloseRequests.Add(pid);
		FakeProcess p = P[pid];
		if (p.PromptOnClose)
		{
			p.PromptNow = true;
		}
		else if (p.HidesToTrayOnClose)
		{
			p.HasWindow = false;
		}
		else if (p.ClosesOnRequest)
		{
			p.Running = false;
			foreach (FakeProcess helper in P.Values.Where((FakeProcess h) => h.ExitsWhenParentCloses))
			{
				helper.Running = false;
			}
		}
	}

	public bool WaitForExit(IReadOnlyCollection<int> pids, TimeSpan timeout) => !pids.Any(IsRunning);

	public bool ShowsPrompt(int pid) => IsRunning(pid) && P[pid].PromptNow;

	public void Kill(int pid)
	{
		Killed.Add(pid);
		P[pid].Running = false;
	}
}

public class ProgramCloserTests
{
	private static GameCandidate Program(GameCloseKind kind, params int[] pids) => new GameCandidate { Name = "app", DisplayName = "App", Kind = kind, Pids = pids.ToList() };

	[Fact]
	public void App_che_mostra_richiesta_di_salvataggio_non_viene_mai_forzata()
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { HasWindow = true, PromptOnClose = true };

		CloseResult r = new ProgramCloser(ops).Close(Program(GameCloseKind.App, 1));

		Assert.Equal(CloseResult.AsksToSave, r);
		Assert.Empty(ops.Killed);
		Assert.True(ops.IsRunning(1));
	}

	[Fact]
	public void Anche_un_programma_consigliato_con_richiesta_aperta_non_viene_forzato()
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { HasWindow = true, PromptOnClose = true };

		CloseResult r = new ProgramCloser(ops).Close(Program(GameCloseKind.Suggested, 1));

		Assert.Equal(CloseResult.AsksToSave, r);
		Assert.Empty(ops.Killed);
	}

	[Fact]
	public void Se_la_richiesta_e_gia_aperta_non_si_chiede_nemmeno_la_chiusura()
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { HasWindow = true, PromptNow = true };

		Assert.Equal(CloseResult.AsksToSave, new ProgramCloser(ops).Close(Program(GameCloseKind.App, 1)));
		Assert.Empty(ops.CloseRequests);
		Assert.Empty(ops.Killed);
	}

	[Fact]
	public void App_che_non_si_chiude_da_sola_resta_aperta()
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { HasWindow = true };

		Assert.Equal(CloseResult.DidNotClose, new ProgramCloser(ops).Close(Program(GameCloseKind.App, 1)));
		Assert.Empty(ops.Killed);
	}

	[Fact]
	public void App_si_chiude_normalmente_e_i_processi_di_supporto_rimasti_vengono_chiusi()
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { HasWindow = true, ClosesOnRequest = true };
		ops.P[2] = new FakeProcess(); // supporto che resta acceso

		Assert.Equal(CloseResult.Closed, new ProgramCloser(ops).Close(Program(GameCloseKind.App, 1, 2)));
		Assert.Equal(new[] { 1 }, ops.CloseRequests);
		Assert.Equal(new[] { 2 }, ops.Killed);
	}

	[Fact]
	public void App_che_va_vicino_all_orologio_viene_chiusa_e_puo_essere_riaperta()
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { HasWindow = true, HidesToTrayOnClose = true };

		CloseResult r = new ProgramCloser(ops).Close(Program(GameCloseKind.App, 1));

		Assert.Equal(CloseResult.Closed, r);
		Assert.Equal(new[] { 1 }, ops.Killed);
	}

	[Fact]
	public void Programma_in_background_consigliato_viene_chiuso()
	{
		var ops = new FakeOps();
		ops.P[5] = new FakeProcess();

		Assert.Equal(CloseResult.Closed, new ProgramCloser(ops).Close(Program(GameCloseKind.Suggested, 5)));
		Assert.Equal(new[] { 5 }, ops.Killed);
	}

	[Theory]
	[InlineData("sunshine", @"C:\Program Files\Sunshine\sunshine.exe", "LizardByte", "Sunshine")]
	[InlineData("tailscale-ipn", @"C:\Program Files\Tailscale\tailscale-ipn.exe", "Tailscale Inc.", "Tailscale")]
	[InlineData("WaveLink", @"C:\Program Files\Elgato\WaveLink\WaveLink.exe", "Corsair Memory, Inc.", "Wave Link")]
	[InlineData("StreamDeck", @"C:\Program Files\Elgato\StreamDeck\StreamDeck.exe", "Corsair Memory, Inc.", "Stream Deck")]
	[InlineData("app", @"C:\Windows\System32\app.exe", "", "")]
	[InlineData("app", null, "", "")]
	public void Controllo_finale_su_ogni_processo_blocca_i_protetti(string name, string? path, string company, string description)
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { HasWindow = true, ClosesOnRequest = true };
		// Il secondo processo dello stesso gruppo, al controllo finale, risulta protetto o illeggibile.
		ops.P[2] = new FakeProcess { Facts = new ProcessFacts(name, path, company, description) };
		var program = new GameCandidate { Name = name, DisplayName = "x", Kind = GameCloseKind.Suggested, Pids = new List<int> { 1, 2 } };
		ops.P[1].Facts = ops.P[1].Facts with { Name = name };

		Assert.Equal(CloseResult.Protected, new ProgramCloser(ops).Close(program));
		Assert.Empty(ops.CloseRequests);
		Assert.Empty(ops.Killed);
	}

	[Fact]
	public void Numero_di_processo_riusato_da_un_altro_programma_non_viene_chiuso()
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { Facts = new ProcessFacts("altro", @"C:\Programmi\altro.exe", "", "") };

		Assert.Equal(CloseResult.Protected, new ProgramCloser(ops).Close(Program(GameCloseKind.Suggested, 1)));
		Assert.Empty(ops.Killed);
	}

	[Fact]
	public void Programma_gia_chiuso()
	{
		var ops = new FakeOps();
		ops.P[1] = new FakeProcess { Running = false };

		Assert.Equal(CloseResult.AlreadyGone, new ProgramCloser(ops).Close(Program(GameCloseKind.App, 1)));
	}
}

public class GameCandidatesTests
{
	[Theory]
	[InlineData("sunshine")]
	[InlineData("Sunshine")]
	[InlineData("tailscale-ipn")]
	[InlineData("tailscaled")]
	[InlineData("Tailscale")]
	[InlineData("WaveLink")]
	[InlineData("Wave Link")]
	[InlineData("WaveLinkSE")]
	[InlineData("StreamDeck")]
	[InlineData("Stream Deck")]
	[InlineData("nvcontainer")]
	[InlineData("Taskmgr")]
	public void Nomi_sempre_protetti(string name)
	{
		Assert.True(GameCandidates.IsProtectedName(name));
	}

	[Theory]
	[InlineData("chrome")]
	[InlineData("OneDrive")]
	[InlineData("WhatsApp.Root")]
	public void Nomi_normali_non_protetti(string name)
	{
		Assert.False(GameCandidates.IsProtectedName(name));
	}

	[Fact]
	public void Protetto_anche_se_rinominato_grazie_a_produttore_o_descrizione()
	{
		Assert.True(GameCandidates.IsProtected("server", @"C:\Programmi\x\server.exe", "LizardByte", ""));
		Assert.True(GameCandidates.IsProtected("helper", @"C:\Programmi\x\helper.exe", "", "Elgato Wave Link"));
		Assert.True(GameCandidates.IsProtected("ipn", @"C:\Programmi\x\ipn.exe", "Tailscale Inc.", ""));
		Assert.False(GameCandidates.IsProtected("chrome", @"C:\Program Files\Google\Chrome\chrome.exe", "Google LLC", "Google Chrome"));
	}

	private static Dictionary<string, (long Mem, List<int> Pids)> Groups(string name, params int[] pids) =>
		new Dictionary<string, (long Mem, List<int> Pids)> { [name] = (100L, pids.ToList()) };

	private static ProcessFacts Chrome => new ProcessFacts("chrome", @"C:\Program Files\Google\Chrome\chrome.exe", "Google LLC", "Google Chrome");

	[Fact]
	public void Processo_che_si_chiude_durante_la_scansione_non_esclude_il_programma()
	{
		// Il processo 2 (una scheda di Chrome) si chiude mentre TurboPC legge l'elenco.
		List<GameCandidate> list = GameCandidates.Build(Groups("chrome", 1, 2, 3),
			(int pid) => pid == 2 ? null : Chrome,
			(int pid) => pid != 2,
			new HashSet<int> { 1 });

		GameCandidate c = Assert.Single(list);
		Assert.Equal(new[] { 1, 3 }, c.Pids);

		// E quindi la scelta salvata non viene tolta.
		var chosen = new List<string> { "chrome" };
		GameCandidates.RemoveProtectedChoices(chosen, list, new HashSet<string>(new[] { "chrome" }, StringComparer.OrdinalIgnoreCase));
		Assert.Equal(new[] { "chrome" }, chosen);
	}

	[Fact]
	public void Processo_aperto_ma_illeggibile_esclude_il_programma()
	{
		List<GameCandidate> list = GameCandidates.Build(Groups("chrome", 1, 2),
			(int pid) => pid == 2 ? null : Chrome,
			(int _) => true,
			new HashSet<int> { 1 });

		Assert.Empty(list);
	}

	[Fact]
	public void Programma_con_un_processo_protetto_viene_escluso()
	{
		List<GameCandidate> list = GameCandidates.Build(Groups("helper", 1, 2),
			(int pid) => pid == 1 ? new ProcessFacts("helper", @"C:\Programmi\x\helper.exe", "", "") : new ProcessFacts("helper", @"C:\Programmi\x\helper.exe", "Tailscale Inc.", ""),
			(int _) => true,
			new HashSet<int> { 1 });

		Assert.Empty(list);
	}

	[Fact]
	public void Scelte_salvate_da_versioni_precedenti_vengono_ripulite()
	{
		var chosen = new List<string> { "chrome", "sunshine", "tailscale-ipn", "WaveLink", "StreamDeck", "OneDrive", "misterioso" };
		var candidates = new List<GameCandidate>
		{
			new GameCandidate { Name = "chrome" },
			new GameCandidate { Name = "OneDrive" }
		};
		// «misterioso» è aperto ma non compare tra i programmi chiudibili: va tolto anche lui.
		var running = new HashSet<string>(new[] { "chrome", "OneDrive", "misterioso" }, StringComparer.OrdinalIgnoreCase);

		int removed = GameCandidates.RemoveProtectedChoices(chosen, candidates, running);

		Assert.Equal(5, removed);
		Assert.Equal(new[] { "chrome", "OneDrive" }, chosen);
	}
}
