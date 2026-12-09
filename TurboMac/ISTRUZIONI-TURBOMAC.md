# TurboMac — istruzioni per Claude Code sul Mac

Questo documento serve a Claude Code sul Mac per costruire **TurboMac**, la versione per macOS di **TurboPC**. TurboPC è un'app per Windows (C# / WPF) che Christian usa già e che funziona bene. TurboMac deve avere **lo stesso spirito, lo stesso aspetto e le stesse regole**, ma usare gli strumenti nativi di macOS.

Se insieme a questo file c'è la cartella `TurboPC/` con il codice sorgente, usala come **riferimento per la logica**: testi in italiano, regole di analisi, soglie. È codice Windows (C#), quindi non va compilata né convertita riga per riga.

---

## 1. Cosa costruire

- App nativa macOS in **Swift + SwiftUI**. È un progetto Xcode, con target **macOS 13 Ventura o successivo**.
- **Universal** (Apple Silicon + Intel), senza dipendenze esterne obbligatorie.
- Nome: **TurboMac**. Bundle id: `it.christian.turbomac`.
- Lingua dell'interfaccia: **solo italiano**, con un tono semplice e senza gergo tecnico.
- Distribuzione: per ora solo uso personale.
  - Firma ad-hoc o "Sign to Run Locally".
  - Niente App Store e niente sandbox: l'app deve leggere cartelle di sistema e lanciare comandi.
  - Disattiva l'App Sandbox nell'entitlements.
- Alla fine produci **`TurboMac.app`** e copiala in `~/Downloads/`.
  - Prima di sovrascrivere una versione esistente **chiedi conferma** a Christian.
  - Tieni la versione precedente come `TurboMac-vecchio.app`.

### Icona
È la stessa di TurboPC: quadrato arrotondato con gradiente diagonale da `#4C8DFF` a `#8A5CFF` e un fulmine bianco pieno al centro. Il tracciato del fulmine, in coordinate da 0 a 1, è:
`M0.60,0.02 L0.16,0.58 L0.46,0.58 L0.36,0.98 L0.84,0.40 L0.53,0.40 L0.66,0.02 Z`
Generala in tutte le misure dell'AppIcon (da 16 a 1024 px), disegnandola con codice (per esempio uno script Swift o Python), non a mano.

---

## 2. Aspetto (deve sembrare TurboPC)

Tema scuro fisso, con questa palette:

| Uso | Colore |
|---|---|
| Sfondo finestra | `#0E1217` |
| Barra laterale | `#131922` |
| Card | `#1A222D` (bordo `#2A3545`, raggio 10) |
| Testo | `#E8ECF2` |
| Testo secondario | `#93A0B4` |
| Accento | `#4C8DFF`, gradiente pulsanti principali `#4C8DFF → #8A5CFF` |
| OK / verde | `#34D399` |
| Attenzione / giallo | `#FBBF24` |
| Pericolo / rosso | `#F87171` |

**Struttura:**
- Barra laterale a sinistra con logo e voci divise in sezioni. Il contenuto sta a destra, in card.
- Titolo pagina grande, con sottotitolo grigio che spiega a cosa serve la pagina.
- Badge di rischio colorati sulle azioni: **Sicuro** (verde), **Moderato** (giallo), **Avanzato** (rosso).
- Le operazioni lunghe mostrano un **pannello di output** in basso con il log riga per riga (font monospazio), un titolo «… in corso / terminato» e il pulsante «Chiudi».

---

## 3. Regole che valgono per tutta l'app (importanti)

1. **Ogni azione spiega cosa fa.** Ogni voce ha «**Cosa fa:**» e «**Vantaggio:**» in italiano semplice.
2. **Niente di distruttivo senza conferma.**
   - Prima di cancellare, spostare o modificare impostazioni compare un dialogo che dice esattamente cosa succede.
   - I file vanno **nel Cestino** (`FileManager.trashItem`), mai eliminati per sempre.
3. **Reversibile quando possibile.**
   - Le riorganizzazioni di cartelle salvano un registro per poterle annullare.
   - Le impostazioni cambiate hanno sempre un «Ripristina».
