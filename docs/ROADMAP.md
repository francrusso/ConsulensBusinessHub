# Roadmap

> Stato: PROPOSTA AI — da approvare.

## A. Ordine dell'analisi funzionale (proposto)

| # | Area | Perché in questo ordine | Output |
|---|---|---|---|
| 0 | **Discovery tecnica** (stack, codice, DB, hosting, team, integrazioni esistenti) | Senza questa ogni scelta architetturale è un'ipotesi | ARCHITECTURE (as-is), INTEGRATIONS (as-is) |
| 1 | **Utenti, ruoli, team, organigramma** | Base di permessi, assegnazioni, code, carichi di lavoro | REQUIREMENTS §Amministrazione |
| 2 | **Modello dati del cliente e fonti autorevoli** | Tutti i moduli dipendono da Contact/Customer/Subscription | ARCHITECTURE §Fonti autorevoli, DATABASE_SCHEMA |
| 3 | **Scheda cliente 360° (Fase 1)** | Primo valore rilasciabile, in sola lettura | REQUIREMENTS, wireframe |
| 4 | **Customer Care + assistenza in Piattaforma + white label** | Sostituzione più autonoma e a minor rischio | REQUIREMENTS, FEATURE_MATRIX (Tidio) |
| 5 | **Task Management (core)** | Serve a ticket → task e come azione delle automazioni | FEATURE_MATRIX (ClickUp) |
| 6 | **CRM e pipeline** | | FEATURE_MATRIX (ActiveCampaign) |
| 7 | **Automation Engine** | Dipende da eventi di tutti i moduli precedenti | AUTOMATION_ENGINE |
| 8 | **Email (Workspace + marketing)** | Modulo più rischioso: deliverability e consensi | INTEGRATIONS, SECURITY |
| 9 | **Project Management e comunicazione interna** | Solo ciò che è realmente usato | FEATURE_MATRIX |
| 10 | **Analytics e Reporting** | Si definisce meglio quando i dati sono noti | REQUIREMENTS |
| 11 | **Sicurezza, DR, test, migrazione** (trasversale, consolidato a fine analisi) | | SECURITY, TEST_PLAN, MIGRATION_PLAN |

Per ogni modulo: funzionalità di riferimento → uso attuale → problemi → soluzioni con pro/contro →
scelta → casi limite → decisioni → criteri di accettazione.

## B. Fasi di rilascio (CONFERMATO, D-063)

| Fase | Contenuto | Dismissione |
|---|---|---|
| 1 | Fondamenta (Google login, organizzazione/micro team, audit, integrazioni in lettura) + Scheda cliente | — |
| 2 | Customer Care (chat Piattaforma e sito, ticket, email `assistenza@`) | Tidio |
| 3 | Pratiche (tipi configurabili) e attività operative | Pipeline di erogazione AC |
| 4 | CRM vendita + attivazione cliente, Automation Engine (email via AC) | AC solo come invio email |
| 5 | Project management e funzionalità ClickUp complete | ClickUp |
| 6 | Modulo email con Brevo | ActiveCampaign |
