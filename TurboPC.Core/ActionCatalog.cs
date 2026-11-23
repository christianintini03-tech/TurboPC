using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace TurboPC.Core;

public static class ActionCatalog
{
	private static string DefenderExe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");

	internal static Func<Action<string>, Task> Exec(string file, string args, Encoding? encoding = null)
	{
		return async (Action<string> log) =>
		{
			log("> " + file + " " + args);
			(int, string) tuple = await Cmd.RunAsync(file, args, log, encoding);
			log((tuple.Item1 == 0) ? "✔ Operazione completata." : $"Terminato con codice {tuple.Item1}.");
		};
	}

	internal static Func<Action<string>, Task> Ps(string script)
	{
		return async (Action<string> log) =>
		{
			(int, string) tuple = await Cmd.PowerShellAsync(script, log);
			log((tuple.Item1 == 0) ? "✔ Operazione completata." : $"Terminato con codice {tuple.Item1}.");
		};
	}

	internal static Func<Action<string>, Task> Open(string target, string? args = null)
	{
		return (Action<string> _) =>
		{
			Cmd.Open(target, args);
			return Task.CompletedTask;
		};
	}

	private static ActionItem Tool(string icon, string title, string what, string benefit, string target, string? args = null)
	{
		return new ActionItem
		{
			Icon = icon,
			Title = title,
			WhatItDoes = what,
			Benefit = benefit,
			ButtonText = "Apri",
			IsQuick = true,
			Run = Open(target, args)
		};
	}

	public static async Task CreateRestorePointAsync(Action<string> log)
	{
		log("Creazione del punto di ripristino in corso (può richiedere un minuto)…");
		(int, string) tuple = await Cmd.PowerShellAsync("Enable-ComputerRestore -Drive \"$env:SystemDrive\\\" -ErrorAction SilentlyContinue; Checkpoint-Computer -Description 'TurboPC - prima delle ottimizzazioni' -RestorePointType 'MODIFY_SETTINGS'", log);
		log((tuple.Item1 == 0) ? "✔ Fatto. Nota: Windows crea al massimo un punto di ripristino ogni 24 ore; se ne esiste già uno recente usa quello." : $"Terminato con codice {tuple.Item1}.");
	}

