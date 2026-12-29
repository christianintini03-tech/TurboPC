using System;
using System.Collections.Generic;
using System.Linq;

namespace TurboPC.Core;

/// <summary>Una scheda del programma: chiave usata per aprirla, titolo, icona, sezione e parole in più per la ricerca (anche i nomi vecchi).</summary>
public sealed record SitePage(string Key, string Title, string Icon, string Section, string Keywords);

/// <summary>Una voce del menu laterale. Se ha più schede si scelgono in alto nella pagina.</summary>
public sealed record SiteSection(string Key, string Title, string Icon, bool InMenu = true);

/// <summary>
/// Tutte le sezioni e le schede di TurboPC in un posto solo: da qui nascono il menu, le schede, la ricerca rapida
/// e i collegamenti tra le pagine. Le chiavi delle versioni precedenti restano valide (vedi <see cref="OldKeys"/>).
/// </summary>
public static class SiteMap
{
	public static readonly IReadOnlyList<SiteSection> Sections = new[]
	{
		new SiteSection("home", "Home", "\uE80F"),
		new SiteSection("pulizia", "Pulizia e spazio", "\uEA99"),
		new SiteSection("prestazioni", "Prestazioni", "\uE945"),
		new SiteSection("lab", "Benchmark Lab", "\uE9D5"),
		new SiteSection("pc", "Gestione PC", "\uE977"),
		new SiteSection("windows", "Strumenti di Windows", "\uEC7A"),
		new SiteSection("cronologia", "Cronologia", "\uE81C"),
		new SiteSection("impostazioni", "Impostazioni", "\uE713", InMenu: false)
	};

	public static readonly IReadOnlyList<SitePage> Pages = new[]
	{
		new SitePage("home", "Home", "\uE80F", "home", "stato boost panoramica riepilogo ram cpu gpu"),

		new SitePage("clean", "File inutili", "\uEA99", "pulizia", "pulizia file temporanei cache cestino spazio log pulire"),
		new SitePage("storage", "Archiviazione", "\uEDA2", "pulizia", "dischi spazio ssd partizioni"),
		new SitePage("folder", "Analisi cartella", "\uE8B7", "pulizia", "file grandi duplicati riorganizza cartelle"),
		new SitePage("apps", "App installate", "\uE71D", "pulizia", "programmi installati disinstalla winget reinstallare formattazione"),

		new SitePage("tweaks", "Ottimizzazioni", "\uEC4A", "prestazioni", "ottimizzazioni registro servizi privacy gaming prestazioni impostazioni windows"),
		new SitePage("startup", "Avvio automatico", "\uE7E8", "prestazioni", "esecuzione automatica programmi all'avvio accensione lenta"),
		new SitePage("processes", "Programmi aperti", "\uE9D9", "prestazioni", "processi task manager programmi aperti chiudi termina memoria"),
		new SitePage("slow", "Cosa rallenta il PC", "\uE9D9", "prestazioni", "misura cpu disco letture scritture lento"),

		new SitePage("bench", "Prove", "\uEC4A", "lab", "benchmark e salute test velocità punteggio confronto altri pc esporta"),
		new SitePage("fps", "FPS dei giochi", "\uE9D2", "lab", "confronto fps presentmon frametime 1% low registra partita csv"),
		new SitePage("results", "Storico e confronto", "\uE9D5", "lab", "benchmark lab prove ripetute confronto prima dopo importa cinebench crystaldiskmark presentmon frametime andamento nel tempo punteggio"),
		new SitePage("snapshots", "Fotografie del PC", "\uE722", "lab", "snapshot stato del pc cosa è cambiato versioni driver windows prima dopo aggiornamento"),
		new SitePage("stress", "Stress test", "\uE945", "lab", "temperatura stabilità alimentatore surriscaldamento"),

		new SitePage("hardware", "Hardware e sensori", "\uE977", "pc", "gestione pc inventario hardware versioni bios sensori temperature consumi rapporto"),
		new SitePage("drivers", "Driver e aggiornamenti", "\uE895", "pc", "windows update aggiornamenti driver nvidia winget store gestione dispositivi aggiorna programmi app"),
		new SitePage("diagnosis", "Stabilità e diagnosi", "\uE9D9", "pc", "diagnosi problemi errori registro eventi crash whea schermata blu blocchi"),
		new SitePage("disks", "Salute dei dischi", "\uEDA2", "pc", "smart ssd vita residua temperatura disco errori"),
		new SitePage("game", "Modalità gioco", "\uE7FC", "pc", "gioco giochi gaming partita chiudi programmi"),
		new SitePage("gameprofiles", "Profili per gioco", "\uE7FC", "pc", "profilo gaming singolo gioco scheda video hz frequenza schermo"),
		new SitePage("backup", "Copie e ripristino", "\uE777", "pc", "backup copia dati annulla tornare indietro rollback punto di ripristino"),

		new SitePage("repair", "Protezione e riparazione", "\uE83D", "windows", "sfc dism antivirus defender ripara stampa spooler punto di ripristino"),
		new SitePage("network", "Rete", "\uE774", "windows", "internet wifi dns connessione ip"),
		new SitePage("tools", "Scorciatoie", "\uEC7A", "windows", "strumenti pannello di controllo gestione attività servizi"),

		new SitePage("history", "Cronologia", "\uE81C", "cronologia", "cronologia modifiche registro storico annulla"),
		new SitePage("settings", "Impostazioni", "\uE713", "impostazioni", "impostazioni aspetto tema colori chiaro scuro vetro trasparenza aggiornamenti versione boost intelligente avvisi orologio avvio con windows")
	};

	/// <summary>Chiavi usate dalle versioni precedenti (avvisi, collegamenti) e scheda che le sostituisce.</summary>
	public static readonly IReadOnlyDictionary<string, string> OldKeys = new Dictionary<string, string>();

	public static IReadOnlyList<SitePage> Tabs(string section) => Pages.Where((SitePage p) => p.Section == section).ToList();

	public static SiteSection SectionOf(SitePage page) => Sections.First((SiteSection s) => s.Key == page.Section);

	/// <summary>
	/// Scheda per una chiave: di scheda, vecchia, o di sezione (in quel caso l'ultima scheda aperta o la prima).
	/// Null se la chiave non esiste: chi chiama non deve finire per sbaglio su un'altra pagina.
	/// </summary>
	public static SitePage? Find(string key, IReadOnlyDictionary<string, string>? lastTab = null)
	{
		if (OldKeys.TryGetValue(key, out string? now))
		{
			key = now;
		}
		if (Pages.FirstOrDefault((SitePage p) => p.Key == key) is SitePage page)
		{
			return page;
		}
		if (lastTab != null && lastTab.TryGetValue(key, out string? last) && Pages.FirstOrDefault((SitePage p) => p.Key == last && p.Section == key) is SitePage open)
		{
			return open;
		}
		return Pages.FirstOrDefault((SitePage p) => p.Section == key);
	}
}
