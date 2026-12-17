# UI/UX Guidelines

> Stato: IN COMPILAZIONE. Wireframe da approvare prima dello sviluppo delle interfacce principali (D-006).
> Fase 1: wireframe **approvati** (D-030).

## Identità (D-074)
Identità visiva Consulens, coerente con la Piattaforma.

| Token | Valore | Uso |
|---|---|---|
| `primary` | `#1C2D44` | Navigazione laterale, titoli, pulsanti principali |
| `accent` | `#256EFF` | Link, stati attivi, focus |
| `secondary` | `#DEECFF` | Superfici evidenziate, selezione |
| `text` | `#345577` | Testo principale |
| `text-subtle` | `#7B8797` | Testo secondario |
| Titoli | Quasimoda → Poppins (fallback) | Licenza Quasimoda da verificare |
| Testo | Poppins | Licenza OFL |

## Principi (brief §10, decisioni)
- Navigazione laterale, ricerca globale, centro notifiche (D-072), pannelli laterali, viste salvate, tabelle configurabili, aggiornamenti in tempo reale.
- Componenti: shadcn/ui (Radix + Tailwind) personalizzati con i token sopra (D-060).
- Accessibilità: contrasto WCAG AA, navigazione da tastiera.
- Riferimenti di qualità: ActiveCampaign, Tidio, ClickUp, Linear.

