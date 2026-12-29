# TurboPC 2.9 – unificazione delle sezioni

Questo documento è la mappa usata per riunire le sezioni simili di TurboPC. «Prima» è la 2.9.0-collaudo.1 (22 voci nel menu), «dopo» è la 2.9.0-collaudo.2 (7 voci nel menu, più Impostazioni).

Regole seguite:

- nessuna funzione, impostazione o dato salvato si perde;
- se due parti fanno la stessa cosa ne resta una sola, la più completa e la più sicura;
- una lettura pesante (registro eventi, Windows Update, cartelle) si fa una volta sola;
- Sunshine e Moonlight non si toccano: TurboPC non li chiude, non li toglie dall'avvio, non li aggiorna e non li disinstalla.

## 1. Mappa

| Prima (voce di menu) | Dopo: sezione | Dopo: scheda |
|---|---|---|
| Home | Home | – |
| Pulizia | Pulizia e spazio | File inutili |
| Archiviazione | Pulizia e spazio | Spazio e cartelle |
| Analisi cartella | Pulizia e spazio | Spazio e cartelle |
| App installate | Pulizia e spazio | App installate |
| Ottimizzazioni | Prestazioni | Ottimizzazioni |
| Avvio automatico | Prestazioni | Avvio automatico |
| Processi | Prestazioni | Programmi aperti |
| Cosa rallenta il PC | Prestazioni | Programmi aperti |
| Modalità gioco | Gestione PC | Modalità gioco |
| Profili per gioco | Gestione PC | Profili per gioco |
| Benchmark e salute | Benchmark Lab | Prove |
| – i dischi, «Salute dei dischi» | Gestione PC | Salute dei dischi |
| – «Andamento nel tempo» | Benchmark Lab | Storico e confronto |
| Confronto FPS | Benchmark Lab | FPS dei giochi |
| Benchmark Lab – «Nuova serie» | Benchmark Lab | Prove |
| Benchmark Lab – «Storico e confronto», importazione | Benchmark Lab | Storico e confronto |
| Benchmark Lab – «Fotografie del PC» | Benchmark Lab | Fotografie del PC |
| Stress test | Benchmark Lab | Stress test |
| Gestione PC – hardware, sensori, rapporto | Gestione PC | Hardware e sensori |
| Gestione PC – driver | Gestione PC | Driver e aggiornamenti |
| Driver e aggiornamenti | Gestione PC | Driver e aggiornamenti |
| Gestione PC – stabilità | Gestione PC | Stabilità e diagnosi |
| Diagnosi problemi | Gestione PC | Stabilità e diagnosi |
| Gestione PC – copie | Gestione PC | Copie e ripristino |
| Protezione e riparazione | Strumenti di Windows | Protezione e riparazione |
| Rete | Strumenti di Windows | Rete |
| Strumenti | Strumenti di Windows | Scorciatoie |
| Cronologia | Cronologia | – |
| Impostazioni (in basso) | Impostazioni (in basso) | – |

La ricerca rapida (Ctrl+K) continua a trovare ogni scheda e ogni azione anche con i nomi vecchi.

I collegamenti e gli avvisi delle versioni precedenti (chiavi `storage`, `slow`, `lab`, `pc`…) aprono la scheda che li sostituisce.

Dove si vede la protezione di Sunshine e Moonlight: in «Programmi aperti», «Avvio automatico» e «App installate» restano in elenco ma con il comando spento; non compaiono tra i programmi da chiudere della modalità gioco e dei profili; sono esclusi dagli aggiornamenti delle app; «Reinstalla da un elenco salvato» li salta se sul PC ci sono già.

## 2. Doppioni trovati e scelta fatta

