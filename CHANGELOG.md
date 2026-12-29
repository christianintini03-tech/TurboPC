# Novità di TurboPC

## 2.9.0 — in collaudo
- **Menu più corto:** da 20 voci (22 nella prima copia di collaudo) a 7, più Impostazioni. Le pagine simili sono diventate schede della stessa sezione: Pulizia e spazio, Prestazioni, Benchmark Lab, Gestione PC, Strumenti di Windows. Nessuna funzione tolta: la ricerca (Ctrl+K) trova anche i nomi vecchi e [docs/UNIFICAZIONE-2.9.md](docs/UNIFICAZIONE-2.9.md) dice dove è finita ogni cosa.
- **Meno doppioni:** una sola scansione per file grandi e duplicati, una sola ricerca per aggiornamenti e driver, una sola lettura dei registri di Windows, un solo storico per benchmark e FPS.
- **Benchmark Lab:** prove ripetute con condizioni, sensori e fotografia del PC; confronto prima/dopo di prestazioni, temperature e consumi; risultati non confrontabili o non verificabili segnalati con il motivo; importazione da PresentMon, OCAT, FrameView, CrystalDiskMark, CSV e risultati scritti a mano. Lo storico e i confronti FPS di prima si vedono ancora.
- **Fotografie del PC prima e dopo gli aggiornamenti** di Windows e dei driver installati da TurboPC, con l'elenco di cosa è cambiato.
- **Gestione PC:** hardware, sensori con la fonte di ogni lettura, driver con versione installata e ultima verificata da fonte ufficiale, stabilità dai registri di Windows, salute dei dischi, copia dei driver, rapporto di testo.
- **Copia e ripristino dei dati di TurboPC** in un file .zip, con anteprima e copia di sicurezza automatica.
- **Profili per gioco:** due opzioni reversibili, spente in partenza: schermo alla frequenza massima e scheda video dedicata. I nomi dei giochi con caratteri invisibili si leggono bene.
- **Sunshine e Moonlight protetti ovunque:** TurboPC non li chiude, non li toglie dall'avvio, non li aggiorna e non li disinstalla. Il vecchio comando «Aggiorna tutti i programmi» li aggiornava: al suo posto c'è «Cerca tutti gli aggiornamenti», che li esclude.
- Un test non riuscito non cancella più l'ultimo risultato buono, e un file dei risultati illeggibile viene messo da parte invece di essere sovrascritto.
- Copia di collaudo con dati separati (vedi README).

## 2.8.1 — 15/12/2026
- **Nuova pagina «Impostazioni»** (in fondo al menu laterale, al posto di «Aspetto»): tema, trasparenza, aggiornamenti di TurboPC, Boost intelligente, icona vicino all'orologio e avvisi, tutto in un posto. **«Cronologia»** è ora una pagina a parte, solo con l'elenco delle modifiche.
- **Cerca aggiornamenti a mano**: in «Impostazioni» c'è il riquadro «Aggiornamenti di TurboPC» con la versione installata e il pulsante «Cerca aggiornamenti». Si apre anche dal menu dell'icona vicino all'orologio e da Ctrl+K. L'esito è chiaro: versione nuova, già aggiornato, oppure controllo non riuscito e perché (niente rete, GitHub lento, troppe richieste). Un problema di rete non nasconde più una versione nuova già trovata.
- **Confronto FPS automatico**: TurboPC trova da solo PresentMon in Download, Desktop o Documenti e registra il gioco con «Registra prima» e «Registra dopo»: 10 secondi per tornare nel gioco, 60 secondi di registrazione con conto alla rovescia e un suono all'inizio e alla fine. Il gioco viene scelto da solo quando non ci sono dubbi. Il confronto parte da solo appena ci sono le due registrazioni e dice in una riga se è meglio, peggio, uguale o non confrontabile. TurboPC non scarica PresentMon; lo avvia (come amministratore, come TurboPC) solo se ha una firma digitale valida, ricontrollata a ogni registrazione, e mostra chi l'ha firmato. Se PresentMon dà un errore, la pagina riporta il suo messaggio. Restano i comandi da copiare (con il percorso intero del PresentMon trovato, di qualsiasi versione: funzionano da qualsiasi cartella) e i file CSV scelti a mano.
- **Profili per gioco più semplici**: quattro passi numerati; il gioco viene scelto da solo quando non ci sono dubbi (un solo programma aperto, o un gioco con profilo salvato); «Usa le scelte consigliate» accende piano energetico al massimo e pausa degli aggiornamenti (i programmi da chiudere restano una tua scelta). Prima il nome del gioco non si poteva scrivere: la casella non accettava testo. Ogni opzione spiega cosa fa; le scelte si salvano da sole e un profilo nuovo non si salva finché non scegli qualcosa.

