# TurboPC

App per Windows 10 e 11 che pulisce, ottimizza e controlla il PC. Per ogni modifica spiega in italiano cosa fa, cosa ci guadagni e cosa tenere presente. Tutto quello che cambia nelle impostazioni di Windows si può annullare.

- **Scarica:** pagina [Releases](../../releases/latest), file `TurboPC.exe`. Non serve installare nulla: è un solo file, da mettere dove vuoi (anche sul desktop). All'avvio chiede i permessi di amministratore, che servono per pulizia, servizi e riparazioni.
- **Avvisa degli aggiornamenti:** quando esce una versione nuova compare in alto il pulsante «Aggiorna a X», che apre la pagina per scaricarla. L'installazione automatica è spenta finché le versioni pubblicate non sono firmate digitalmente (vedi «Aggiornamento automatico» in fondo).
- **Novità di ogni versione:** [CHANGELOG.md](CHANGELOG.md).

---

## Le pagine

Il menu laterale elenca tutte le pagine, divise in cinque gruppi da una linea sottile.

### Home
- **Stato del PC** con un punteggio da 0 a 100 e il pulsante **Boost**, che libera la RAM non usata dai programmi ed elimina i file temporanei. Non tocca documenti, impostazioni o programmi.
- **Riquadri in tempo reale** per RAM, CPU, scheda video, disco di sistema e file inutili:
  - RAM: tipo, velocità, moduli e produttore;
  - CPU: core, thread e cache;
  - scheda video: temperatura, consumo, ventola e memoria video;
  - mini-grafici dell'uso di CPU e RAM nell'ultimo minuto e mezzo.
- **Dischi:** ogni SSD e disco con spazio libero, temperatura e stato di salute. Avvisa se un SSD supera i 70 °C.
- **Controllo integrità:** un elenco di cose da sistemare, ognuna con il pulsante che porta alla soluzione (per esempio file da pulire, avvio lento, ottimizzazioni consigliate, driver video vecchi).

### Pulizia
Analizza il PC e mostra quanto spazio si recupera, voce per voce. Scegli tu cosa eliminare:
- file temporanei dell'utente e di Windows;
- cache di Windows Update e di Ottimizzazione recapito;
- cache dei browser;
- segnalazioni errori di Windows, file di dump della memoria e log di sistema;
- Cestino;
- cache delle miniature e cache shader della scheda video.

Documenti, foto, programmi e password non vengono mai toccati.

### Archiviazione
- Spazio usato e libero di ogni disco.
- **Trova file grandi e duplicati** in una cartella a scelta, con una dimensione minima regolabile. I duplicati si riconoscono dal contenuto, non dal nome. Ciò che elimini finisce nel Cestino, quindi è recuperabile.

### Analisi cartella
Esamina una cartella e mostra:
- i file più grandi;
- i duplicati;
- suggerimenti per riorganizzarla, che si possono annullare.

### App installate
- Elenco dei programmi con dimensione. «Disinstalla» avvia il programma di rimozione ufficiale dell'app.
- **Salva elenco programmi**, utile prima di formattare. Crea una cartella, meglio su una chiavetta USB, con:
  - l'elenco di tutti i programmi;
  - uno script che dopo la formattazione ne reinstalla da solo la maggior parte (con winget);
  - una copia di TurboPC.
- **Reinstalla da un elenco salvato.**

### Ottimizzazioni
28 interruttori, divisi in Prestazioni, Gaming, Privacy, Interfaccia, Servizi e Rete. Ognuno ha un'etichetta di rischio:
- **Sicuro:** nessun effetto collaterale;
- **Moderato:** rinunci a una funzione;
- **Avanzato:** utile solo in casi specifici.

Spegnendo un interruttore tornano i valori originali di Windows. Alcuni esempi:
- piani energetici «Prestazioni eccellenti» ed «elevate»;
- avvio delle app senza ritardo, menu più reattivi, animazioni e trasparenze disattivate;
- Modalità gioco, niente registrazione in background (Game DVR), pianificazione GPU con accelerazione hardware;
- nessun limite di rete multimediale, accelerazione del mouse disattivata;
- meno telemetria, niente ID pubblicità, niente app promosse né risultati web nella ricerca di Start;
- estensioni dei file visibili, menu contestuale classico di Windows 11, Widget disattivati;
- servizi poco usati, servizi Xbox, SysMain e indicizzazione disattivati, ibernazione spenta.