	public static List<ActionItem> Repair()
	{
		return new List<ActionItem>
		{
			new ActionItem
			{
				Icon = "\ue83d",
				Title = "Scansione antivirus rapida",
				WhatItDoes = "Avvia una scansione rapida di Microsoft Defender nelle aree dove si annidano più spesso i malware.",
				Benefit = "Verifica in pochi minuti che il PC non sia infetto: un malware è una delle prime cause di lentezza.",
				Run = Exec(DefenderExe, "-Scan -ScanType 1")
			},
			new ActionItem
			{
				Icon = "\ue895",
				Title = "Aggiorna le definizioni antivirus",
				WhatItDoes = "Scarica le firme più recenti di Microsoft Defender.",
				Benefit = "L'antivirus riconosce anche le minacce appena scoperte.",
				Run = Exec(DefenderExe, "-SignatureUpdate")
			},
			new ActionItem
			{
				Icon = "\ue777",
				Title = "Windows Update",
				WhatItDoes = "Apre la pagina degli aggiornamenti di Windows.",
				Benefit = "Aggiornamenti di sicurezza, correzioni e driver: tenere Windows aggiornato evita molti problemi.",
				ButtonText = "Apri",
				IsQuick = true,
				Run = Open("ms-settings:windowsupdate")
			},
			new ActionItem
			{
				Icon = "\ue81c",
				Title = "Crea un punto di ripristino",
				WhatItDoes = "Salva lo stato attuale di impostazioni e file di sistema.",
				Benefit = "Rete di sicurezza: se una modifica non ti convince puoi riportare Windows a questo momento. Consigliato prima delle ottimizzazioni avanzate.",
				Run = CreateRestorePointAsync
			},
			new ActionItem
			{
				Icon = "\ue90f",
				Title = "Verifica i file di sistema (SFC)",
				WhatItDoes = "Controlla tutti i file protetti di Windows e sostituisce quelli danneggiati o modificati.",
				Benefit = "Risolve crash, errori strani e funzioni di Windows che hanno smesso di funzionare. Richiede 5-15 minuti.",
				Run = Exec("sfc.exe", "/scannow", Encoding.Unicode)
			},
			new ActionItem
			{
				Icon = "\ue90f",
				Title = "Ripara l'immagine di Windows (DISM)",
				WhatItDoes = "Confronta l'archivio dei componenti di Windows con quello ufficiale e scarica le parti corrotte.",
				Benefit = "Sistema i casi in cui SFC non riesce a riparare e gli aggiornamenti che falliscono. Serve Internet; 10-20 minuti.",
				Run = Exec("dism.exe", "/Online /Cleanup-Image /RestoreHealth")
			},
			new ActionItem
			{
				Icon = "\uea99",
				Title = "Pulizia dei componenti di Windows",
				WhatItDoes = "Rimuove dalla cartella WinSxS le vecchie versioni dei componenti sostituite dagli aggiornamenti.",
				Benefit = "Recupera spesso diversi GB sul disco di sistema.",
				Risk = Risk.Moderato,
				Confirm = "Dopo la pulizia non sarà più possibile disinstallare gli aggiornamenti di Windows già installati.\n\nContinuare?",
				Run = Exec("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup")
			},
			new ActionItem
			{
				Icon = "\ueda2",
				Title = "Controlla il disco di sistema",
				WhatItDoes = "Analizza il file system del disco di sistema alla ricerca di errori, senza riavviare (chkdsk /scan).",
				Benefit = "Scopre in anticipo errori del disco che causano blocchi, file corrotti e rallentamenti.",
				Run = Exec("chkdsk.exe", SystemInfo.SystemDrive + " /scan")
			},
			new ActionItem
			{
				Icon = "\uec4a",
				Title = "Ottimizza il disco di sistema",
				WhatItDoes = "Esegue l'ottimizzazione adatta al tipo di disco: TRIM sugli SSD, deframmentazione sugli HDD.",
				Benefit = "Mantiene costanti nel tempo le prestazioni di lettura e scrittura.",
				Run = Exec("defrag.exe", SystemInfo.SystemDrive + " /O")
			},
			new ActionItem
			{
				Icon = "\ue72c",
				Title = "Riavvia Esplora file e barra delle applicazioni",
				WhatItDoes = "Chiude e riapre il processo che gestisce desktop, barra delle applicazioni e menu Start.",
				Benefit = "Sblocca barra o menu Start bloccati e applica alcune modifiche senza riavviare il PC.",
				Confirm = "Le finestre di Esplora file aperte verranno chiuse. Continuare?",
				Run = async (Action<string> log) =>
				{
					log("Chiusura di Esplora file…");
					await Cmd.RunAsync("taskkill.exe", "/f /im explorer.exe", log);
					await Task.Delay(1500);
					if (Process.GetProcessesByName("explorer").Length == 0)
					{
						Cmd.Open("explorer.exe");
					}
					log("✔ Esplora file riavviato.");
				}
			},
			new ActionItem
			{
				Icon = "",
				Title = "Riavvia lo spooler di stampa",
				WhatItDoes = "Ferma e riavvia il servizio di Windows che gestisce le stampe (Spooler di stampa). I documenti in coda restano.",
				Benefit = "Risolve le stampe che non partono, la stampante che risulta «non in linea» o «in errore» senza motivo e la coda che non si muove, senza riavviare il PC.",
				Run = Ps("$s = Get-Service Spooler; Write-Output ('Stato attuale: ' + $(if ($s.Status -eq 'Running') {'in funzione'} else {'fermo'})); Write-Output 'Riavvio dello spooler di stampa...'; Restart-Service Spooler -Force -ErrorAction Stop; Start-Sleep -Seconds 1; Write-Output ('Stato dopo il riavvio: ' + $(if ((Get-Service Spooler).Status -eq 'Running') {'in funzione'} else {'NON avviato'}))")
			},
			new ActionItem
			{
				Icon = "",
				Title = "Svuota la coda di stampa bloccata",
				WhatItDoes = "Ferma lo spooler di stampa, cancella tutti i documenti rimasti in coda e lo riavvia.",
				Benefit = "Da usare quando un documento resta bloccato «in stampa» o «in eliminazione» e impedisce di stampare tutto il resto.",
				Risk = Risk.Moderato,
				Confirm = "Tutti i documenti in attesa di stampa, su tutte le stampanti, verranno cancellati e andranno rimandati in stampa.\n\nContinuare?",
				Run = Ps("Write-Output 'Arresto dello spooler di stampa...'; Stop-Service Spooler -Force -ErrorAction Stop; $dir = Join-Path $env:SystemRoot 'System32\\spool\\PRINTERS'; $files = @(Get-ChildItem $dir -File -ErrorAction SilentlyContinue); $files | Remove-Item -Force -ErrorAction SilentlyContinue; Write-Output ('File di stampa in coda eliminati: ' + $files.Count); Start-Service Spooler -ErrorAction Stop; Start-Sleep -Seconds 1; Write-Output ('Spooler di stampa: ' + $(if ((Get-Service Spooler).Status -eq 'Running') {'di nuovo in funzione'} else {'NON avviato'}))")
			},
			Tool("\ue81c", "Ripristino configurazione di sistema", "Apre la procedura guidata di Windows per tornare a un punto di ripristino precedente.", "Annulla in blocco modifiche di sistema, driver o programmi che hanno creato problemi.", "rstrui.exe")
		};
	}