## 2.8.0 — 14/12/2026
- **Cosa rallenta il PC** (nuova pagina, in sola lettura): misura per 15, 30 o 60 secondi quali programmi usano più CPU e più letture e scritture, con orario e durata. Distingue i programmi di avvio da quelli misurati davvero. Se mancano dati o permessi lo dice, invece di dare la colpa a un'app.
- **Confronto FPS** (nuova pagina): importa due acquisizioni di PresentMon (o CSV equivalenti), prima e dopo una modifica, e confronta FPS medi, 1% low e tempi dei fotogrammi. Salva gioco, risoluzione, preset, build di Windows, driver e durata; segnala prove troppo brevi o non confrontabili. TurboPC non installa niente: PresentMon lo scarichi tu.
- **Profili per gioco** (nuova pagina): scelte diverse per ogni gioco, con anteprima delle modifiche e dei programmi che verrebbero chiusi. Mostra scheda video usata dal gioco, monitor, frequenza effettiva e VRR quando si possono rilevare, altrimenti «non verificato». Un profilo nuovo ha tutto spento (anche Boost RAM e pausa aggiornamenti) e le scelte salvate non vengono sovrascritte. Consigli solo da problemi misurati, altrimenti «Nessun intervento consigliato». Defender, firewall e Integrità della memoria non vengono mai toccati.
- Il benchmark dell'hardware resta com'era.

### Correzioni (preparate come 2.7.2, incluse in questa versione)
- **Modalità gioco: ripristino affidabile.** Se il piano energetico o la pausa degli aggiornamenti non tornano com'erano, TurboPC lo dice («Ripristino incompleto») e con «Riprova ripristino» rifà solo quello che manca. I programmi chiusi si riaprono una volta sola. Se TurboPC non riesce a salvare cosa sta per cambiare, non cambia niente.
- **Modalità gioco: chiusura prudente.** Ogni processo viene ricontrollato un attimo prima di chiuderlo; le app che chiedono di salvare restano aperte e non vengono mai chiuse a forza. Sunshine, Tailscale, Elgato Wave Link e Stream Deck sono sempre esclusi, anche se scelti prima.
- **Pulizia: conti giusti.** Un file trovato da più percorsi sovrapposti della stessa voce viene contato (ed eliminato) una volta sola. Dopo la pulizia vedi quanti file non si sono potuti eliminare (in uso o protetti) e quanti sono stati lasciati apposta (troppo recenti).
- **Aggiornamenti più sicuri.** TurboPC installa da solo una nuova versione solo se è firmata digitalmente dall'editore atteso; finché le versioni non sono firmate, il pulsante «Aggiorna» apre la pagina per scaricarla. Le versioni con quattro numeri vengono confrontate correttamente.
- Test automatici per modalità gioco, protezioni, pulizia e aggiornamenti.

## 2.7.1 — 14/12/2026
- **Modalità gioco più sicura**: l'elenco «Programmi da chiudere» mostra solo programmi che si chiudono senza danni.
  - In alto i consigliati (sincronizzazione, chat, app in background), poi le app aperte con una finestra.
  - Non compaiono mai programmi di Windows, driver, mouse, tastiera, cuffie e luci, scheda video, audio, ventole e overclock, antivirus, VPN, controllo remoto e launcher dei giochi.
  - Nel dubbio un programma non viene proposto.
  - I programmi protetti scelti con la 2.7.0 vengono tolti dalle scelte e non vengono mai chiusi.

## 2.7.0 — 14/12/2026
- **TurboPC vicino all'orologio**: chiudendo la finestra resta attivo come icona.
  - Clic per aprirlo; clic destro per Boost, Modalità gioco ed Esci.
  - Se lo riapri dal desktop torna in primo piano quello già aperto, invece di partirne un secondo.
  - Si può spegnere in «Cronologia e impostazioni».