4. **Cronologia**: ogni operazione fatta va scritta con data, categoria e descrizione in `~/Library/Application Support/TurboMac/cronologia.log`. Si vede nella pagina «Cronologia e impostazioni».
5. **Cartelle protette**: niente suggerimenti di cancellazione dentro `/System`, `/Library`, `/Applications`, `~/Library` (tranne le cache note), la radice del disco e la home stessa.
6. **Privilegi di amministratore** solo quando servono, chiedendoli al momento.
   - Su Mac l'app non parte come admin, come succedeva su Windows.
   - Usa `osascript -e 'do shell script "…" with administrator privileges'` per i comandi che lo richiedono.
   - Prima spiega a Christian perché serve la password.
7. Testi brevi e chiari, plurali corretti («1 volta», «2 volte»), numeri in formato italiano.

---

## 4. Pagine (ordine nella barra laterale)

### HOME — «Stato del PC» → qui «Stato del Mac»
- Sottotitolo: versione di macOS e modello del chip.
- **Punteggio di salute** da 0 a 100 in un cerchio, con frase tipo «Il Mac è in ottima forma». Accanto c'è il pulsante **Boost**: svuota la cache dell'utente sicura con `purge` (richiede admin, quindi chiedi) e cancella i file temporanei sicuri.
- **Riquadri live, aggiornati ogni 2 secondi**, con percentuale grande, barra e righe di dettaglio:
  - **RAM**: usata/totale e pressione della memoria (`host_statistics64`).
    - Caratteristiche: quantità, tipo (LPDDR5 ecc.) e velocità se disponibili, da `system_profiler SPMemoryDataType -json`.
  - **CPU**: utilizzo % (`host_processor_info`).
    - Caratteristiche: modello (es. Apple M3 Pro), numero di core performance + efficiency, da `sysctl hw.perflevel0/1.physicalcpu` e `machdep.cpu.brand_string`.
  - **GPU**: utilizzo % se leggibile da IOKit (`IOAccelerator` → `PerformanceStatistics` → «Device Utilization %»).
    - Caratteristiche: nome e numero di core GPU, da `system_profiler SPDisplaysDataType -json`.
    - Temperatura e consumo solo se disponibili senza admin; altrimenti non mostrarli e non inventarli.
  - **Disco di sistema**: % usata, spazio libero di quello totale, tipo e stato SMART.
  - **File inutili**: dimensione stimata, con pulsante «Vai alla pulizia».
- **Sezione «Dischi»**: una card per ogni disco fisico (`diskutil list -plist` + `diskutil info -plist`).
  - Mostra modello, tipo (SSD interno, USB, Thunderbolt…), capacità e salute SMART («Verified» = buona).
  - Per ogni volume montato: barra dello spazio con «X liberi di Y».
- **«Controllo integrità»**: elenco di voci con icona verde/gialla/rossa, titolo, spiegazione e pulsante che porta alla pagina giusta. Per esempio:
  - file inutili oltre 300 MB;
  - troppe app all'avvio (più di 6);
  - disco quasi pieno (sotto il 15%);
  - memoria sotto pressione;
  - aggiornamenti di macOS disponibili;
  - crash recenti trovati da «Diagnosi problemi».

### OTTIMIZZA
- **Pulizia**: categorie con dimensione, casella di scelta e spiegazione. Prima si scansiona, poi si pulisce, dopo una conferma.
  - Categorie:
    - cache utente `~/Library/Caches` (escluse quelle critiche);
    - log `~/Library/Logs`;
    - cache dei browser (Safari, Chrome, Edge, Firefox);
    - Xcode DerivedData, archivi e simulatori vecchi, se presenti;
    - cache di Homebrew (`brew cleanup -n` per stimare);
    - download parziali;
    - Cestino;
    - rapporti di crash vecchi.
  - Le categorie sicure sono preselezionate, le altre no.
- **Ottimizzazioni**: impostazioni `defaults write` utili e reversibili, ognuna con interruttore, «Cosa fa», «Vantaggio», badge di rischio e **lettura dello stato attuale**. Per esempio:
  - animazioni del Dock più veloci e nascondi automatico senza ritardo;
  - Finder che mostra le estensioni dei file e la barra del percorso;
  - nessun file `.DS_Store` su dischi di rete e USB;
  - riduci la trasparenza;
  - screenshot salvati in una cartella dedicata.
  - Ogni modifica si annulla con «Ripristina».
