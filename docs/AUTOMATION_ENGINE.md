# Automation Engine

> Stato: IN COMPILAZIONE.

## Tecnologia (D-070)
- Motore di esecuzione: **Elsa Workflows 3** (licenza MIT, verificata 2026-12-03), eseguito nel servizio Windows in background (D-061).
- Editor: **React Flow** nel frontend del Hub, con blocchi specifici Consulens; salva definizioni Elsa. Elsa Studio non esposto agli utenti.
- Solo componenti gratuiti MIT.

## Requisiti dal brief (§6.9) da dettagliare
Trigger, condizioni, azioni, attese, attesa evento, ramificazioni, interruzione, gestione errori e tentativi, versionamento, storico esecuzioni, modalità test, prevenzione duplicati e loop.

## Automazioni da migrare da ActiveCampaign
Vedi `AC_AUTOMATIONS_MIGRATION.md` (criterio D-055).

## Vincoli
- Email inviate tramite ActiveCampaign fino alla Fase 6, poi Brevo (D-057, D-058).
- Conferma esplicita per azioni massive (D-025).
