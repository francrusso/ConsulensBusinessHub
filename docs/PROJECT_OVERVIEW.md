# Consulens Business Hub — Project Overview

> Stato: **ANALISI IN CORSO** — nessun requisito è approvato in via definitiva.
> Ultimo aggiornamento: 2026-12-03

## 1. Visione

Un'unica applicazione web interna a Consulens che diventa il centro dell'organizzazione aziendale,
sostituendo progressivamente **Tidio**, **ActiveCampaign** e **ClickUp**, e integrandosi con
**Google Workspace**, **WordPress/WooCommerce**, il **Gestionale Consulens** e la **Piattaforma Consulens**.

Il valore principale non è "tre software in uno", ma un **modello dati, utenti, permessi, eventi,
notifiche e automazioni condivisi** fra tutti i moduli.

## 2. Perimetro

| Sistema | Destino | Note |
|---|---|---|
| Tidio | Da sostituire | Live chat + ticketing |
| ActiveCampaign | Da sostituire | CRM, automazioni, email marketing |
| ClickUp | Da sostituire progressivamente | Task, progetti, comunicazione interna |
| Google Workspace | Resta | Email, documenti, collaborazione |
| WordPress / WooCommerce | Resta | Sito, vendita servizi, ordini |
| Gestionale Consulens | Resta | Operatività fiscale/contabile (parte solo desktop Windows) |
| Piattaforma Consulens | Resta | App clienti, anche white label; ospiterà il widget assistenza |

## 3. Moduli (provvisori)

1. CRM e gestione commerciale
2. Customer Management (scheda cliente 360°)
3. Customer Care (live chat + ticketing)
4. Assistenza integrata nella Piattaforma Consulens
5. Task Management
6. Project Management
7. Comunicazione interna
8. Automation Engine
9. Email Marketing
10. Integrazione Google Workspace
11. Analytics e Reporting
12. Amministrazione
13. Fondamenta trasversali: identità, permessi, eventi, notifiche, ricerca, allegati, audit, job in background, integrazioni

## 4. Vincoli dichiarati

- Architettura modulare, niente microservizi non necessari.
- Riutilizzo stack .NET esistente da verificare.
- Il modulo assistenza deve essere disattivabile (UI + backend) per i tenant white label.
- Il Business Hub è uno strumento **solo interno** Consulens.
- Migrazione progressiva senza interruzione dell'operatività.
- Sicurezza e GDPR prioritari (dati fiscali, finanziari, personali).

## 5. Documentazione di progetto

| File | Scopo |
|---|---|
| `CLAUDE.md` (root) | Istruzioni permanenti per gli agenti AI |
| `docs/PROJECT_OVERVIEW.md` | Questo documento |
| `docs/DECISIONS.md` | Registro decisioni (fonte unica di ciò che è confermato) |
| `docs/REQUIREMENTS.md` | Requisiti per modulo, con criteri di accettazione |
| `docs/FEATURE_MATRIX.md` | Funzionalità AC/Tidio/ClickUp → mantieni/elimina/modifica/migliora |
| `docs/ARCHITECTURE.md` | Architettura e fonti autorevoli dei dati |
| `docs/DATABASE_SCHEMA.md` | Modello dati |
| `docs/API_SPECIFICATION.md` | API del Hub |
| `docs/INTEGRATIONS.md` | Integrazioni con sistemi esterni e interni |
| `docs/AUTOMATION_ENGINE.md` | Motore di automazioni |
| `docs/UI_UX_GUIDELINES.md` | Design system e linee guida UI |
| `docs/SECURITY.md` | Sicurezza, GDPR, DR |
| `docs/MIGRATION_PLAN.md` | Piano di migrazione e rollback |
| `docs/TEST_PLAN.md` | Strategia di test |
| `docs/ROADMAP.md` | Fasi e ordine dell'analisi |
| `docs/BACKLOG.md` | Backlog funzionalità |
| `docs/OPEN_ISSUES.md` | Criticità e contraddizioni rilevate nel brief |
