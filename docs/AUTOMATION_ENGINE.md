# Automation Engine

> Stato: IN ANALISI. Requisiti in bozza: `REQUIREMENTS.md` sezione AUT (REQ-AUT-001…014); decisioni D-125…D-129.

## Tecnologia (D-070)
- Motore di esecuzione: **Elsa Workflows 3** (licenza MIT, verificata 2026-12-03), eseguito nel servizio Windows in background (D-061).
- Editor: **React Flow** nel frontend del Hub, con blocchi specifici Consulens; salva definizioni Elsa. Elsa Studio non esposto agli utenti.
- Solo componenti gratuiti MIT.

## Requisiti dal brief (§6.9) da dettagliare
Trigger, condizioni, azioni, attese, attesa evento, ramificazioni, interruzione, gestione errori e tentativi, versionamento, storico esecuzioni, modalità test, prevenzione duplicati e loop.

## Automazioni da migrare da ActiveCampaign
Vedi `AC_AUTOMATIONS_MIGRATION.md` (criterio D-055).

## Vincoli
- Email automatiche scritte e inviate in ActiveCampaign, comandate dal Hub (D-125); Brevo solo per gli invii massivi del Hub (D-058).
- Conferma esplicita per azioni massive (D-025).
