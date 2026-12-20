# Novità

Le note delle versioni recenti in italiano. Le versioni che non compaiono qui vengono mostrate in inglese (CHANGELOG.md).

## 1.16.0

- **Il draft segue il client di League (Windows)** — attiva *Impostazioni → Integrazione con il client di League* (è disattivata finché non lo fai; l'app lo chiede una volta) e la pagina Draft si compila da sola dalla tua selezione campioni: scelte, ban, ruoli della tua squadra, i campioni su cui i tuoi compagni stanno valutando (sbiaditi), e scambi dell'ordine di scelta, dei ruoli e dei campioni. Quando inizia una selezione campioni, la pagina Draft chiede se seguirla; nelle altre pagine un avviso propone di aprirla. Clicca su un compagno per vedere le scelte migliori per il suo ruolo tra tutti i campioni, e su te stesso per tornare alla tua pool. Contano solo i draft della Landa degli evocatori (classificate, draft normale, Clash); ARAM e le altre modalità vengono ignorate. Legge soltanto: Roster Control non clicca né cambia mai nulla nel client, e nulla lascia il tuo PC.

## 1.15.1

- **Roster Control su iPhone e iPad** — l'app è ora sull'App Store, gratis (iOS 15 o successivo). Per portare il tuo roster, invialo con un codice di condivisione (*Condividi…* nel menu del roster) e scansiona il suo codice QR con la fotocamera dell'iPhone, oppure invia tutti i tuoi dati con *Impostazioni → Backup → Invia con un codice…*. Su iPhone e iPad ora sono disponibili le mance in *Impostazioni → Sostieni lo sviluppo*.

## 1.15.0

- **Mance su iPhone e iPad** — *Impostazioni → Sostieni lo sviluppo* ora offre una mancia piccola, media o grande tramite l'App Store. Le mance non sbloccano nulla: tutto resta gratuito. Su Windows apre ancora GitHub Sponsors.

## 1.14.1

- **Telefoni e tablet** — il testo che usciva dal bordo destro dello schermo ora va a capo (l'avviso sui danni del Draft, le partite e la variazione della scheda Meta, la nota di OP.GG in Counter pick e la riga dello sponsor nelle Impostazioni), e la priorità di una scheda del roster viene abbreviata invece di finire sotto la sua percentuale di vittorie. Rimuovere un ban o un nemico non nasconde più il campione dietro un grande pulsante ×, le date del grafico Meta non si sovrappongono più in cinese, giapponese e coreano, e aprire un campione sulla scheda Meta fa scorrere le schede fino a essa.
- **Lingue** — i gruppi di ruolo di un nuovo roster (Top, Giungla e così via) prendono il nome nella lingua dell'app, e le etichette *previsto* e *complessivo* del Draft sono tradotte.

## 1.14.0

- **Lingue** — Roster Control ora parla inglese (USA e Regno Unito), spagnolo (Spagna e America Latina), portoghese brasiliano, francese, coreano, cinese semplificato e tradizionale e giapponese. Si avvia nella lingua del tuo dispositivo (in inglese se non è una di queste); cambiala in *Impostazioni → Visualizzazione → Lingua*. Nomi e descrizioni di campioni, oggetti, rune e abilità arrivano nella stessa lingua dalle traduzioni ufficiali di Riot, e la ricerca per nomi e soprannomi inglesi funziona ancora.
- **Invia feedback** — *Invia feedback…* in fondo alle Impostazioni segnala un bug o suggerisce un'idea. Diventa una issue sulla pagina GitHub del progetto che puoi seguire, con la versione dell'app e il dispositivo allegati. Puoi aggiungere il registro recente dell'app (il tuo nome e le cartelle vengono rimossi) e un indirizzo email per una risposta, che resta privato e non viene mai mostrato su GitHub.

## 1.13.0

- **Condividi con un codice** — *Condividi…* nel menu del roster ora ha **Ottieni un codice**: un codice come `K7QM-4XPA` (e un codice QR) che un amico, o tu su un altro computer, inserisce con *Inserisci un codice di condivisione…* nel menu del roster per aggiungere il roster. Un codice funziona una volta, per 30 minuti. Ciò che trasporta viene cifrato sul tuo computer usando il codice come chiave, quindi il server non vede mai il codice né nulla di leggibile. La condivisione tramite file funziona come prima.
- **Sposta tutto su un altro dispositivo** — *Impostazioni → Backup → Invia con un codice…* invia tutti i tuoi dati allo stesso modo. Inserire il codice sull'altro dispositivo chiede conferma prima di sostituirne i dati, e prima salva un backup di sicurezza.

## 1.12.2

- **Aggiungi campioni a un gruppo** — cliccare su un campione che è già nel gruppo lo toglie di nuovo, così puoi correggere un clic sbagliato nel selettore. I campioni già nel gruppo sono evidenziati.
- Il menu del clic destro di una scheda del roster mostra un segno di spunta accanto alla sua priorità attuale.

## 1.12.1

- La variazione sotto la percentuale di vittorie della scheda Meta mostra i centesimi di punto, come il grafico: un aumento di 0,03 punti non viene più indicato come "Nessuna variazione".

## 1.12.0

- **Finestre strette** — ora la finestra può essere ridotta fino a 420 × 520, per stare accanto al gioco o in un angolo dello schermo. Le pagine si riorganizzano: sotto i 1100 pixel di larghezza la barra laterale diventa una fila di icone, e sotto i 600 le schede passano in basso, le colonne si impilano e i pannelli laterali si aprono dal fondo della finestra.
- **Il grafico della scheda Meta si ingrandisce** — le percentuali di vittoria di solito si muovono di decimi di punto, quindi ora il grafico si adatta a quanto sono cambiate e il movimento è visibile. Una percentuale di vittorie che non si è mossa mantiene la scala più ampia con la linea del 50%.
- **Variazione su tutto il grafico** — la variazione sotto la percentuale di vittorie ora è calcolata dal primo giorno mostrato (fino a 30 giorni), non da ieri. Indica "Nessuna variazione" quando arrotondata è zero, e i cali sono in rosso (venivano mostrati in verde).
- La prima data del grafico non si sovrappone più alla percentuale in basso.
- **Scelta casuale** estrae tra tutti i campioni quando nessuno dei tuoi gruppi ha ancora campioni, e torna indietro appena ne aggiungi.

## 1.11.0

- **Draft** — una nuova pagina per la selezione campioni (Ctrl+9, o la barra laterale). Scegli il tuo lato, la tua posizione nell'ordine di scelta e il gruppo di ruolo che giochi, poi clicca su ban e scelte man mano che avvengono: ognuno va nello slot successivo nell'ordine delle classificate (ban, poi B1, R1, R2, B2…), oppure trascinalo su qualsiasi slot. A ogni passo i tuoi campioni per quel ruolo vengono classificati:
  - **Alla cieca**, prima che venga scelto il tuo avversario di corsia: per percentuale di vittorie prevista contro tutti quelli che potrebbero ancora giocare la tua corsia, ponderata per quanto spesso OP.GG vede ognuno scelto (i campioni bannati e scelti escono), con una penalità per la quota di quelli che lo counterano. I probabili counter sono elencati su ogni scelta.
  - **Contro il tuo avversario di corsia** una volta scelto: decide la tua nota sul matchup, altrimenti la percentuale di vittorie testa a testa di OP.GG. Le scelte nemiche ricevono automaticamente il loro ruolo più probabile; clicca sull'icona di un ruolo per impostarlo.
  - Le tue stelle e la priorità decidono i quasi pareggi, le tue note contro gli altri nemici contano un po', e fino a 3 campioni fuori dalla tua pool compaiono quando farebbero meglio.
  - Durante i ban suggerisce i ban per la tua pool, e avvisa quando la tua squadra ha solo danni fisici o solo danni magici.
  - Clicca su un suggerimento per confermarlo.