### Avvio automatico
Le app che partono insieme a Windows, ognuna con un interruttore. Spegnerla non la disinstalla: semplicemente non parte più da sola. Di solito è l'intervento che rende più veloce un PC lento.

### Processi
I programmi aperti in questo momento, ordinati per memoria usata. Il pulsante «Termina» chiude un programma bloccato o dimenticato aperto. I processi di sistema sono nascosti e non si possono chiudere da qui.

### Modalità gioco
Con un clic prepara il PC per giocare; quando hai finito rimette tutto com'era. Ogni passaggio si può spegnere:
- piano energetico al massimo («Prestazioni eccellenti» o «elevate»), poi torna quello di prima;
- aggiornamenti di Windows in pausa (al massimo 24 ore), poi riprendono;
- RAM liberata;
- chiusura dei programmi che scegli tu, riaperti alla fine. L'elenco mostra solo programmi che si chiudono senza danni (prima quelli consigliati, come sincronizzazione e chat, poi le app aperte): non compaiono mai programmi di Windows, driver, periferiche, scheda video, ventole e overclock, antivirus, VPN e launcher dei giochi. Nessuno è scelto in partenza e prima di chiuderli TurboPC chiede conferma.

Si attiva dalla pagina, dall'icona vicino all'orologio o da Ctrl+K; mentre è attiva compare un'etichetta nella barra di stato. Se spegni o riavvii il PC mentre è attiva, TurboPC rimette tutto com'era.

Prima di ogni modifica TurboPC salva cosa sta per cambiare; se non riesce a salvarlo, quella modifica non la fa. Se alla fine qualcosa non torna com'era (per esempio il piano energetico, quando mancano i permessi), la pagina mostra «Ripristino incompleto» e il pulsante «Riprova ripristino», che rifà solo le parti mancanti; i programmi chiusi si riaprono una volta sola.

I programmi vengono chiusi con prudenza: un attimo prima TurboPC ricontrolla ogni singolo processo, chiede la chiusura normale e non forza mai un'app che mostra una richiesta come «Salvare le modifiche?». Sunshine, Moonlight, Tailscale, Elgato Wave Link e Stream Deck non vengono mai chiusi, anche se scelti con versioni precedenti.

