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