| Doppione | Tenuto | Tolto | Perché |
|---|---|---|---|
| Due elenchi dei driver installati (PowerShell/WMI e registro) | lettura dal registro (`DeviceInventory`) | `DriverManager.LoadInstalledAsync` | immediata, non avvia altri programmi, riconosce i dispositivi virtuali e raccoglie gli ID hardware |
| Due ricerche su Windows Update (solo driver, tutto) | ricerca completa di `UpdateCenter` | `DriverManager.SearchUpdatesAsync`, `InstallAsync` | una ricerca sola dà sia gli aggiornamenti da installare sia lo stato di ogni driver |
| Due letture del registro eventi (diagnosi e stabilità) | un solo passaggio in `EventDiagnostics` | `StabilityReport.Read` | stessi eventi: ora si leggono una volta e danno sia i conteggi sia le spiegazioni |
| Due scansioni delle cartelle | `FolderAnalyzer` | `FileScanner.FindLarge`, `FindDuplicates`, pagina Archiviazione | fa tutto in un passaggio, propone la copia da tenere e la riorganizzazione si annulla |
| Due modi di avviare i benchmark (pagina e serie) | `LabRunner` e `BenchStore` | percorso separato della pagina Benchmark | condizioni, sensori e fotografia del PC sono registrati sempre |
| Due grafici dello storico | quello del Lab | «Andamento nel tempo» | sa separare metodi diversi e confrontare; il punteggio complessivo è diventato una voce dello storico |
| Due letture di MSI Afterburner per la temperatura CPU | quella dei sensori (`AfterburnerSource`) | lettura dentro `CpuTemperature` | scarta i valori vecchi se Afterburner è bloccato; se manca il valore di tutto il processore usa il core più caldo e lo scrive |
| Due elenchi «programmi da chiudere» (modalità gioco e profili) | una sola classe per le righe (`CloseChoice`) | `GameProgram` | stesso contenuto; le scelte restano separate, generali e per gioco |
| Risoluzione e preset scritti due volte (FPS e Lab) | campi della pagina FPS | – | dal confronto passano da soli alle registrazioni nel Lab |
| Comandi SFC, DISM, chkdsk scritti due volte | catalogo (`ActionCatalog`) | copie nella diagnosi | un solo comando da mantenere |
| «Aggiorna tutti i programmi (winget)» in una finestra nera | «Cerca tutti gli aggiornamenti» | comando `winget upgrade --all` | il comando aggiornava anche Sunshine e Moonlight; la pagina mostra l'elenco, li esclude e fa scegliere |
| «Windows Update» e «Gestione dispositivi» in più pagine | pagina dei driver | copie in Riparazione e Scorciatoie | sono strumenti per gli aggiornamenti e i driver |

Valutati e lasciati separati, perché fanno cose diverse:

- **Confronto FPS e confronto del Lab.** Il primo dà il verdetto su due registrazioni appena fatte dello stesso gioco, il secondo confronta serie di prove con condizioni e fotografie. I «confronti salvati» restano nella scheda FPS; le registrazioni vecchie si vedono anche nello storico.
- **Avvio automatico e i consumi all'avvio in «Programmi aperti».** Usano la stessa lettura; uno cambia le voci, l'altro misura.
- **Sensori dello stress test.** Servono anche a fermare il test se scalda troppo: non si cambia un meccanismo di sicurezza senza rifare uno stress test vero.
- **Elenco rapido dei driver video** (Home, NVIDIA): legge una sola chiave del registro e serve a ogni apertura della Home.

## 3. Matrice delle funzioni

Ogni comando della versione precedente e dove si trova adesso.

