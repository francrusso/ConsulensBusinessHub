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

## Wireframe approvati
| Schermata | Tavola | Stato |
|---|---|---|
| Struttura generale + scheda cliente | https://claude.ai/artifact/WqZHepRjaGTqCirSRnVLEX#artboard-Main | Approvato (D-030) |
| Ricerca globale | https://claude.ai/artifact/WqZHepRjaGTqCirSRnVLEX#artboard-Ricerca | Approvato (D-030) |
| Centro notifiche | https://claude.ai/artifact/WqZHepRjaGTqCirSRnVLEX#artboard-Notifiche | Approvato (D-030) |

## Stato dell'implementazione (frontend)
- **Struttura** (`src/frontend/src/app/AppShell.tsx`, D-089): menu laterale su `#f0f7ff` con logotipo, ricerca, sezioni richiudibili e utente in basso; pagine bianche composte da intestazione (titolo + numero), indicatori, schede di filtro, barra con ricerca e azione principale, tabella a tutta larghezza (`src/frontend/src/components/common/PageHeader.tsx`). Ricerca globale e notifiche sono presenti ma non ancora attive (arrivano con i dati dei clienti e con le note).
- **Clienti** (`/clienti`, `/clienti/:id`): elenco letto dalle viste `hub.*` della Piattaforma, più recenti prima, con indicatori, filtri (attivi, disattivati, senza commercialista), ricerca lato server e "Mostra altri clienti"; scheda con anagrafica, commercialista e micro team, profilo fiscale e deleghe. Abbonamento, acquisti e cronologia arrivano dopo D-081. Ogni apertura della scheda e del profilo fiscale è registrata in `AccessLog`.
- **Cronologia della scheda**: nota interna in cima (testo semplice, "Menziona" per scegliere chi riceve la notifica: le persone scelte compaiono come `@Nome`), schede Tutto / Note / Contatti, pulsante "Registra contatto" (motivo, canale, esito, note). Modifica e cancellazione della nota dal menu "⋯" (autore o Super Amministratore).
- **Notifiche**: campanella con il numero di non lette nell'intestazione di ogni pagina; pannello a destra con Tutte / Non lette / Menzioni e "Segna tutte come lette"; un clic apre la voce collegata e la segna come letta. Per ora il numero si aggiorna ogni 30 secondi; il tempo reale (SignalR) e le email (D-072) arrivano dopo.
- **Ricerca globale**: si apre dal campo "Cerca" del menu, con `/` o con Ctrl/⌘ K; risultati raggruppati per tipo (oggi Clienti), frecce ↑ ↓ e Invio per aprire, Esc per chiudere; in fondo l'ora dell'ultimo aggiornamento dell'indice.
- **Amministrazione** (voci del menu: `/amministrazione/personale`, `/team`, `/micro-team`): indicatori calcolati dai dati, filtri e ricerca nell'elenco, tabelle ordinabili, azioni nel menu "⋮" di ogni riga, finestre di modifica con l'errore del server mostrato al loro interno; conferma esplicita per disattivazione, uscita e disattivazione del micro team.
- **Ruoli e permessi** (`/amministrazione/ruoli`): permessi raggruppati (Clienti, Organizzazione) con le descrizioni in italiano; modificabili solo dal Super Amministratore, per gli altri in sola lettura.
- **Registro modifiche** (`/amministrazione/registro`, permesso `audit.read`): elenco dal più recente con schede per tipo; "Dettagli" mostra prima/dopo con i nomi delle persone al posto degli identificativi e, per i permessi, cosa è stato tolto o aggiunto. Sola lettura: nessuno può modificare o cancellare il registro.
- Componenti: shadcn/ui (Radix) con bottoni a 7px e altezza 38px, badge a 5px con le varianti di stato (`success`, `warning`, `danger`, `info`, `muted`, `soft`), icone Remix Icon (D-087).
