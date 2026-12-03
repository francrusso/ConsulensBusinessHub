# Sviluppo in locale

Guida pratica per avviare e modificare il Business Hub sul proprio computer.

## Requisiti
- **.NET SDK 10** (la versione è fissata in `global.json`).
- **Node.js 24** con npm.
- Per il database: SQL Server raggiungibile (vedi "Database"). Non serve per avviare lo scheletro.

## Struttura del repository

```
ConsulensBusinessHub/
├── CLAUDE.md                  regole per gli agenti AI
├── global.json                versione dell'SDK .NET
├── docs/                      analisi, decisioni, specifiche
├── tools/                     script di supporto (es. prova API Tidio)
└── src/
    ├── backend/
    │   ├── ConsulensHub.slnx
    │   ├── src/ConsulensHub.Api      API web + serve il frontend in produzione (IIS)
    │   ├── src/ConsulensHub.Worker   lavori in background (servizio Windows)
    │   ├── src/ConsulensHub.Core     logica e dati, divisi per modulo
    │   └── tests/ConsulensHub.Tests  test automatici
    └── frontend/                React + TypeScript (Vite), shadcn/ui, TanStack
```

**Monolite modulare** (D-060): un'unica applicazione; ogni modulo ha una cartella in `ConsulensHub.Core/Modules/<Modulo>/`
(per la Fase 1: `Organization`, `Customers`, `Notifications`, `Search`, `Audit`). Un modulo usa gli altri solo tramite
le loro classi pubbliche, mai leggendo direttamente le loro tabelle.

## Avvio

Due terminali.

**1. API** (porta 5216):
```bash
cd src/backend
dotnet run --project src/ConsulensHub.Api --launch-profile http
```
Verifica: http://localhost:5216/health deve rispondere `Healthy`.

**2. Frontend** (porta 5173):
```bash
cd src/frontend
npm install
npm run dev
```
Apri http://localhost:5173: la pagina deve dire "API raggiungibile". In sviluppo Vite inoltra all'API le richieste a
`/api`, `/health` e `/hubs`, quindi frontend e API sembrano lo stesso sito (come in produzione).

**Worker** (facoltativo, terzo terminale):
```bash
cd src/backend
dotnet run --project src/ConsulensHub.Worker
```

## Comandi utili

| Cosa | Comando | Cartella |
|---|---|---|
| Compilare il backend | `dotnet build` | `src/backend` |
| Eseguire i test | `dotnet test` | `src/backend` |
| Compilare il frontend | `npm run build` | `src/frontend` |
| Controllo del codice frontend | `npm run lint` | `src/frontend` |
| Aggiungere un componente shadcn/ui | `npx shadcn@latest add <nome>` | `src/frontend` |
| Pacchetto per il server | `dotnet publish src/ConsulensHub.Api -c Release -o ../../publish/api` | `src/backend` |

La pubblicazione dell'API compila anche il frontend e lo mette in `wwwroot`: sul server c'è **un solo sito IIS** per API e
interfaccia. Per pubblicare solo il backend: `-p:SkipFrontend=true`.

## Configurazione e segreti
- I file `appsettings*.json` nel repository **non contengono segreti** (SECURITY.md §5).
- In locale i segreti si impostano con gli *user secrets* di .NET, salvati fuori dal repository:
  ```bash
  cd src/backend/src/ConsulensHub.Api
  dotnet user-secrets init
  dotnet user-secrets set "ConnectionStrings:Hub" "<stringa di connessione al DB di sviluppo>"
  ```
- Sul server si usano variabili d'ambiente (es. `ConnectionStrings__Hub`).
- Senza la stringa `ConnectionStrings:Hub` l'applicazione parte comunque, ma senza database.

## Database
- `ConsulensHub` (dati del Hub): in sviluppo un'istanza SQL Server di sviluppo (es. container Docker di SQL Server su
  Mac, oppure il DB `ConsulensHub_Test` sul .21 se raggiungibile in VPN). **Mai il database di produzione.**
- Viste `hub.*` della Piattaforma (DATABASE_SCHEMA §A): si leggono dal DB `Consulens` di **test** con l'utente SQL
  dedicato in sola lettura.

## Regole di lavoro
- Prima di scrivere codice di un modulo: requisiti approvati in `docs/DECISIONS.md` (Fase 1: D-080).
- Nuova dipendenza → verificare la licenza e annotarla in `docs/DEPENDENCIES.md`.
- Ogni modifica funzionale con il suo test; `dotnet test` e `npm run build` devono passare prima del commit.