| Funzione | Prima | Dopo |
|---|---|---|
| Punteggio, Boost, controllo integrità, valori dal vivo, dischi | Home | Home |
| Analizza e pulisci file temporanei, cache, log | Pulizia | Pulizia e spazio › File inutili |
| Spazio di ogni disco | Archiviazione | Pulizia e spazio › Spazio e cartelle |
| File grandi con dimensione minima 50 MB – 1 GB (fino a 200) | Archiviazione | Spazio e cartelle, filtro sopra l'elenco |
| Solo file grandi, senza cercare i duplicati (più veloce) | Archiviazione | Spazio e cartelle, casella «Cerca anche i duplicati» |
| Duplicati per contenuto | Archiviazione, Analisi cartella | Spazio e cartelle |
| Tipi di file, sottocartelle, suggerimenti, riorganizza e annulla | Analisi cartella | Spazio e cartelle |
| Mostra, sposta nel Cestino | entrambe | Spazio e cartelle |
| Elenco app, disinstalla, salva elenco, reinstalla | App installate | Pulizia e spazio › App installate |
| Ottimizzazioni reversibili, consigliate, punto di ripristino | Ottimizzazioni | Prestazioni › Ottimizzazioni |
| Attiva o disattiva all'avvio | Avvio automatico | Prestazioni › Avvio automatico |
| Programmi aperti, memoria, termina | Processi | Prestazioni › Programmi aperti |
| Misura CPU e disco 15/30/60 secondi, verdetto, consumi all'avvio | Cosa rallenta il PC | Prestazioni › Programmi aperti |
| Modalità gioco, opzioni, programmi da chiudere | Modalità gioco | Gestione PC › Modalità gioco |
| Profili, anteprima, applica, ripristino, scheda video, Hz | Profili per gioco | Gestione PC › Profili per gioco |
| Test CPU, RAM, GPU, disco, tutti insieme, punteggio | Benchmark e salute | Benchmark Lab › Prove |
| Prove ripetute 1/3/5 con etichetta | Benchmark Lab | Benchmark Lab › Prove |
| Esporta, confronta con altri PC, copia risultati | Benchmark e salute | Benchmark Lab › Prove |
| Salute SMART dei dischi | Benchmark e salute | Gestione PC › Salute dei dischi |
| Grafico nel tempo, compreso il punteggio | Benchmark e salute | Benchmark Lab › Storico e confronto |
| Confronto tra serie, dettagli, elimina, importa, scrivi a mano | Benchmark Lab | Benchmark Lab › Storico e confronto |
| PresentMon, registra prima/dopo, CSV a mano, confronti salvati | Confronto FPS | Benchmark Lab › FPS dei giochi |
| Fotografie del PC e differenze | Benchmark Lab | Benchmark Lab › Fotografie del PC |
| Stress test CPU/GPU con arresto di sicurezza | Stress test | Benchmark Lab › Stress test |
| Hardware, sensori, rapporto di testo | Gestione PC | Gestione PC › Hardware e sensori |
| Cerca e installa aggiornamenti di Windows, driver, NVIDIA, app, Store | Driver e aggiornamenti | Gestione PC › Driver e aggiornamenti |
| Driver installati, ultima versione verificata, sito ufficiale | Gestione PC, Driver | Gestione PC › Driver e aggiornamenti |
| Copia dei driver in una cartella | Gestione PC | Gestione PC › Driver e aggiornamenti |
| Strumenti dei produttori, BIOS | Driver e aggiornamenti | Gestione PC › Driver e aggiornamenti |
| Conteggi di crash, WHEA, schermate blu; ultimi episodi | Gestione PC | Gestione PC › Stabilità e diagnosi |
| Problemi spiegati, soluzioni, elimina e ripristina, svuota registro | Diagnosi problemi | Gestione PC › Stabilità e diagnosi |
| Periodo 7 e 30 giorni; 90 giorni | Diagnosi; Gestione PC | Stabilità e diagnosi (7, 30, 90) |
| Salva e ripristina i dati di TurboPC | Gestione PC | Gestione PC › Copie e ripristino |
| Antivirus, SFC, DISM, chkdsk, stampa, punto di ripristino | Protezione e riparazione | Strumenti di Windows › Protezione e riparazione |
| Test rete, DNS, IP, Winsock, TCP/IP | Rete | Strumenti di Windows › Rete |
| Scorciatoie agli strumenti di Windows | Strumenti | Strumenti di Windows › Scorciatoie |
| Windows Update, Gestione dispositivi | Riparazione, Strumenti, Driver | Gestione PC › Driver e aggiornamenti |
| Aggiorna tutte le app | Strumenti (finestra winget), Driver | Gestione PC › Driver e aggiornamenti |
| Cronologia, svuota, cartella dati | Cronologia | Cronologia |
| Tema, trasparenza, avvio con Windows, Boost, avvisi, aggiornamenti di TurboPC | Impostazioni | Impostazioni |

## 4. Dati

| File in `%APPDATA%\TurboPC` | Cosa cambia |
|---|---|
| `benchmark.json` | niente: ultimo risultato di ogni test, per punteggio, esportazione e confronto tra PC |
| `benchmark-storico.json` | si legge ancora tutto; da adesso ci si aggiunge solo il punteggio complessivo, perché le prove stanno nel Lab |
| `confronti-fps.json` | niente; le registrazioni si vedono anche nello storico, in sola lettura |
| `lab\`, `driver-verificati.json`, `profili-gioco.json`, `diagnosi-eliminati.json`, `impostazioni.json` | niente |