- **Avvia con Windows** (facoltativo, spento all'inizio): parte da solo all'accesso, solo come icona, senza aprire la finestra.
- **Avvisi di Windows**, una sola volta per problema; cliccando l'avviso si apre la pagina giusta:
  - processore, scheda video o SSD troppo caldi;
  - disco di sistema quasi pieno;
  - salute di un SSD in peggioramento;
  - aggiornamenti di Windows, driver o una nuova versione di TurboPC.
- **Modalità gioco** (nuova pagina, anche da Ctrl+K e dall'icona):
  - piano energetico al massimo, aggiornamenti di Windows in pausa (al massimo 24 ore) e RAM liberata;
  - chiude i programmi che scegli tu, dopo averli elencati e aver chiesto conferma;
  - alla fine rimette tutto com'era e riapre i programmi; si disattiva da sola se spegni o riavvii il PC.
- **Boost intelligente** funziona anche con TurboPC vicino all'orologio.
- **Sempre leggera**: vicino all'orologio usa circa lo 0,1% di un core e una quarantina di MB; i controlli più pesanti girano al massimo una volta al giorno.

## 2.6.0 — 14/12/2026
- **Menu laterale in stile macOS**: tutte le pagine sono a sinistra con icona e nome, divise in gruppi da una linea sottile. Le schede in alto sono state tolte.
  - Si riduce alle sole icone con il pulsante in alto, con **Ctrl+B** o da Ctrl+K.
  - Si riduce da solo quando la finestra è stretta.
- **Titolo della pagina** nella barra in alto: compare solo quando scorri e il titolo grande esce dalla vista.
- Barra di scorrimento del menu sottile, visibile solo passandoci sopra.
- **TurboPC si aggiorna da solo**:
  - controlla su GitHub all'avvio e ogni 6 ore;
  - se c'è una versione nuova compare il pulsante «Aggiorna a X», che scarica la versione nuova, sostituisce l'exe e riavvia TurboPC;
  - si può controllare anche da Ctrl+K («Cerca aggiornamenti di TurboPC»).
- **Trasparenza da 0 a 100**: la finestra lascia vedere nitidamente cosa c'è dietro, sia in primo piano sia dietro altre finestre. L'intensità la decidi tu con il cursore.
- **Più leggera**:
  - in primo piano usa circa un terzo della CPU di prima;
  - dietro altre finestre aggiorna i dati ogni 5 secondi invece di 2;
  - ridotta a icona si ferma e restituisce memoria a Windows.

## 2.5.1 — 14/12/2026
- **Trasparenza corretta**: con TurboPC in primo piano lo sfondo diventava nero. Ora usa l'effetto acrilico di Windows 11, che lascia vedere lo sfondo sfocato anche mentre usi la finestra. Quando TurboPC è dietro un'altra finestra, Windows mostra un grigio uniforme al posto della sfocatura (come negli altri programmi di Windows 11).
- Tolto l'interruttore «Sfoca lo sfondo»: su Windows 11 lo sfondo nitido diventava nero anche lui. Il cursore «Intensità» resta.

## 2.5.0 — 14/12/2026
- **Tema Vetro**: riquadri di vetro con bordo luminoso, angoli morbidi, pulsanti a capsula blu e una sfumatura blu-viola-verde acqua sullo sfondo. È chiaro o scuro insieme a Windows.
- **Trasparenza**: un interruttore a parte nel pannello dell'ingranaggio (in basso a sinistra), valido con tutti i temi (Chiaro, Grafite, Vetro, Segui Windows). La finestra lascia vedere cosa c'è dietro; testi e colori restano pieni per restare leggibili.
- **Intensità** della trasparenza regolabile con un cursore (dal 10 al 100%) e interruttore «Sfoca lo sfondo»: acceso lo sfondo dietro si vede sfocato, spento si vede nitido.
- La trasparenza si attiva o disattiva anche da Ctrl+K scrivendo «Trasparenza».

## 2.4.0 — 10/12/2026
- **Aggiorna tutto** (in Driver e aggiornamenti): un solo pulsante cerca insieme gli aggiornamenti di Windows (sicurezza, .NET, Defender, driver), l'ultimo driver NVIDIA Game Ready dal sito ufficiale e le app installate con un aggiornamento disponibile (winget). Si installano da TurboPC senza aprire altri programmi: tutte insieme con «Aggiorna selezionati» oppure una alla volta con il pulsante «Aggiorna» su ogni voce.
- Il driver NVIDIA viene scaricato, controllato (firma digitale di NVIDIA) e installato senza finestre.
- Si può anche far partire l'aggiornamento automatico delle app del Microsoft Store.
- Le anteprime e gli aggiornamenti facoltativi di Windows restano non spuntati: si scelgono a mano.

## 2.3.0 — 10/12/2026
- **Nuova grafica**: le pagine sono raggruppate in 5 sezioni (Home, Pulizia, Ottimizza, Sistema, Strumenti) nella barra di icone a sinistra, con le pagine della sezione come schede in alto.
- **Temi**: «Chiaro» (fondo bianco, accento blu), «Grafite» (fondo nero, accento lime) oppure «Segui Windows», che passa da solo tra chiaro e scuro insieme a Windows. Si sceglie dall'ingranaggio in basso a sinistra e cambia subito, senza riavviare.
- **Ricerca rapida** (Ctrl+K): scrivi il nome di una pagina o di un tema e premi Invio.
- **Home** a riquadri, con mini-grafici dell'uso di CPU e RAM nell'ultimo minuto e mezzo.
- **Ottimizzazioni, Pulizia e pagine azioni** a righe compatte: si vede subito cosa fa ogni voce, cliccando la riga si apre la spiegazione completa.
- **Barra di stato** in basso: uso di CPU, RAM e GPU, spazio libero sul disco di sistema e temperature di CPU, scheda video e SSD.
- **Temperatura del processore** nella Home e nella barra di stato, se è aperto MSI Afterburner (Windows da solo non la rende disponibile).

## 2.2.1 — 23/11/2026
- **Stampa** (in Protezione e riparazione): «Riavvia lo spooler di stampa» per sbloccare stampe che non partono o stampanti «non in linea» senza riavviare il PC, e «Svuota la coda di stampa bloccata» per eliminare i documenti rimasti incastrati.

## 2.2.0 — 18/11/2026
- **Stress test** (nuova pagina): processore e scheda video al massimo per 5, 10 o 15 minuti (la scheda video con un carico grafico da gioco pesante, vicino al suo limite di consumo). Grafici in tempo reale di temperature e prestazioni, si ferma da solo se le temperature diventano pericolose. Se il PC si spegne o si riavvia durante il test, alla riaccensione TurboPC mostra cosa è stato registrato e la causa più probabile (alimentatore o calore).
- **Temperatura degli SSD in tempo reale** nella Home (aggiornata ogni 20 secondi), con avviso se un SSD supera i 70 °C.
- **Andamento nel tempo**: ogni benchmark viene salvato e mostrato su un grafico, per vedere se il PC peggiora o migliora.
- **Punteggio complessivo**: un solo numero per confrontare i PC (1000 = PC di riferimento).
- **Confronto di più PC insieme**: scegli più file esportati e vedi tutti i PC affiancati, con il migliore di ogni test in verde.

## 2.1.0 — 18/11/2026
- **Benchmark più affidabili e confrontabili tra PC**: ogni misura viene ripetuta più volte e si tiene il valore centrale; per ogni test è indicata l'affidabilità (±%).
- Prima dei test TurboPC controlla che il PC sia pronto (programmi in background, batteria, piano energetico) e avvisa se i risultati potrebbero essere falsati.
- **GPU**: calcolo più preciso e velocità della memoria video misurata con gli shader (prima oscillava molto); sicuro anche sulle schede deboli.
- **Dischi**: file di prova preparato prima delle misure (come CrystalDiskMark), lettura e scrittura sequenziali con più richieste insieme: valori più vicini ai dati dichiarati.
- **RAM**: usa tutti i core e un'area di memoria più grande delle cache di qualsiasi processore.
- **Confronta con altri PC** (nuovo): esporta i risultati in un file, aprilo con TurboPC su un altro PC e vedi le differenze voce per voce; «Copia risultati» per incollarli in un messaggio.
- I risultati dei test precedenti non sono confrontabili con quelli nuovi e vengono ignorati.

## 2.0.1 — 18/11/2026
- **Benchmark CPU** rifatto: tre prove (numeri interi con salti, calcolo vettoriale, accessi in memoria) che distinguono meglio i processori. Il risultato mostra il processore testato e la percentuale rispetto al riferimento (Ryzen 9 9900X). I vecchi punteggi CPU non sono confrontabili e vengono ignorati.

## 2.0.0 — 18/11/2026
- **Benchmark e salute** (nuova pagina): test di CPU (single e multi-core), RAM (lettura, scrittura, copia, latenza), GPU (TFLOPS e memoria video, per ogni scheda) e dischi (sequenziale e casuale 4K), con confronto col test precedente.
- **Salute dei dischi**: vita residua, TB scritti, ore di accensione, temperatura, spegnimenti non sicuri ed errori letti dal controller degli SSD.
- **Piano energetico**: scelta tra «Prestazioni eccellenti» (creato se nascosto) e «Prestazioni elevate».
- **Home**: riquadri RAM, CPU, GPU con caratteristiche (tipo e velocità RAM, core e cache CPU, temperatura e consumo GPU) e nuova sezione Dischi.
- **Driver e aggiornamenti** (nuova pagina): driver da Windows Update con installazione, strumenti dei produttori, elenco driver installati.
- **Diagnosi problemi** (nuova pagina): legge il registro eventi, spiega cause e soluzioni; problemi eliminabili e svuotamento del registro con copia di sicurezza.
- **Analisi cartella** (nuova pagina): file più grandi, duplicati, suggerimenti di riorganizzazione con annullamento.
- **App installate**: «Salva elenco programmi» per reinstallare tutto dopo la formattazione (winget).
- Icona dell'app; corretto «Disattiva Widget / Notizie e interessi», ora ha effetto subito.

## 1.0.0 — 16/11/2026
- Prima versione: pulizia, ottimizzazioni, avvio automatico, processi, app installate, archiviazione, protezione e riparazione, rete, strumenti, cronologia.