- **Avvio automatico**: elenco di Elementi di login, `~/Library/LaunchAgents` e `/Library/LaunchAgents` (questi in sola lettura o con admin) e app con Login Item (`SMAppService` dove possibile).
  - Ogni voce mostra il nome comprensibile, il produttore e un interruttore per disattivarla (`launchctl bootout` / spostare il plist in una cartella «disattivati» per poterlo ripristinare).

### GESTISCI
- **Processi**: elenco con CPU % e memoria, ricerca, ordinamento e pulsante «Chiudi» (prima `terminate`, poi la chiusura forzata solo se confermata).
- **App installate**: app in `/Applications` e `~/Applications` con dimensione, versione e ricerca. Il pulsante «Sposta nel Cestino» chiede conferma e avvisa dei file residui in `~/Library`.
  - In più c'è la card **«Devi formattare il Mac? Salva l'elenco dei programmi»**. Crea una cartella, preferibilmente su chiavetta USB, con:
    - l'elenco completo in **HTML** (tema chiaro e scuro, ogni app con link «Cerca» su Bing) e in **CSV** (separatore `;`, UTF-8 con BOM);
    - il **Brewfile** (`brew bundle dump`) con formule, cask e app del Mac App Store tramite `mas` se installato;
    - uno script `Reinstalla-programmi.command`, eseguibile con doppio clic: installa Homebrew se manca e lancia `brew bundle install`;
    - un `LEGGIMI.txt`;
    - una copia di TurboMac.app.
  - Pulsante «Reinstalla da un elenco salvato…» per usare il Brewfile dopo la formattazione.
  - Se Homebrew non è installato, l'elenco HTML e CSV si crea comunque e la reinstallazione automatica viene spiegata come «non disponibile».
- **Archiviazione**: uso dello spazio per cartelle principali (Documenti, Download, Desktop, Immagini, Film, Musica, Libreria) con barre, e accesso a Gestione spazio di macOS.
- **Analisi cartella**: è la funzione più importante da replicare bene. Si sceglie una cartella; ci sono i pulsanti rapidi Download, Documenti, Scrivania, Immagini e Filmati. Una sola scansione, annullabile, produce:
  - riepilogo con dimensione totale, numero di file, spazio sprecato dai duplicati e numero di sottocartelle;
  - **suggerimenti con pulsante d'azione**, ciascuno confermato prima:
    - duplicati nel Cestino (tieni la copia più vecchia);
    - riorganizza per tipo nelle sottocartelle Immagini/Documenti/Video/Musica/Archivi/Installer/Codice/Altro, con **annullamento** tramite registro JSON in Application Support;
    - installer `.dmg`/`.pkg` vecchi più di 30 giorni nella cartella Download;
    - archivi `.zip` già estratti accanto alla loro cartella;
    - file con nomi tipo «copia», «(1)», «copy»;
    - file temporanei;
    - cartelle vuote;
    - file non toccati da più di 2 anni (solo informativo);
  - barre per tipo di file e per sottocartella, con pulsante «Analizza» per entrare in una sottocartella;
  - **i 25 file più grandi** con «Mostra nel Finder» e «Nel Cestino»;
  - **gruppi di duplicati** (file sopra 100 KB): confronto per dimensione, poi hash dei primi 64 KB, poi hash completo SHA-256.
  - Nelle cartelle protette i suggerimenti diventano solo informativi.