	public static List<ActionItem> Network()
	{
		return new List<ActionItem>
		{
			new ActionItem
			{
				Icon = "\ue9d9",
				Title = "Test della connessione",
				WhatItDoes = "Invia 4 pacchetti di prova (ping) ai server Cloudflare e misura i tempi di risposta.",
				Benefit = "Capisci subito se il problema è la tua connessione (tempi alti o pacchetti persi) oppure il sito.",
				Run = Exec("ping.exe", "-n 4 1.1.1.1")
			},
			new ActionItem
			{
				Icon = "\ue74d",
				Title = "Svuota la cache DNS",
				WhatItDoes = "Cancella l'elenco degli indirizzi dei siti memorizzato dal PC.",
				Benefit = "Risolve siti che non si aprono o che portano a un indirizzo vecchio dopo un cambio di server.",
				Run = Exec("ipconfig.exe", "/flushdns")
			},
			new ActionItem
			{
				Icon = "\ue774",
				Title = "Usa i DNS Cloudflare (1.1.1.1)",
				WhatItDoes = "Imposta sulle schede di rete attive i server DNS di Cloudflare al posto di quelli del provider.",
				Benefit = "In genere i siti iniziano a caricarsi più in fretta e la risoluzione dei nomi è più affidabile e riservata.",
				Risk = Risk.Moderato,
				Run = Ps("Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | Set-DnsClientServerAddress -ServerAddresses ('1.1.1.1','1.0.0.1','2606:4700:4700::1111','2606:4700:4700::1001'); Clear-DnsClientCache; 'DNS Cloudflare impostati sulle schede attive.'")
			},
			new ActionItem
			{
				Icon = "\ue774",
				Title = "Usa i DNS Google (8.8.8.8)",
				WhatItDoes = "Imposta sulle schede di rete attive i server DNS pubblici di Google.",
				Benefit = "Alternativa veloce e molto stabile ai DNS del provider.",
				Risk = Risk.Moderato,
				Run = Ps("Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | Set-DnsClientServerAddress -ServerAddresses ('8.8.8.8','8.8.4.4','2001:4860:4860::8888','2001:4860:4860::8844'); Clear-DnsClientCache; 'DNS Google impostati sulle schede attive.'")
			},
			new ActionItem
			{
				Icon = "\ue72c",
				Title = "Ripristina i DNS automatici",
				WhatItDoes = "Torna ai server DNS assegnati automaticamente dal router o dal provider.",
				Benefit = "Annulla le due opzioni precedenti e ripristina la configurazione originale.",
				Run = Ps("Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | Set-DnsClientServerAddress -ResetServerAddresses; Clear-DnsClientCache; 'DNS automatici ripristinati.'")
			},
			new ActionItem
			{
				Icon = "\ue895",
				Title = "Rinnova l'indirizzo IP",
				WhatItDoes = "Rilascia l'indirizzo IP attuale e ne chiede uno nuovo al router.",
				Benefit = "Risolve «Nessuna connessione a Internet» e conflitti di indirizzi sulla rete di casa.",
				Risk = Risk.Moderato,
				Confirm = "La connessione cadrà per qualche secondo. Continuare?",
				Run = async (Action<string> log) =>
				{
					await Cmd.RunAsync("ipconfig.exe", "/release", log);
					await Cmd.RunAsync("ipconfig.exe", "/renew", log);
					log("✔ Operazione completata.");
				}
			},
			new ActionItem
			{
				Icon = "\ue90f",
				Title = "Reimposta Winsock",
				WhatItDoes = "Riporta allo stato originale il componente di Windows che gestisce le connessioni dei programmi.",
				Benefit = "Ripara la rete dopo malware, VPN o antivirus disinstallati male (browser che non navigano pur essendo connessi).",
				Risk = Risk.Avanzato,
				Confirm = "Alcuni programmi di rete (VPN, proxy) potrebbero dover essere riconfigurati. È necessario riavviare il PC.\n\nContinuare?",
				Run = Exec("netsh.exe", "winsock reset")
			},
			new ActionItem
			{
				Icon = "\ue90f",
				Title = "Reimposta TCP/IP",
				WhatItDoes = "Riscrive le impostazioni del protocollo Internet riportandole ai valori predefiniti.",
				Benefit = "Ultima risorsa per problemi di rete persistenti che le altre azioni non risolvono.",
				Risk = Risk.Avanzato,
				Confirm = "Verranno azzerate le impostazioni IP personalizzate (es. IP statico). È necessario riavviare il PC.\n\nContinuare?",
				Run = Exec("netsh.exe", "int ip reset")
			}
		};
	}

