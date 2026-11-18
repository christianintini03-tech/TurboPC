using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace TurboPC.Core;

public static class TweakCatalog
{
	private static List<Tweak>? _all;

	private const string Str = "str";

	private const string Desktop = "Control Panel\\Desktop";

	private const string ExplorerAdv = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";

	private const string Cdm = "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager";

	private const string SysProfile = "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile";

	private const string ClassicMenuKey = "Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

	private const string PlanHigh = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

	private const string PlanBalanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

	public static List<Tweak> All => _all ?? (_all = Build());

	private static RegSet Cu(string path, string name, object on, object? off, string? kind = null, bool onIfMissing = false)
	{
		return new RegSet(RegistryHive.CurrentUser, path, name, on, off, (kind == "str") ? RegistryValueKind.String : RegistryValueKind.DWord, onIfMissing);
	}

	private static RegSet Lm(string path, string name, object on, object? off, string? kind = null)
	{
		return new RegSet(RegistryHive.LocalMachine, path, name, on, off, (kind == "str") ? RegistryValueKind.String : RegistryValueKind.DWord);
	}

	private static List<Tweak> Build()
	{
		return new List<Tweak>
		{
			new Tweak
			{
				Id = "power_ultimate",
				Category = "Prestazioni",
				Title = "Piano energetico «Prestazioni eccellenti»",
				WhatItDoes = "Attiva il piano di alimentazione più spinto di Windows (Ultimate Performance): elimina ogni micro-risparmio energetico di processore, dischi, USB e PCI Express, così l'hardware è sempre pronto alla massima velocità. Se il piano è nascosto, TurboPC lo crea.",
				Benefit = "Il massimo della reattività per giochi, rendering, compilazione e lavori pesanti sui PC fissi: niente ritardi quando il processore deve «svegliarsi».",
				Note = "Si esclude con «Prestazioni elevate»: ne puoi tenere attivo solo uno. Consuma un po' di più anche a riposo: sconsigliato sui portatili a batteria. Spegnendo l'interruttore torni al piano «Bilanciato».",
				Risk = Risk.Sicuro,
				CustomCheck = () => PowerPlans.IsUltimateActive(),
				CustomApply = () => PowerPlans.ActivateUltimate(),
				CustomRevert = () =>
				{
					Cmd.Run("powercfg.exe", "/setactive 381b4222-f694-41f0-9685-ff5bb260df2e");
				}
			},
			new Tweak
			{
				Id = "power_high",
				Category = "Prestazioni",
				Title = "Piano energetico «Prestazioni elevate»",
				WhatItDoes = "Passa al piano di alimentazione «Prestazioni elevate»: il processore non scende alle frequenze più basse e dischi e porte USB non entrano in risparmio energetico.",
				Benefit = "Risposta più pronta sotto carico e meno micro-rallentamenti in giochi, rendering e programmi pesanti. Ideale sui PC fissi.",
				Note = "Si esclude con «Prestazioni eccellenti»: ne puoi tenere attivo solo uno. Sui portatili aumenta consumi e temperature: usalo quando sei collegato alla corrente.",
				Risk = Risk.Sicuro,
				CustomCheck = () => Cmd.Run("powercfg.exe", "/getactivescheme").Output.Contains("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", StringComparison.OrdinalIgnoreCase),
				CustomApply = () =>
				{
					if (Cmd.Run("powercfg.exe", "/setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c").ExitCode != 0)
					{
						throw new InvalidOperationException("Il piano «Prestazioni elevate» non è disponibile su questo dispositivo (succede su alcuni portatili con Modern Standby).");
					}
				},
				CustomRevert = () =>
				{
					Cmd.Run("powercfg.exe", "/setactive 381b4222-f694-41f0-9685-ff5bb260df2e");
				}
			},
			new Tweak
			{
				Id = "startup_delay",
				Category = "Prestazioni",
				Title = "Elimina il ritardo delle app all'avvio",
				WhatItDoes = "Windows aspetta alcuni secondi dopo l'accesso prima di lanciare le app di avvio automatico. Questa modifica azzera l'attesa.",
				Benefit = "Dopo l'accensione il PC è pronto all'uso prima, perché le app in avvio partono subito invece che in ritardo.",
				Risk = Risk.Sicuro,
				Recommended = true,
				RestartText = "Effetto dal prossimo accesso",
				Reg = { Cu("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Serialize", "StartupDelayInMSec", 0, null) }
			},
			new Tweak
			{
				Id = "menu_delay",
				Category = "Prestazioni",
				Title = "Menu più reattivi",
				WhatItDoes = "Riduce da 400 a 50 millisecondi il ritardo con cui Windows apre i sottomenu quando ci passi sopra con il mouse.",
				Benefit = "L'interfaccia sembra più scattante: i menu si aprono quasi istantaneamente.",
				Risk = Risk.Sicuro,
				Recommended = true,
				RestartText = "Richiede disconnessione",
				Reg = { Cu("Control Panel\\Desktop", "MenuShowDelay", "50", "400", "str") }
			},
			new Tweak
			{
				Id = "anim_off",
				Category = "Prestazioni",
				Title = "Disattiva le animazioni delle finestre",
				WhatItDoes = "Spegne le animazioni di apertura, riduzione a icona e ingrandimento delle finestre e quelle della barra delle applicazioni.",
				Benefit = "Le finestre compaiono subito. Su PC datati o con scheda video integrata alleggerisce il carico sulla grafica.",
				Note = "È una scelta anche estetica: l'interfaccia risulta più «secca».",
				Risk = Risk.Sicuro,
				RestartText = "Richiede disconnessione",
				Reg = 
				{
					Cu("Control Panel\\Desktop\\WindowMetrics", "MinAnimate", "0", "1", "str"),
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarAnimations", 0, 1)
				}
			},
			new Tweak
			{
				Id = "transparency_off",
				Category = "Prestazioni",
				Title = "Disattiva gli effetti di trasparenza",
				WhatItDoes = "Rimuove l'effetto vetro/sfocatura da menu Start, barra delle applicazioni e finestre.",
				Benefit = "Meno lavoro per la scheda video e leggero risparmio di batteria; utile soprattutto su hardware poco potente.",
				Risk = Risk.Sicuro,
				Reg = { Cu("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "EnableTransparency", 0, 1) }
			},
			new Tweak
			{
				Id = "bg_apps",
				Category = "Prestazioni",
				Title = "Blocca le app in background",
				WhatItDoes = "Impedisce alle app dello Store (Meteo, Notizie, Xbox, ecc.) di restare attive quando non le stai usando.",
				Benefit = "Meno RAM e CPU occupate, meno traffico di rete e più autonomia sui portatili.",
				Note = "Le app dello Store non riceveranno notifiche né si aggiorneranno finché non le apri (es. Posta, Calendario).",
				Risk = Risk.Moderato,
				Reg = { Lm("SOFTWARE\\Policies\\Microsoft\\Windows\\AppPrivacy", "LetAppsRunInBackground", 2, null) }
			},
			new Tweak
			{
				Id = "fast_shutdown",
				Category = "Prestazioni",
				Title = "Spegnimento più rapido",
				WhatItDoes = "Riduce il tempo che Windows concede a programmi e servizi bloccati prima di chiuderli forzatamente allo spegnimento.",
				Benefit = "Spegnimento e riavvio più veloci, senza la schermata «questa app impedisce l'arresto».",
				Note = "Se spegni con un documento non salvato, il programma viene chiuso senza chiederti conferma.",
				Risk = Risk.Moderato,
				RestartText = "Richiede riavvio",
				Reg = 
				{
					Cu("Control Panel\\Desktop", "AutoEndTasks", "1", null, "str"),
					Cu("Control Panel\\Desktop", "HungAppTimeout", "2000", null, "str"),
					Cu("Control Panel\\Desktop", "WaitToKillAppTimeout", "3000", null, "str"),
					Lm("SYSTEM\\CurrentControlSet\\Control", "WaitToKillServiceTimeout", "2500", "5000", "str")
				}
			},
			new Tweak
			{
				Id = "hibernate_off",
				Category = "Prestazioni",
				Title = "Disattiva l'ibernazione",
				WhatItDoes = "Spegne la funzione di ibernazione ed elimina il file nascosto hiberfil.sys dal disco di sistema.",
				Benefit = "Recupera diversi GB di spazio (di solito il 40% della RAM installata: circa 6 GB con 16 GB di RAM).",
				Note = "Perdi l'ibernazione e l'«Avvio rapido». Sconsigliato sui portatili se usi l'ibernazione per non perdere il lavoro a batteria scarica.",
				Risk = Risk.Moderato,
				CustomCheck = () => RegUtil.Matches(RegUtil.Get(RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\Power", "HibernateEnabled"), 0),
				CustomApply = () =>
				{
					Cmd.Run("powercfg.exe", "/hibernate off");
				},
				CustomRevert = () =>
				{
					Cmd.Run("powercfg.exe", "/hibernate on");
				}
			},
			new Tweak
			{
				Id = "game_mode",
				Category = "Gaming",
				Title = "Attiva la Modalità gioco",
				WhatItDoes = "Abilita la Modalità gioco di Windows: durante un gioco il sistema gli dà priorità e rimanda aggiornamenti e attività in background.",
				Benefit = "Frame rate più stabile e meno scatti causati da Windows Update o da altre attività mentre giochi.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = 
				{
					Cu("Software\\Microsoft\\GameBar", "AutoGameModeEnabled", 1, 0, null, onIfMissing: true),
					Cu("Software\\Microsoft\\GameBar", "AllowAutoGameMode", 1, 0, null, onIfMissing: true)
				}
			},
			new Tweak
			{
				Id = "game_dvr_off",
				Category = "Gaming",
				Title = "Disattiva la registrazione in background (Game DVR)",
				WhatItDoes = "Spegne la funzione di Xbox Game Bar che registra continuamente il gioco in sottofondo per poter salvare «gli ultimi 30 secondi».",
				Benefit = "Libera CPU, GPU e disco durante il gioco: qualche FPS in più e meno micro-scatti, soprattutto su PC di fascia media.",
				Note = "Non potrai più salvare clip «a posteriori». La registrazione manuale resta disponibile riattivando l'opzione.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = 
				{
					Cu("System\\GameConfigStore", "GameDVR_Enabled", 0, 1),
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\GameDVR", "AppCaptureEnabled", 0, 1)
				}
			},
			new Tweak
			{
				Id = "hags",
				Category = "Gaming",
				Title = "Pianificazione GPU con accelerazione hardware",
				WhatItDoes = "Affida alla scheda video (invece che alla CPU) la gestione della propria coda di lavoro (HAGS).",
				Benefit = "Può ridurre la latenza e alleggerire la CPU nei giochi; è inoltre richiesta da tecnologie come DLSS Frame Generation.",
				Note = "Serve una scheda video recente con driver aggiornati. Se noti instabilità o cali, disattivala.",
				Risk = Risk.Moderato,
				RestartText = "Richiede riavvio",
				Reg = { Lm("SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers", "HwSchMode", 2, 1) }
			},
			new Tweak
			{
				Id = "net_throttle",
				Category = "Gaming",
				Title = "Rimuovi il limite di rete multimediale",
				WhatItDoes = "Windows limita i pacchetti di rete elaborati mentre è in riproduzione audio/video e riserva il 20% della CPU ai processi in background. Questa modifica toglie il limite di rete e porta la riserva al 10%.",
				Benefit = "Può ridurre la latenza (ping) e gli scatti nei giochi online su connessioni veloci.",
				Note = "Beneficio variabile e spesso piccolo. In rari casi può causare disturbi audio durante trasferimenti di rete intensi.",
				Risk = Risk.Avanzato,
				RestartText = "Richiede riavvio",
				Reg = 
				{
					Lm("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile", "NetworkThrottlingIndex", -1, 10),
					Lm("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile", "SystemResponsiveness", 10, 20)
				}
			},
			new Tweak
			{
				Id = "mouse_accel_off",
				Category = "Gaming",
				Title = "Disattiva l'accelerazione del mouse",
				WhatItDoes = "Spegne «Aumenta precisione puntatore»: il cursore si sposta in proporzione esatta al movimento della mano, a qualsiasi velocità.",
				Benefit = "Mira più costante e prevedibile negli sparatutto e nei lavori di precisione.",
				Note = "È una preferenza personale: all'inizio il puntatore può sembrare più lento.",
				Risk = Risk.Sicuro,
				RestartText = "Richiede disconnessione",
				Reg = 
				{
					Cu("Control Panel\\Mouse", "MouseSpeed", "0", "1", "str"),
					Cu("Control Panel\\Mouse", "MouseThreshold1", "0", "6", "str"),
					Cu("Control Panel\\Mouse", "MouseThreshold2", "0", "10", "str")
				}
			},
			new Tweak
			{
				Id = "telemetry",
				Category = "Privacy",
				Title = "Riduci la telemetria di Windows",
				WhatItDoes = "Imposta la raccolta dei dati di diagnostica al livello minimo e disattiva i servizi che li inviano a Microsoft (DiagTrack e dmwappushservice).",
				Benefit = "Più privacy, meno attività di disco, CPU e rete in background.",
				Note = "In Impostazioni comparirà la scritta «Alcune impostazioni sono gestite dall'organizzazione»: è normale.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = { Lm("SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection", "AllowTelemetry", 0, null) },
				Services = 
				{
					new SvcSet("DiagTrack", 2),
					new SvcSet("dmwappushservice", 3)
				}
			},
			new Tweak
			{
				Id = "ad_id",
				Category = "Privacy",
				Title = "Disattiva l'ID pubblicità",
				WhatItDoes = "Impedisce alle app di usare il tuo identificativo pubblicitario per tracciarti e mostrarti annunci personalizzati.",
				Benefit = "Meno tracciamento tra un'app e l'altra. Nessun effetto negativo sul funzionamento del PC.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = { Cu("Software\\Microsoft\\Windows\\CurrentVersion\\AdvertisingInfo", "Enabled", 0, 1) }
			},
			new Tweak
			{
				Id = "suggestions",
				Category = "Privacy",
				Title = "Blocca suggerimenti e app promosse",
				WhatItDoes = "Disattiva i «consigli» nel menu Start e nelle Impostazioni, i suggerimenti nella schermata di blocco e l'installazione automatica di app sponsorizzate.",
				Benefit = "Niente pubblicità nel sistema e niente app indesiderate scaricate a tua insaputa: meno spazio e banda sprecati.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = 
				{
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0, 1),
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0, 1),
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SoftLandingEnabled", 0, 1),
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-338388Enabled", 0, 1),
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-338389Enabled", 0, 1),
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-353694Enabled", 0, 1),
					Cu("Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-353696Enabled", 0, 1)
				}
			},
			new Tweak
			{
				Id = "bing_search",
				Category = "Privacy",
				Title = "Togli i risultati web dalla ricerca di Start",
				WhatItDoes = "La ricerca del menu Start mostra solo app, file e impostazioni del PC, senza inviare a Bing quello che digiti.",
				Benefit = "Ricerca più veloce e pulita, e ciò che scrivi resta sul tuo PC.",
				Risk = Risk.Sicuro,
				Recommended = true,
				RestartText = "Richiede disconnessione",
				Reg = { Cu("Software\\Policies\\Microsoft\\Windows\\Explorer", "DisableSearchBoxSuggestions", 1, null) }
			},
			new Tweak
			{
				Id = "activity_history",
				Category = "Privacy",
				Title = "Disattiva la cronologia attività",
				WhatItDoes = "Impedisce a Windows di registrare app, file e siti che apri e di sincronizzare questo elenco con il tuo account Microsoft.",
				Benefit = "Più privacy e meno scritture e sincronizzazioni in background.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = 
				{
					Lm("SOFTWARE\\Policies\\Microsoft\\Windows\\System", "PublishUserActivities", 0, null),
					Lm("SOFTWARE\\Policies\\Microsoft\\Windows\\System", "UploadUserActivities", 0, null)
				}
			},
			new Tweak
			{
				Id = "tailored",
				Category = "Privacy",
				Title = "Disattiva le esperienze personalizzate",
				WhatItDoes = "Impedisce a Microsoft di usare i dati di diagnostica del tuo PC per proporti consigli e pubblicità su misura.",
				Benefit = "Meno profilazione, nessun impatto sulle funzioni di Windows.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = { Cu("Software\\Microsoft\\Windows\\CurrentVersion\\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1) }
			},
			new Tweak
			{
				Id = "show_ext",
				Category = "Interfaccia",
				Title = "Mostra le estensioni dei file",
				WhatItDoes = "Esplora file mostra sempre l'estensione (.pdf, .exe, .docx…) accanto al nome di ogni file.",
				Benefit = "Sicurezza: riconosci subito un file pericoloso travestito, ad esempio «fattura.pdf.exe».",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = { Cu("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "HideFileExt", 0, 1) }
			},
			new Tweak
			{
				Id = "widgets_off",
				Category = "Interfaccia",
				Title = "Disattiva Widget / Notizie e interessi",
				WhatItDoes = "Toglie dalla barra delle applicazioni il pulsante Widget (Windows 11) o «Notizie e interessi» (Windows 10), li blocca con i criteri di sistema e chiude subito i processi dei widget.",
				Benefit = "Libera RAM (i widget tengono aperti processi del browser Edge) e toglie notizie e meteo che si aprono per sbaglio.",
				Note = "La barra delle applicazioni si riavvia per qualche secondo: le finestre di Esplora file aperte verranno chiuse.",
				Risk = Risk.Sicuro,
				RestartText = "Effetto immediato",
				Reg =
				{
					Lm("SOFTWARE\\Policies\\Microsoft\\Dsh", "AllowNewsAndInterests", 0, null),
					Lm("SOFTWARE\\Policies\\Microsoft\\Windows\\Windows Feeds", "EnableFeeds", 0, null)
				},
				CustomApply = () => WidgetsHelper.Set(disable: true),
				CustomRevert = () => WidgetsHelper.Set(disable: false)
			},
			new Tweak
			{
				Id = "classic_menu",
				Category = "Interfaccia",
				Win11Only = true,
				Title = "Menu contestuale classico (Windows 11)",
				WhatItDoes = "Il clic destro apre direttamente il menu completo in stile Windows 10, senza dover premere «Mostra altre opzioni».",
				Benefit = "Un clic in meno per ogni operazione e menu che si apre più rapidamente.",
				Risk = Risk.Sicuro,
				RestartText = "Riavvia Esplora file",
				CustomCheck = () =>
				{
					using RegistryKey registryKey = Registry.CurrentUser.OpenSubKey("Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\\InprocServer32");
					return registryKey != null;
				},
				CustomApply = () =>
				{
					using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey("Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\\InprocServer32");
					registryKey.SetValue("", "", RegistryValueKind.String);
				},
				CustomRevert = () =>
				{
					Registry.CurrentUser.DeleteSubKeyTree("Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", throwOnMissingSubKey: false);
				}
			},
			new Tweak
			{
				Id = "unused_services",
				Category = "Servizi",
				Title = "Disattiva i servizi raramente usati",
				WhatItDoes = "Disattiva Fax, Mappe scaricate (MapsBroker), Modalità demo per negozi (RetailDemo) e Condivisione in rete di Windows Media Player.",
				Benefit = "Meno processi in background e meno superficie d'attacco, senza effetti sull'uso normale del PC.",
				Note = "Lasciali attivi solo se usi un fax, le mappe offline o condividi la libreria di Media Player in rete.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Services = 
				{
					new SvcSet("Fax", 3),
					new SvcSet("MapsBroker", 2),
					new SvcSet("RetailDemo", 3),
					new SvcSet("WMPNetworkSvc", 3)
				}
			},
			new Tweak
			{
				Id = "xbox_services",
				Category = "Servizi",
				Title = "Disattiva i servizi Xbox",
				WhatItDoes = "Disattiva i servizi Xbox Live (accesso, salvataggi cloud, rete) e quello per gli accessori Xbox.",
				Benefit = "Meno servizi in memoria se non usi giochi del Microsoft Store, Game Pass o l'app Xbox.",
				Note = "NON attivarla se giochi con Game Pass / app Xbox o usi funzioni Xbox Live: smetterebbero di funzionare.",
				Risk = Risk.Moderato,
				Services = 
				{
					new SvcSet("XblAuthManager", 3),
					new SvcSet("XblGameSave", 3),
					new SvcSet("XboxNetApiSvc", 3),
					new SvcSet("XboxGipSvc", 3)
				}
			},
			new Tweak
			{
				Id = "sysmain",
				Category = "Servizi",
				Title = "Disattiva SysMain (Superfetch)",
				WhatItDoes = "Ferma il servizio che precarica in RAM i programmi che usi più spesso.",
				Benefit = "Sui PC con disco meccanico (HDD) o poca RAM elimina i lunghi periodi di «disco al 100%» dopo l'avvio.",
				Note = "Con un SSD e RAM sufficiente conviene lasciarlo attivo: disattivarlo può rallentare l'apertura dei programmi.",
				Risk = Risk.Avanzato,
				Services = 
				{
					new SvcSet("SysMain", 2)
				}
			},
			new Tweak
			{
				Id = "wsearch",
				Category = "Servizi",
				Title = "Disattiva l'indicizzazione di Windows Search",
				WhatItDoes = "Ferma il servizio che analizza continuamente i file per rendere immediata la ricerca.",
				Benefit = "Meno uso di disco e CPU in background; utile su PC lenti con HDD.",
				Note = "La ricerca in Start, Esplora file e Outlook diventa molto più lenta. Sconsigliata se cerchi spesso i file.",
				Risk = Risk.Avanzato,
				Services = 
				{
					new SvcSet("WSearch", 2)
				}
			},
			new Tweak
			{
				Id = "delivery_opt",
				Category = "Rete",
				Title = "Non condividere gli aggiornamenti con altri PC",
				WhatItDoes = "Disattiva la parte «peer-to-peer» di Ottimizzazione recapito: il PC non invia più pezzi di aggiornamenti ad altri computer su Internet o in rete locale.",
				Benefit = "Banda in upload tutta per te: connessione più stabile in videochiamata, streaming e giochi online.",
				Risk = Risk.Sicuro,
				Recommended = true,
				Reg = { Lm("SOFTWARE\\Policies\\Microsoft\\Windows\\DeliveryOptimization", "DODownloadMode", 0, null) }
			}
		};
	}
}