### SISTEMA
- **Diagnosi problemi**: legge gli ultimi 7 o 30 giorni (a scelta) e raggruppa i problemi.
  - Fonti:
    - crash e blocchi delle app: `~/Library/Logs/DiagnosticReports` e `/Library/Logs/DiagnosticReports` (`.ips`, `.crash`, `.hang`);
    - **kernel panic**: file `panic-*`;
    - spegnimenti e riavvii anomali: `log show --predicate 'eventMessage contains "Previous shutdown cause"' --last 30d` e codice causa (es. `-128`, `-62`, `3`, `5`), tradotto in italiano;
    - problemi del disco: `diskutil verifyVolume` solo se richiesto;
    - aggiornamenti non riusciti, se rilevabili.
  - Ogni problema è una card con barra laterale colorata, badge **Grave / Da controllare / Informativo / Innocuo** e quante volte è successo, con prima e ultima volta.
  - La card contiene «**Cosa significa:**», «**Causa probabile:**», i dettagli (quali app, quale componente) e i pulsanti «**Soluzioni proposte**»: aggiorna l'app, reinstalla, controlla il disco con Utility Disco, avvia in modalità sicura (spiegazione), Monitoraggio Attività, Cerca online.
  - Una sezione «Dettagli tecnici» apribile mostra il testo originale.
  - Gli «errori» innocui vanno raggruppati a parte con la nota «puoi ignorarli».
  - In alto c'è un giudizio generale: «C'è un problema serio da risolvere» oppure «Il Mac è in salute».
  - Ogni card ha il pulsante **«Elimina»**: nasconde il problema fino all'ultima occorrenza. **Se si ripresenta, ricompare** contando solo i casi nuovi. Lo stato si salva in Application Support.
  - In alto ci sono «**Ripristina N problemi eliminati**» e «**Svuota i rapporti di crash…**». Quest'ultimo chiede conferma e prima fa una copia di sicurezza in uno zip.
- **Aggiornamenti** (al posto di «Driver e aggiornamenti», perché su Mac i driver non si gestiscono a parte):
  - card «Il tuo Mac»: modello, chip, numero di serie **nascosto**, versione di macOS;
  - aggiornamenti di macOS: `softwareupdate -l`, elenco con casella di scelta, poi «Installa selezionati» (richiede admin; avvisa del riavvio);
  - aggiornamenti delle app: `brew outdated` e `brew upgrade` se c'è Homebrew; `mas outdated` se c'è mas; altrimenti un link all'App Store › Aggiornamenti;
  - firmware: spiega che su Mac arriva insieme agli aggiornamenti di macOS.
- **Protezione e riparazione**: XProtect e Gatekeeper attivi (`spctl --status`), FileVault (`fdesetup status`), firewall, SIP (`csrutil status`, solo lettura).
  - Azioni con output: verifica del disco (`diskutil verifyVolume /`), «riavvia il Dock e il Finder», ricostruzione dell'indice di Spotlight (admin, con conferma), svuotamento della cache DNS.
- **Rete**: test della connessione (ping e DNS), svuota la cache DNS, mostra l'IP, rinnova il DHCP; DNS Cloudflare e Google con «Ripristina automatici».
- **Strumenti**: scorciatoie a Monitoraggio Attività, Utility Disco, Console, Informazioni di sistema, Terminale e Impostazioni di Sistema › Generali › Spazio.
- **Cronologia e impostazioni**: elenco delle operazioni fatte, eventuali opzioni (es. Boost automatico quando la memoria è sotto pressione).

---

## 5. Come lavorare

1. Parti dalla struttura del progetto: barra laterale, tema, componenti riutilizzabili (card, badge, pannello di output, dialogo di conferma) e cronologia.
2. Poi fai, **in quest'ordine**:
   1. Home con i riquadri live e la sezione Dischi;
   2. Analisi cartella;
   3. App installate con «Salva elenco programmi»;
   4. Diagnosi problemi;
   5. Pulizia;
   6. Avvio automatico;
   7. il resto.
3. Dopo ogni pagina, **compila e prova davvero** sul Mac: avvia l'app e controlla che i dati letti siano veri. Fai uno screenshot della finestra (`screencapture -l`) e guardalo prima di dire che è finita.
4. Per le funzioni che cancellano o modificano qualcosa, prova su una **cartella di prova creata apposta**, mai sui file veri di Christian.
5. Non eseguire mai installazioni (aggiornamenti di macOS, `brew bundle install`) durante i test: verifica solo che la ricerca funzioni.
6. Se un dato non è leggibile senza admin o su quel tipo di Mac, l'app lo deve dire chiaramente («non disponibile su questo Mac»), mai mostrare valori finti.
7. A fine giornata riepiloga in italiano cosa funziona, cosa è stato provato e cosa manca.