### Profili per gioco
Un profilo per ogni gioco (per esempio `RainbowSix`) con le sue scelte: piano energetico, pausa degli aggiornamenti, Boost RAM, programmi da chiudere e se riaprirli. Un profilo nuovo ha tutto spento; le scelte già salvate non vengono mai sovrascritte. I profili stanno in un file a parte e non cambiano le impostazioni generali della modalità gioco.
La pagina va per passi: **1** se non ci sono dubbi il gioco è già scelto (puoi cambiarlo dall'elenco dei profili salvati e dei programmi aperti, oppure scrivere il nome del processo); **2** guarda cosa trova TurboPC; **3** premi «Usa le scelte consigliate» (piano energetico al massimo e aggiornamenti in pausa) o accendi solo quello che ti serve, ogni opzione è spiegata e le scelte si salvano da sole (un profilo nuovo si salva solo alla prima scelta); **4** controlla l'anteprima e applica.
- **Cosa rileva** (in sola lettura): la scheda video che il gioco sta usando, la preferenza grafica di Windows per il gioco, il monitor, la risoluzione, la frequenza impostata e quella massima, la frequenza misurata da Windows e l'opzione VRR di Windows. Il VRR del monitor (G-SYNC / FreeSync) e tutto quello che non si può verificare (per esempio la scheda video con il gioco chiuso) è indicato come «non verificato».
- **Consigli** solo da dati misurati: un programma chiudibile che ha usato molta CPU nell'ultima misura di «Cosa rallenta il PC», il monitor sotto la sua frequenza massima, il gioco sulla scheda integrata, il piano «Risparmio di energia». Se non c'è un problema misurato: «Nessun intervento consigliato».
- **Anteprima**: prima di applicare un profilo vedi l'elenco delle modifiche, i programmi che verrebbero chiusi e quelli che non lo saranno (protetti o non aperti), poi confermi. Il profilo si applica con la modalità gioco, con le stesse protezioni e lo stesso ripristino.
- **Opzioni reversibili per il gioco**, spente in partenza: «Schermo alla frequenza massima» (temporanea: torna com'era alla fine o al riavvio) e «Usa la scheda video dedicata» (impostazione grafica di Windows per quel gioco, dal suo prossimo avvio). TurboPC salva il valore di prima; alla fine lo rimette solo se nel frattempo non l'hai cambiato tu.
- Un profilo non tocca mai Microsoft Defender, il firewall o l'Integrità della memoria: non esiste un'opzione per farlo.

### Confronto FPS
Misura se una modifica migliora davvero un gioco. Importi due acquisizioni dei fotogrammi, «prima» e «dopo», fatte con [PresentMon](https://github.com/GameTechDev/PresentMon) (o un CSV di OCAT, FrameView o con una colonna dei tempi in millisecondi). TurboPC non scarica e non avvia PresentMon: lo scarichi tu.
**Registrazione da TurboPC:** TurboPC trova da solo PresentMon, di qualsiasi versione, in Download, Desktop o Documenti e nelle loro sottocartelle dirette (oppure lo scegli tu una volta) e mostra chi l'ha firmato; avvia solo un file con una firma digitale valida, e solo quando premi «Registra prima» o «Registra dopo». Il gioco si sceglie tra i programmi aperti; TurboPC lo sceglie da solo quando non ci sono dubbi (un solo programma aperto, oppure un gioco con un profilo salvato). PresentMon parte come amministratore, come TurboPC, con una sessione di registrazione propria che viene chiusa anche se annulli. Dopo il clic hai 10 secondi per tornare nel gioco, poi registra 60 secondi con il conto alla rovescia e un suono all'inizio e alla fine. Le registrazioni stanno nella cartella dei dati di TurboPC (restano le ultime 10). Appena ci sono «prima» e «dopo» il confronto parte da solo: una riga dice se è meglio, peggio, uguale o non confrontabile, con FPS medi e 1% low in evidenza; il resto dei numeri è in «Tutti i numeri». Si possono ancora usare file CSV registrati a mano.
- Confronta FPS medi, 1% low e 0,1% low (FPS medio dell'1% e dello 0,1% dei fotogrammi più lenti), tempi dei fotogrammi (mediana, 99° percentile, il più lento) e scatti.
- Per ogni prova salva gioco, risoluzione, preset grafico, build di Windows, driver video e durata.
- Avvisa se un'acquisizione è troppo breve (meno di 30 secondi o 1000 fotogrammi), se le durate sono molto diverse, se driver o Windows sono cambiati. Se gioco, risoluzione o preset sono diversi, le prove non sono confrontabili.
- Le differenze sotto il 3% sono considerate normale variabilità tra due prove.

Per registrare a mano (la pagina prepara il comando), a gioco aperto, da un Terminale nella cartella di PresentMon:

```powershell
.\PresentMon-2.3.1-x64.exe --process_name RainbowSix.exe --output_file prima.csv --delay 10 --timed 60 --terminate_after_timed
```

### Cosa rallenta il PC
Misura in sola lettura, per 15, 30 o 60 secondi, quali programmi usano più CPU e più letture e scritture, con l'orario e la durata della misura. Distingue i programmi configurati per l'avvio automatico da quelli misurati davvero (un programma di avvio non aperto non ha consumi inventati). Se la misura è troppo breve, se il PC era poco carico o se gran parte della CPU viene da processi che TurboPC non può leggere, lo dice invece di dare la colpa a un'app. Anche quando indica il programma che ha consumato di più, ricorda che è un consumo misurato, non la prova della causa.

### Gestione PC
Inventario del PC in sola lettura.
- **Driver installati** dei produttori, con versione e data. «Controlla le ultime versioni» chiede solo a due fonti ufficiali, e solo quando lo premi: il sito NVIDIA (per le sue schede video) e Windows Update (per gli altri). L'esito riporta fonte e data, e vale solo per la versione controllata. «Windows Update non propone altro» non vuol dire «ultima versione»: per quello c'è il collegamento al sito del produttore. BIOS, chipset AMD e driver audio o di rete non hanno una fonte ufficiale che TurboPC possa interrogare.
- **Stabilità** negli ultimi 7, 30 o 90 giorni: schermate blu, spegnimenti improvvisi, errori hardware (WHEA), errori del driver video, programmi chiusi per errore o bloccati, errori dei dischi. Dice da quando partono davvero i registri di Windows: un registro illeggibile è «n.d.», non zero.
- **Sensori** ogni 2 secondi, solo con la pagina aperta, con la fonte di ogni lettura: contatori di Windows, MSI Afterburner (temperatura e consumo della CPU, se è aperto), driver NVIDIA, controller dell'SSD. Se un sensore manca, c'è scritto perché.
- **Copie:** i dati di TurboPC in un file `.zip` con ripristino in anteprima (quelli di adesso vengono prima salvati da parte), la copia dei driver installati in una cartella con `pnputil`, un rapporto di testo senza nome del PC, utente o numeri di serie.

### Diagnosi problemi
Legge il registro eventi di Windows e spiega in parole semplici:
- cosa è successo;
- la causa probabile;
- come risolvere.

Si possono eliminare i problemi già risolti e svuotare il registro, dopo averne fatto una copia di sicurezza.

### Driver e aggiornamenti
- **Aggiorna tutto:** un solo pulsante cerca insieme:
  - aggiornamenti di Windows (sicurezza, .NET, Defender, driver);
  - l'ultimo driver NVIDIA Game Ready, scaricato dal sito ufficiale e controllato con la firma digitale di NVIDIA;
  - le app con un aggiornamento disponibile (winget).
- Si installa tutto insieme oppure una voce alla volta, senza aprire altri programmi. Anteprime e aggiornamenti facoltativi restano non spuntati.
- Aggiornamento automatico delle app del Microsoft Store.
- Link agli strumenti dei produttori ed elenco dei driver installati.

### Benchmark e salute
- **Test di:**
  - CPU, su un core e su tutti;
  - RAM: lettura, scrittura, copia e latenza;
  - scheda video: potenza di calcolo e memoria video;
  - dischi: velocità sequenziale e casuale 4K.
- Ogni misura viene ripetuta e ha un indice di affidabilità. Prima di iniziare TurboPC controlla che il PC sia pronto: programmi in background, batteria e piano energetico.
- **Punteggio complessivo:** 1000 = PC di riferimento, con Ryzen 9 9900X, RTX 5070 Ti e SSD PCIe 4.0.
- **Andamento nel tempo:** ogni test viene salvato su un grafico.
- **Confronta con altri PC:** esporti i risultati in un file e li apri con TurboPC su altri PC. I PC compaiono affiancati, con il migliore di ogni test in verde.
- **Salute degli SSD:** letta dal controller, mostra:
  - vita residua e TB scritti;
  - ore di accensione e temperatura;
  - spegnimenti non sicuri ed errori.

### Benchmark Lab
Dice se un aggiornamento o una modifica ha cambiato davvero qualcosa, con prove ripetute e condizioni registrate. Tutto resta sul PC, nella cartella dei dati di TurboPC (`lab`).
- **Serie di prove:** ripete 1, 3 o 5 volte i test di «Benchmark e salute» (CPU, RAM, scheda video, disco), con una pausa tra una prova e l'altra. Per ogni prova registra CPU già occupata, alimentazione, piano energetico, modalità gioco e i sensori (media, minimo e massimo). Anche i test avviati da «Benchmark e salute» e le registrazioni di «Confronto FPS» (FPS medi, 1% low, 0,1% low, frametime mediano e 99° percentile) finiscono qui.
- **Confronto prima/dopo:** mostra la differenza di ogni misura, di temperature e consumi, e cosa è cambiato nel PC tra le due serie. Una differenza conta solo se supera la variabilità misurata (almeno il 3%). Con meno di 3 prove per parte il risultato è «provvisorio».
- **Risultati incomparabili:** se cambiano test, metodo, risoluzione, preset o alimentazione, o se il PC era occupato solo da una parte, l'esito è «non confrontabili» con il motivo. Se mancano le condizioni o la fotografia del PC è «non verificabile»: i numeri si vedono, ma senza giudizio. Vale anche per i test fatti prima di questa versione.
- **Fotografie del PC:** hardware, BIOS, build di Windows, driver, HAGS, modalità gioco di Windows, Integrità della memoria e schermo, senza numeri di serie. Se ne scatta una con ogni prova, a mano, e una prima e una dopo gli aggiornamenti installati da «Driver e aggiornamenti» (quella «dopo» aspetta il riavvio, se serve).
- **Importazione:** file `.json` di «Benchmark e salute», CSV di PresentMon, OCAT e FrameView, testo di CrystalDiskMark 7 o successivo, un CSV generico (`data;test;metodo;misura;unita;valore;meglio`). Il resto si scrive a mano. Ogni risultato è segnato come misurato, importato o scritto a mano.

### Stress test
- Processore e scheda video al massimo per 5, 10 o 15 minuti, con grafici di temperature e prestazioni in tempo reale.
- Si ferma da solo se le temperature diventano pericolose.
- Se il PC si spegne o si riavvia durante il test, alla riaccensione TurboPC mostra cosa ha registrato e la causa più probabile: alimentatore o calore.

### Protezione e riparazione
- Scansione antivirus rapida e aggiornamento delle definizioni.
- Windows Update e punto di ripristino.
- Riparazioni di sistema:
  - verifica dei file di sistema (SFC);
  - riparazione dell'immagine di Windows (DISM);
  - pulizia dei componenti;
  - controllo e ottimizzazione del disco.
- Riavvio di Esplora file e della barra delle applicazioni.
- **Stampa:** riavvio dello spooler e svuotamento della coda bloccata, per le stampe che non partono.

### Rete
- Test della connessione e svuotamento della cache DNS.
- DNS Cloudflare (1.1.1.1) o Google (8.8.8.8), oppure ritorno ai DNS automatici.
- Rinnovo dell'indirizzo IP e reimpostazione di Winsock e TCP/IP.

### Strumenti
- Aggiornamento di tutti i programmi con winget.
- Report sulla batteria.

### Impostazioni
Si apre con «Impostazioni» in fondo al menu laterale.
- **Aspetto:** tema (Segui Windows, Chiaro, Grafite, Vetro), trasparenza e intensità.
- **Aggiornamenti di TurboPC:** versione installata e pulsante «Cerca aggiornamenti», con l'esito preciso (versione nuova, già aggiornato, oppure controllo non riuscito e perché: niente rete, GitHub lento, troppe richieste). Si apre anche dal menu dell'icona vicino all'orologio («Cerca aggiornamenti di TurboPC») e da Ctrl+K.
- **Boost intelligente:** finché TurboPC è attivo (anche solo vicino all'orologio), libera da solo la memoria quando la RAM supera l'85%, al massimo una volta ogni 10 minuti.
- **Vicino all'orologio e avvisi:** chiudere la finestra lascia TurboPC attivo come icona (si può spegnere), avvio con Windows facoltativo e scelta degli avvisi.

### Cronologia
- Tutto quello che TurboPC ha fatto sul PC, dal più recente.
- Apertura della cartella dei dati e «Svuota cronologia» (cancella solo l'elenco, non le modifiche).

---

## Interfaccia

- **Menu laterale:** si espande con i nomi delle pagine o si riduce alle sole icone.
  - Si cambia con il pulsante in alto o con **Ctrl+B**.
  - Con la finestra stretta si riduce da solo.
- **Ricerca rapida (Ctrl+K):** scrivi il nome di una pagina, di un'azione, di un'ottimizzazione o di un tema e premi Invio.
- **Temi:** si scelgono in «Impostazioni» (in fondo al menu laterale) o con Ctrl+K e cambiano subito, senza riavviare:
  - Chiaro: fondo bianco, accento blu;
  - Grafite: fondo nero, accento lime;
  - Vetro: blu e vetro, chiaro o scuro insieme a Windows;
  - Segui Windows.
- **Trasparenza:** la finestra lascia vedere cosa c'è dietro, con tutti i temi. L'intensità va da 0 a 100.
- **Barra di stato** in basso con:
  - uso di CPU, RAM e GPU;
  - spazio libero sul disco di sistema;
  - temperature di CPU, scheda video e SSD.
  La temperatura della CPU richiede MSI Afterburner aperto.
- **Icona vicino all'orologio:** chiudendo la finestra TurboPC resta attivo lì. Clic per aprirlo, clic destro per Boost, Modalità gioco ed Esci. Può anche partire da solo con Windows, già ridotto a icona.
- **Avvisi di Windows**, una sola volta per problema:
  - processore, scheda video o SSD troppo caldi;
  - disco di sistema quasi pieno;
  - salute di un SSD in peggioramento (controllo una volta al giorno);
  - aggiornamenti di Windows, driver o una nuova versione di TurboPC (controllo una volta al giorno).
  Cliccando l'avviso si apre la pagina giusta.
- **Leggera:**
  - in primo piano usa meno dell'1% di un core;
  - dietro le altre finestre aggiorna i dati più di rado;
  - ridotta a icona si ferma e restituisce memoria a Windows.
  - solo come icona vicino all'orologio usa circa lo 0,1% di un core e una quarantina di MB.

## Requisiti

- Windows 10 (1809) o Windows 11, a 64 bit.
- Permessi di amministratore.
- Facoltativo: MSI Afterburner, per temperatura e consumo del processore.

---

## Compilare

Serve .NET 10 SDK.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
```

L'exe compilato finisce in `dist\TurboPC.exe` (cartella esclusa da git).

### Test automatici

```powershell
dotnet test tests\TurboPC.Tests -c Release
```

I test simulano registro, powercfg, chiusura delle app e sostituzione dell'exe: non cambiano niente sul PC e usano solo cartelle temporanee. La diagnosi usa fotografie dei processi finte; il confronto FPS usa CSV con dati noti, incompleti e malformati.

### Copia di collaudo

Se accanto all'exe c'è il file `TurboPC-collaudo.txt`, TurboPC gira come copia di collaudo: tiene i dati in `dati-collaudo` accanto all'exe (al primo avvio copia benchmark, confronti e profili della versione normale, senza modificarli), non tocca l'avvio con Windows e si riconosce dalla scritta «COLLAUDO». Le funzioni che agiscono su Windows (modalità gioco, pulizia, ottimizzazioni, aggiornamenti) sono però quelle vere.

## Cartelle

- `TurboPC\`, `TurboPC.Core\`, `TurboPC.Views\`, `themes\`: codice dell'app.
- `dist\`: exe compilato (non salvato su git).
- `tests\TurboPC.Tests\`: test automatici (progetto a parte, non entra nell'exe).
- `TurboMac\`: istruzioni per la versione macOS (`ISTRUZIONI-TURBOMAC.md`).

## Pubblicare una nuova versione

1. Aggiungi le novità in cima a `CHANGELOG.md` sotto `## X.Y.Z — data`.
2. Esegui:

```powershell
.\rilascia.ps1 -Versione X.Y.Z
```

Lo script aggiorna il numero di versione, compila, salva su GitHub (commit + tag `vX.Y.Z`) e crea la release con l'exe allegato. Le copie di TurboPC già installate vedono la nuova versione e mostrano il pulsante «Aggiorna».

Le versioni pubblicate usano sempre **tre numeri** (`X.Y.Z`): lo script rifiuta gli altri formati. L'app comunque legge correttamente anche un quarto numero (`2.7.1.1` è più nuova di `2.7.1`) invece di ignorarlo.

## Aggiornamento automatico

TurboPC installa da solo una nuova versione solo se l'exe scaricato ha una **firma digitale Authenticode valida dell'editore atteso**. Un hash scaricato insieme all'exe non basta: chi può cambiare l'exe può cambiare anche l'hash.

**Oggi l'installazione automatica è spenta**, perché le release non sono firmate: il pulsante «Aggiorna» apre la pagina della release. Per accenderla serve:

1. un certificato di firma del codice (da un'autorità di certificazione, oppure Azure Trusted Signing);
2. firmare `dist\TurboPC.exe` in `rilascia.ps1` prima di creare la release (`signtool sign /fd SHA256 /tr <server orario> /td SHA256 ...`);
3. scrivere in `TurboPC.Core\SelfUpdate.cs` il nome dell'editore del certificato in `ExpectedPublisher` (e, per accettare solo quel certificato, l'impronta in `ExpectedThumbprint`), poi pubblicare quella versione: le copie già installate la scaricano a mano una volta.

Quando è accesa, la versione precedente resta accanto (`TurboPC.exe.old`) finché la nuova non conferma di essersi avviata; se non conferma entro un minuto, torna al suo posto la versione precedente.
