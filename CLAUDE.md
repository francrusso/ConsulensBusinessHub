# CLAUDE.md — Consulens Business Hub

## Stato del progetto
**Fase di analisi.** Non scrivere codice applicativo finché `docs/DECISIONS.md` non riporta
l'approvazione dei requisiti del modulo interessato.
Fase 1 (ORG, CLI, HUB): requisiti (D-080), modello dati (D-082), API (D-083) e sicurezza (D-084) approvati: sviluppo della Fase 1 sbloccato.
Fase 2 (SUP, Customer Care): requisiti (D-103), modello dati (D-104), API (D-105) e sicurezza (D-106) approvati: sviluppo della Fase 2 sbloccato.
Fase 3 (PRA, ATT): requisiti (D-117), modello dati, API e sicurezza (D-118) approvati: sviluppo della Fase 3 sbloccato.
Versione base delle Fasi 4–6 (CRM, ATV, PRJ, EML): requisiti (D-122), modello dati, API e sicurezza (D-123) approvati: sviluppo sbloccato.
Allineamento AC e ClickUp: requisiti (D-160), modello dati, API e sicurezza (D-161) approvati: sviluppo sbloccato.
Automazioni (Fase 4 completa): requisiti (D-130), modello dati, API e sicurezza (D-131) approvati: sviluppo sbloccato.
Progetti completi, primo rilascio (Fase 5): requisiti (D-139), modello dati, API e sicurezza (D-140) approvati: sviluppo sbloccato.
Progetti completi, secondo rilascio (Fase 5): requisiti (D-144), modello dati, API e sicurezza (D-145) approvati: sviluppo sbloccato.
Progetti completi, terzo rilascio (Fase 5): requisiti (D-152), modello dati, API e sicurezza (D-153) approvati: sviluppo sbloccato.
Prima della produzione della Fase 1: testo della politica di conservazione (D-069) e prova di ripristino.

## Documenti da leggere prima di lavorare
1. `docs/PROJECT_OVERVIEW.md` — visione e perimetro
2. `docs/DECISIONS.md` — cosa è deciso (non richiedere di nuovo ciò che è CONFERMATO)
3. `docs/OPEN_ISSUES.md` — criticità aperte
4. `docs/ROADMAP.md` — ordine di analisi e fasi
5. Il documento specifico del modulo su cui si lavora
6. `docs/DEVELOPMENT.md` — struttura del codice, avvio, comandi; `docs/DEPENDENCIES.md` — licenze

## Regole permanenti
- Distinguere sempre: requisiti confermati, proposte AI, decisioni da prendere, funzionalità escluse, funzionalità future.
- Una domanda principale alla volta all'utente; non dare per scontate regole aziendali.
- Ogni decisione presa va registrata in `docs/DECISIONS.md` e riflessa nei documenti interessati nello stesso intervento.
- Preferire librerie mature e con licenza compatibile; verificare e annotare la licenza di ogni dipendenza.
- Niente microservizi né astrazioni non richieste; monolite modulare salvo decisione contraria.
- Sicurezza e affidabilità non si sacrificano per la velocità: idempotenza, audit log, gestione concorrenza, nessun segreto nel codice.
- Il modulo assistenza deve essere disattivabile sia in UI sia lato autorizzazioni backend (white label).
- Nessun dato di tenant white label entra nel Business Hub (proposta, vedi OI-06).
- Documentazione funzionale in italiano; codice e identificatori in inglese (D-007).

## Stack
Vedi `docs/ARCHITECTURE.md` §4 (to-be). Confermati: React (D-060), Google Workspace (D-023), IIS sul .21 (D-061), Elsa Workflows (D-070). Fase 1: .NET 10 LTS (ASP.NET Core, EF Core, SignalR, servizio Windows) + Vite/React/TypeScript, shadcn/ui, TanStack Query/Table (D-060). Altre librerie: confermarle alla fase che le usa, verificando la licenza.