	public static List<ActionItem> Tools()
	{
		return new List<ActionItem>
		{
			new ActionItem
			{
				Icon = "\ue896",
				Title = "Aggiorna tutti i programmi (winget)",
				WhatItDoes = "Apre una finestra che aggiorna in un colpo solo tutti i programmi installati usando il gestore pacchetti di Windows.",
				Benefit = "Programmi aggiornati significano meno falle di sicurezza e meno bug, senza scaricare ogni installer a mano.",
				ButtonText = "Avvia",
				IsQuick = true,
				Run = Open("cmd.exe", "/k winget upgrade --all")
			},
			new ActionItem
			{
				Icon = "\ue83f",
				Title = "Report sulla batteria",
				WhatItDoes = "Genera e apre il rapporto di Windows con capacità reale, cicli di carica e storico di utilizzo della batteria.",
				Benefit = "Scopri quanto è usurata la batteria del portatile e se è il momento di sostituirla.",
				ButtonText = "Crea",
				IsQuick = true,
				Run = async (Action<string> _) =>
				{
					string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "TurboPC-batteria.html");
					await Cmd.RunAsync("powercfg.exe", "/batteryreport /output \"" + file + "\"");
					if (File.Exists(file))
					{
						Cmd.Open(file);
						return;
					}
					throw new InvalidOperationException("Report non disponibile: questo PC non sembra avere una batteria.");
				}
			},
			Tool("\ue9d9", "Gestione attività", "Mostra programmi, processi e uso di CPU, RAM, disco e rete in tempo reale.", "Lo strumento principale per capire cosa sta rallentando il PC.", "taskmgr.exe"),
			Tool("\ue9d9", "Monitoraggio risorse", "Vista dettagliata di quali processi usano disco, rete e memoria.", "Trova il programma che tiene il disco al 100% o che consuma banda.", "resmon.exe"),
			Tool("\ue81c", "Monitor affidabilità", "Cronologia giorno per giorno di errori, crash e installazioni.", "Capisci da quando è iniziato un problema e cosa lo ha causato.", "perfmon.exe", "/rel"),
			Tool("\uea99", "Pulizia disco di Windows", "Apre lo strumento classico di pulizia, incluse le vecchie installazioni di Windows (Windows.old).", "Dopo un grande aggiornamento può liberare 10-20 GB.", "cleanmgr.exe"),
			Tool("\ueda2", "Sensore memoria", "Apre le impostazioni che fanno pulire a Windows i file temporanei in automatico.", "Il disco resta in ordine senza che tu debba ricordartene.", "ms-settings:storagesense"),
			Tool("\ue7e8", "Opzioni risparmio energia", "Apre i piani di alimentazione e le impostazioni di sospensione.", "Scegli tra prestazioni e autonomia.", "control.exe", "powercfg.cpl"),
			Tool("\ue950", "Gestione dispositivi", "Elenco di tutto l'hardware con stato dei driver.", "Individua driver mancanti o con errori (icona gialla).", "devmgmt.msc"),
			Tool("\ue713", "Servizi", "Elenco completo dei servizi di Windows con stato e tipo di avvio.", "Per controllare o ripristinare manualmente un servizio.", "services.msc"),
			Tool("\ue946", "Informazioni di sistema", "Riepilogo completo di hardware, driver e configurazione.", "Utile per assistenza, compatibilità e aggiornamenti.", "msinfo32.exe"),
			Tool("\ue9d9", "Diagnostica memoria", "Pianifica un test della RAM al prossimo riavvio.", "Verifica se schermate blu e crash casuali dipendono da un modulo di RAM difettoso.", "mdsched.exe"),
			Tool("\ue71d", "App predefinite", "Scegli quale programma apre ogni tipo di file e di collegamento.", "Ripristina il browser o il lettore che preferisci se un altro programma ha preso il suo posto.", "ms-settings:defaultapps"),
			Tool("\ue74d", "Programmi e funzionalità", "L'elenco classico dei programmi installati di Windows.", "Disinstalla o ripara i programmi con lo strumento di sistema.", "appwiz.cpl"),
			Tool("\ue7c5", "Cattura schermo", "Avvia lo strumento per catturare una parte dello schermo.", "Scorciatoia rapida, come nella toolbox di PC Manager.", "ms-screenclip:"),
			Tool("\ue8ef", "Calcolatrice", "Apre la Calcolatrice di Windows.", "Scorciatoia rapida.", "calc.exe"),
			Tool("\ue70f", "Blocco note", "Apre il Blocco note.", "Scorciatoia rapida.", "notepad.exe")
		};
	}
}