## Design system di riferimento
Design system "Consulens" (artifact https://claude.ai/artifact/BBs2HjXDp3nzB1JJUaWmdX): registro **Piattaforma**. Valori usati nei wireframe: fondo `#f0f7ff`, superfici `#ffffff`, bordi `#dbe7fa`, accento `#2c6bff`, titoli `#1d2d44`, testo `#345577`, testo secondario `#627793`; raggi 7px (bottoni), 10px (campi), 12px (avvisi), 15px (card); icone Remix Icon al tratto. I token della tabella sopra vanno allineati a questi valori.

## Grafica attuale: Figma (D-163)
Riferimento per tutte le schermate: file Figma `LcRigo7He0z4DFF9Ui22tV`, pagina "Schermate attuali" (sezioni CRM, Operatività,
Analisi, Amministrazione, Altro, più "Componenti" per menu, schede, pulsanti, filtri, etichette). Regole:
- **Struttura**: menu laterale su `#f0f7ff`, richiudibile (72px solo icone con nome al passaggio del mouse, 300px aperto; la scelta resta
  nel browser); area di lavoro `#f2f5fa` con margine 12px; ogni pagina in **card bianche** (bordo `#dbe7fa`, raggio 16px). Pagine elenco:
  una card con intestazione, schede, barra e tabella. Pagine di dettaglio e dashboard: intestazione in una card a sé, poi le card dei blocchi.
- **Intestazione**: titolo 20px, sottotitolo 12px `#8496ab` oppure percorso "← Sezione / Nome"; azioni della pagina, campanella, persone
  online (REQ-HUB-004).
- **Schede di filtro** a pillola (selezionata `#dce9ff`/accento, altrimenti `#f1f5fb`), con numero tra parentesi e pallino colorato.
- **Filtri** a tendina alti 32px con raggio 15px; voci delle tendine con raggio 12px ed evidenza `#e2edfc`.
- **Pulsanti**: Primario (accento), Secondario (bianco con bordo), Tenue (`#e2edfc`), Fantasma; Normale 38px (raggio 7px) o Piccolo 28px (raggio 12px).
- **Etichette di stato** maiuscole con bordo e fondo tenue (successo, errore, info, neutro); **tag** piccoli a 6px per priorità, regime, tipo.
- Componenti comuni in `src/frontend/src/components/common/PageHeader.tsx`: `Page`, `PageHeader`, `Panel`, `StatStrip`, `FilterTabs`, `Pill`,
  `Toolbar`, `SearchBox`, `StatusChip`, `Tag`, `EmptyState`.

## Wireframe approvati
| Schermata | Tavola | Stato |
|---|---|---|
| Struttura generale + scheda cliente | https://claude.ai/artifact/WqZHepRjaGTqCirSRnVLEX#artboard-Main | Approvato (D-030) |
| Ricerca globale | https://claude.ai/artifact/WqZHepRjaGTqCirSRnVLEX#artboard-Ricerca | Approvato (D-030) |
| Centro notifiche | https://claude.ai/artifact/WqZHepRjaGTqCirSRnVLEX#artboard-Notifiche | Approvato (D-030) |

## Stato dell'implementazione (frontend)
- **Struttura** (`src/frontend/src/app/AppShell.tsx`, D-089, ridisegnata con D-163): menu laterale richiudibile con logotipo "Business Hub", ricerca, sezioni e utente in basso; pagine in card bianche secondo il Figma (vedi sopra). Ricerca globale e notifiche sono presenti ma non ancora attive (arrivano con i dati dei clienti e con le note).
- **Clienti** (`/clienti`, `/clienti/:id`): elenco letto dalle viste `hub.*` della Piattaforma, più recenti prima, con indicatori, filtri (attivi, disattivati, senza commercialista), ricerca lato server e "Mostra altri clienti"; scheda con anagrafica, commercialista e micro team, profilo fiscale e deleghe. Abbonamento, acquisti e cronologia arrivano dopo D-081. Ogni apertura della scheda e del profilo fiscale è registrata in `AccessLog`.
- **Cronologia della scheda**: nota interna in cima (testo semplice, "Menziona" per scegliere chi riceve la notifica: le persone scelte compaiono come `@Nome`), schede Tutto / Note / Contatti, pulsante "Registra contatto" (motivo, canale, esito, note). Modifica e cancellazione della nota dal menu "⋯" (autore o Super Amministratore).
- **Notifiche**: campanella con il numero di non lette nell'intestazione di ogni pagina; pannello a destra con Tutte / Non lette / Menzioni e "Segna tutte come lette"; un clic apre la voce collegata e la segna come letta. Per ora il numero si aggiorna ogni 30 secondi; il tempo reale (SignalR) e le email (D-072) arrivano dopo.
- **Ricerca globale**: si apre dal campo "Cerca" del menu, con `/` o con Ctrl/⌘ K; risultati raggruppati per tipo (oggi Clienti), frecce ↑ ↓ e Invio per aprire, Esc per chiudere; in fondo l'ora dell'ultimo aggiornamento dell'indice.
- **Amministrazione** (voci del menu: `/amministrazione/personale`, `/team`, `/micro-team`): indicatori calcolati dai dati, filtri e ricerca nell'elenco, tabelle ordinabili, azioni nel menu "⋮" di ogni riga, finestre di modifica con l'errore del server mostrato al loro interno; conferma esplicita per disattivazione, uscita e disattivazione del micro team.
- **Ruoli e permessi** (`/amministrazione/ruoli`): permessi raggruppati (Clienti, Organizzazione) con le descrizioni in italiano; modificabili solo dal Super Amministratore, per gli altri in sola lettura.
- **Registro modifiche** (`/amministrazione/registro`, permesso `audit.read`): elenco dal più recente con schede per tipo; "Dettagli" mostra prima/dopo con i nomi delle persone al posto degli identificativi e, per i permessi, cosa è stato tolto o aggiunto. Sola lettura: nessuno può modificare o cancellare il registro.
- Componenti: shadcn/ui (Radix) con bottoni a 7px e altezza 38px, badge a 5px con le varianti di stato (`success`, `warning`, `danger`, `info`, `muted`, `soft`), icone Remix Icon (D-087).

### Assistenza (Fase 2, primo blocco)
- **Pagina Assistenza** (`/assistenza`, visibile solo se il modulo è attivo): a sinistra le schede Coda / Le mie / Tutte con ricerca, a destra la conversazione. Su telefono si vede una parte alla volta, con la freccia per tornare alla coda.
- Coda: le più vecchie in alto, con il tempo d'attesa del cliente in arancione. Le altre viste: le più recenti in alto.
- Conversazione: intestazione con richiedente, stato, canale, collegamento alla scheda cliente e avviso "identità non verificata" se l'abbinamento è solo per email; azioni Prendi in carico (se già presa da un collega: avviso con "Prendi comunque"), Segna come risolta / Riapri, categoria, assegnatario.
- Messaggi: cliente a sinistra in grigio, risposte a destra in azzurro, note interne a destra in giallo con la scritta "il cliente non la vede". Compositore con schede Rispondi al cliente / Nota interna (menzioni come nella scheda cliente), Ctrl/⌘+Invio per inviare.
- Avvisi: pulsante "Attiva avvisi" per le notifiche del browser; suono e notifica per i messaggi dei clienti in coda o assegnati a me (D-099). Una fascia gialla avvisa se l'aggiornamento in tempo reale è interrotto.
- **Widget del sito** (`/widget.html`, dentro un iframe aperto dal pulsante tondo dello script `widget/embed.js`): modulo con nome, email e consenso privacy prima del primo messaggio (D-095), poi la chat; elenco "Le tue conversazioni"; voto da 1 a 5 con commento quando la conversazione è risolta (D-101). Il visitatore vede solo il nome di battesimo dell'operatore e mai le note interne. In Piattaforma (D-108) nome ed email arrivano già compilati: il cliente vede il saluto con il suo nome, l'email a cui gli risponderemo, il consenso e "Inizia la chat". L'intestazione mostra gli orari configurati.

### Assistenza (Fase 2, secondo blocco)
- **Tempi di risposta** (D-107): in coda il tempo d'attesa lavorativo è grigio, arancione dal 75% dell'obiettivo, rosso su fondo rosa quando è superato; passando sopra si legge obiettivo e tempo trascorso. Nella conversazione la stessa informazione per esteso sotto l'intestazione. La coda si aggiorna da sola ogni minuto.
- **Risposte predefinite** nel compositore: pulsante "Risposte predefinite" → finestra con ricerca; la scelta inserisce il testo con le variabili già sostituite (accodato se c'era già del testo). Se un dato manca: avviso, la variabile resta tra graffe e sotto il testo compare la riga arancione "Nel testo restano …"; inviando così, si chiede conferma ("Invia comunque").
- **Configurazione assistenza** (Amministrazione › Assistenza, anche dal pulsante "Configurazione" della pagina Assistenza), tre schede: Risposte predefinite (tabella, nuova/modifica/elimina con conferma, pulsanti per inserire le variabili), Categorie e tag (categorie con "gestita di solito da", tag disattivabili), Orari e tempi di risposta (giorni con orari, festività, obiettivi SLA, chiusura automatica; modificabile solo dal Super Amministratore, gli altri la vedono in sola lettura).
- **Statistiche** (menu Analisi › Statistiche, con il modulo assistenza attivo): periodo 7, 30, 90 giorni o un anno; in alto conversazioni, aperte adesso, prima risposta nei tempi e voto medio; sotto, barre giornaliere delle nuove conversazioni (valore al passaggio del mouse, tabella per i lettori di schermo), tempi mediani in orario di apertura, prime risposte entro l'obiettivo per tipo, conversazioni per canale e per categoria, distribuzione dei voti. Un solo colore per le barre: ogni grafico ha una sola serie, quindi nessuna legenda.
- **Collegamenti nella conversazione** (D-110): sotto l'intestazione, riga "Collegamenti" con un'etichetta per ogni delega collegata (chi l'ha collegata e quando al passaggio del mouse, ✕ per scollegare con conferma) e "Collega delega" se la conversazione ha un cliente e l'operatore può vedere il profilo fiscale. La finestra elenca le deleghe del cliente, attive prima, con "già collegata" dove serve; avvisa che l'accesso è registrato.

### Assistenza: allegati (D-094, D-111)
- Nel compositore della pagina Assistenza: pulsante **Allega file** (anche più file insieme). Ogni file compare come etichetta: rotellina mentre si carica e si controlla, poi pronto; in rosso se bloccato dall'antivirus, troppo grande o vuoto, con la × per toglierlo. Con un file in rosso il messaggio non parte.
- Nei messaggi i file sono pulsanti di download con nome e dimensione; le immagini verificate hanno una miniatura. Un file bloccato si vede come avviso rosso, senza download.
- Nel widget: graffetta accanto al campo del messaggio, stesse etichette; si può inviare anche solo un file. Il cliente scarica i file con la sessione della chat.

### Assistenza: email (D-113)
- **Configurazione assistenza › Caselle email:** elenco con stato (Attiva, Da autorizzare, Errore, Disattivata, Predefinita), ultima lettura ed eventuale errore in rosso. Menu "⋯" solo per il Super Amministratore: autorizza con Google, rinomina, usa come predefinita, disattiva, scollega (con conferma).
- Sotto ogni risposta del personale, una riga con lo stato dell'email: in invio, inviata, non inviata (in rosso, con il motivo), oppure "arriva anche via email se non la legge in chat entro 2 minuti".
- Intestazione del ticket email: casella da cui è arrivato. Pulsante **Nuovo ticket email** nella pagina Assistenza, visibile solo se c'è una casella attiva e autorizzata.

