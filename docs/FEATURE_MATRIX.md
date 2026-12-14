# Feature Matrix

> Funzionalità dei software di riferimento → decisione per il Business Hub.
> Legenda: **Mantieni** · **Migliora** · **Modifica** · **Elimina** · **Futuro** · **?** (da decidere)
> Le decisioni rimandano a `DECISIONS.md`.

## Tidio → Customer Care

| Funzionalità Tidio | Usata oggi | Decisione | Note | Rif. |
|---|---|---|---|---|
| Live chat in Piattaforma | Sì | **Migliora** | Cliente riconosciuto automaticamente, niente email richiesta fuori orario | D-031, D-035 |
| Live chat sito pubblico | Sì | **Migliora** | Raccolta email + consenso, contatto creato come lead | D-031, D-035 |
| Ticket email (indirizzo Tidio) | Sì | **Modifica** | Sostituito da caselle Workspace collegate al Hub | D-031, D-100 |
| Email `assistenza@` inoltrata | Sì | **Modifica** | Lettura diretta via Gmail API invece dell'inoltro | D-031 |
| Assegnazione conversazione a operatore | Sì | **Migliora** | Assegnazione al micro team; nessun vincolo di competenza | D-020, D-038 |
| Note interne | Sì | **Migliora** | Con menzioni e notifiche; sostituiscono le discussioni in ClickUp | D-034 |
| Risposte predefinite | Sì | **Mantieni** | Con variabili del cliente (nome, abbonamento…) | D-039 |
| Tag sulle conversazioni | Sì | **Mantieni** | Insieme alle categorie configurabili | D-037, D-039 |
| Orari e messaggio fuori orario | Sì | **Migliora** | Festività configurabili, SLA in ore lavorative | D-035 |
| Allegati in chat e ticket | Da verificare | **Mantieni** | Qualsiasi tipo, max 25 MB, antivirus, download registrato | D-094 |
| Stati e chiusura | Da verificare | **Migliora** | Risolto → chiusura automatica dopo 7 giorni; coda condivisa | D-092, D-096 |
| Chatbot / Flows | No | **Elimina** | | D-039 |
| Assistente AI (Lyro) | No | **Futuro** | Richiede analisi privacy (OI-13); con knowledge base | D-039 |
| Valutazione dell'assistenza | No | **Migliora** (nuova) | Facoltativa, da 1 a 5, quando risolta | D-039, D-101 |
| Statistiche | No | **Migliora** (nuova) | Basate sugli SLA di D-036 | D-039 |

## ActiveCampaign → CRM, automazioni, email

| Funzionalità | Usata oggi | Decisione | Note | Rif. |
|---|---|---|---|---|
| Pipeline "SERVIZI PLUS" come gestione erogazione | Sì | **Modifica** | Diventa oggetto "Pratica", separato dalle opportunità | D-010–D-014 |
| Campo personalizzato "commercialista" | Sì | **Elimina** | Fonte unica = Piattaforma | D-016 |
| Note su contatto/offerta | Sì | **Migliora** | Cronologia unificata nella scheda cliente | D-026 |

_(da completare durante l'analisi del CRM)_

## ClickUp → Task e progetti

| Funzionalità | Usata oggi | Decisione | Note | Rif. |
|---|---|---|---|---|
| Task per discutere un caso di assistenza | Sì | **Elimina** | Sostituito da note e menzioni nel ticket | D-034 |
| Spazi per team, cartelle per micro team, spazi condivisi | Sì | **Migliora** | Cartelle micro team generate dall'organizzazione | D-046 |
| Viste elenco, kanban, calendario, tabella, Gantt | Sì | **Mantieni** | Gantt in rilascio successivo | D-045 |
| Stati personalizzati, sotto-attività, checklist, campi personalizzati | Sì | **Mantieni** | | D-045 |
| Cliente nel titolo/descrizione | Sì | **Migliora** | Campo cliente strutturato + attività nella scheda cliente | D-047 |
| Ricorrenze | Disponibile, non usata per attività | **Mantieni** (bassa priorità) | | D-048 |
| Dipendenze, tracciamento tempo, obiettivi, dashboard | Sì | **Mantieni** | Rilascio successivo | D-045 |
| Commenti, menzioni, chat | Sì | **Mantieni** | | D-045 |
| Modelli, automazioni | Sì | **Mantieni** | Automazioni nel motore unico del Hub | D-045 |
| Creazione massiva da modello | No | **Escluso** | | D-049 |
