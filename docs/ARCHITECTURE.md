# Architettura

> Stato: **AS-IS documentato** (discovery del 2026-12-03). TO-BE: in definizione (D-060).

## 1. As-is: Piattaforma Consulens (`ConsulensNew`)

Fonte: codice e documentazione interna del repo (`CLAUDE.md`, `Consulens/docs/db-schema/*`, `Program.cs`, `Consulens.csproj`).

| Aspetto | Situazione rilevata |
|---|---|
| Applicazione | Monolite **ASP.NET Core MVC + Razor Pages**, `net8.0` (soluzione `Consulens.sln`: web app, `Consulens.FlowPay.Core`, `Consulens.Tests`) |
| Frontend | Razor server-side + **jQuery, Bootstrap, DataTables, ApexCharts, FullCalendar** (librerie vendorizzate in `wwwroot`). Nessun progetto React/npm |
| Accesso dati | **Entity Framework Core 8** (SqlServer), DbContext scaffoldati da DB esistente |
| Database | **SQL Server on-premise**: `Consulens` (217 tabelle), `ConsulensFlowPay` (20), `WCFConsulens` (7). Altri DB sullo stesso server non catalogati: `GestionaleConsulens`, `ConsulensCorrFatt`, `quark_db`, `SOSUtenze`, `Mappa_Reti_fisse`. `DB_IDS` (Cerved) su server 10.0.1.5 |
| Autenticazione | **ASP.NET Core Identity** (`AspNetUsers`) collegata alla tabella applicativa `Utenti` **tramite email**. JWT per alcune API |
| Ruoli | `NORM_USER` (cliente), `CONS_USER` (consulente, opera "per conto di" clienti assegnati via `AssegnazioniConsulente`; `ConsulentePrincipale` vede tutti), `ADM_USER`, `FREE_USER` |
| Job in background | `IHostedService` nativi (sync FlowPay, Fabrick, Stripe, fatture acquisto plugin). Nessun Hangfire/Quartz |
| Logging | NLog (file + DB) |
| Hosting | **Windows Server + IIS**, produzione 10.0.1.20 (SQL Server sulla stessa macchina), test 10.0.1.21 |
| Deploy | Manuale (publish + copia file), registrazione deploy via GitHub Actions; CI su GitHub (`Goodware-Systems/ConsulensNew`) |
| Test | Progetto `Consulens.Tests` con suite per funzionalità |
| AI | SDK Anthropic già in uso (Autofatture IA), configurazioni LLM/Kimi |
| White label | **Istanza separata per brand** (deploy distinto): sezione `Brand` di `appsettings` (oggi `consulens`, `unsic`). Il brand cambia solo loghi e nome; **nessun feature flag per moduli** |

### Integrazioni già presenti nella Piattaforma

| Sistema | Come | Note |
|---|---|---|
| WooCommerce | REST API + webhook (`EcommerceOrdini`, `EcommerceProdotti`, `EcommerceSubscriptions` = copie locali) | Registrazione utenti nasce su WooCommerce (`Utenti.Id_Wordpress`) o da bot |
| ActiveCampaign | `ActiveCampaignService` (REST v3): sync anagrafica + custom field (CF, P.IVA, regime fiscale…) | Tabelle `ActiveCampaign_To_Users`, `ActiveCampaignFields` |
| Tidio | Script embed in `_Layout.cshtml` per ogni `NORM_USER` autenticato | **Non condizionato al brand** (vedi OI-17) |
| Calendly | Prenotazione videocall con consulente, scalando ticket `VCLE` | |
| SDI | Servizio WCF esterno (`sentToSDIService.svc`) + DB `WCFConsulens` | Codice WCF in altro repo |
| Bot AdE | Bot esterni (cassetto fiscale) che scrivono nel DB `Consulens` | Codice in altri repo |
| Stripe, FlowPay, Fabrick, Yousign, Vonage (SMS), Diana, Infodata | Vari servizi | |

### Funzionalità esistenti rilevanti per il Hub

- **Notifiche in piattaforma** (`NotificheUtente`, categorie, preferenze per canale Email/SMS/WhatsApp): scritte da un **processo esterno** non presente nel repo.
- **Vecchio sistema ticket** (`Richieste`, `RisposteRichiesta`, `RequestFilesUploaded`): dati storici, nessuna logica nel codice attuale.
- **Ticket di consulenza** (`NumeroTicketDisponibili`) = crediti per videocall, **non** ticket di assistenza: attenzione all'omonimia.
- Abbonamenti, contatori documenti, wallet: derivati da WooCommerce.

### As-is: Gestionale Consulens (repo `Goodware-Systems/GestionaleConsulens`, branch `master2`)

Discovery del 2026-12-03. Il repo contiene tre progetti:

| Progetto | Tecnologia | Scopo |
|---|---|---|
| `Gestionale Consulens` | **WinForms**, `net8.0-windows`, EF Core 9, WebView2 | Backoffice interno degli operatori |
| `GestionaleUnsicWeb` | **Blazor**, `net10.0`, EF Core 10, ASP.NET Identity | Gestione web per il white label UNSIC: CAF, consulenti, clienti (tabelle `Utenti`, `Studio`, `AssegnazioniConsulente`, `AspNetUsers`) |
| `WidgetServerFirma` | WinForms, `net8.0-windows` | Server di firma |

**Accesso ai dati:** DbContext diretti su `Consulens`, `GestionaleConsulens`, `WCFConsulens`, `ConsulensFlowPay` (server 10.0.1.20). Nessuna API: l'integrazione con la Piattaforma è il database condiviso.

**Funzioni del gestionale desktop (menu principale):**
- Abbonamenti, conteggio documenti, fatturato clienti
- Profilazione cliente: anagrafica, dati fiscali, ATECO, IVA, rivalsa, verifica profilazione, videocall
- **Notifiche**: struttura, messaggi, gestione notifiche, scadenze fiscali, dashboard (è qui che si configurano le notifiche mostrate in Piattaforma)
- Fatture e SDI: attesa esito, scartate, cassetto fiscale, cartacee, estere, autofatture IA
- F24 (ordinari, INPS, ravvedimenti, quietanze, addebiti), liquidazione IVA, prospetti di bilancio
- Deleghe in scadenza, richieste documenti AdE, precompilata Redditi PF
- Credenziali dei servizi (Entratel, Aruba) — valori cifrati
- FlowPay (banche, sync conti), monitoraggio errori bot, utility Profis
- **Flussi di lavorazione / Pratiche**: inserimento, visualizzazione, riassegnazione

**Modello "Flussi di lavorazione" (DB `GestionaleConsulens`)** — è già un embrione di workflow/task interno:

| Tabella | Contenuto |
|---|---|
| `FlussiLavorazione` | Tipo di flusso, prima operazione, giorni di esecuzione, **`IdPipelineAc` / `NomePipelineAc`** (collegamento a pipeline ActiveCampaign) |
| `Operazioni` | Passi del flusso, giorni di esecuzione, **`IdstageAc` / `NomeStageAc`** (stage ActiveCampaign) |
| `Pratiche` | Pratica per cliente: flusso, apertura, chiusura presunta/effettiva, prossima operazione e operatore |
| `StoricoPratiche` | Storico operazioni ed esiti per pratica |
| `Operatori`, `Team`, `Ruoli` | Personale interno, team e ruoli del gestionale |
| `ScadenzeFiscali` | Scadenze per regime, forma giuridica, cassa |

Conseguenze per il Hub:
- Esistono già **operatori, team e ruoli interni** (in `GestionaleConsulens`), distinti dagli utenti della Piattaforma.
- Le **pratiche** sono già legate alle **pipeline ActiveCampaign**: la sostituzione di AC impatta il gestionale.
- Il **white label UNSIC** usa lo stesso schema dati della Piattaforma (`Utenti.IdStudio` → `Studio` = CAF). Da verificare se in un database separato o nello stesso (OI-24).

## 2. Implicazioni per il Business Hub (proposte AI, da decidere)

1. **Stack backend:** ASP.NET Core + EF Core + SQL Server riutilizza le competenze e l'infrastruttura. Attenzione: **.NET 8 è fuori supporto dal 10/11/2026**; il Hub dovrebbe nascere su **.NET 10 (LTS, supporto fino a novembre 2028)** e la Piattaforma andrebbe aggiornata (vedi OI-18).
2. **Frontend:** la Piattaforma è Razor + jQuery. Le funzioni del Hub (inbox realtime, kanban, editor automazioni con React Flow, editor email GrapesJS, tabelle configurabili) richiedono una SPA, quindi **React** (o simili): va verificata la competenza del team (OI-15).
3. **Accesso ai dati della Piattaforma:** oggi tutti i sistemi condividono i database. Il Hub potrebbe leggere direttamente da `Consulens` (veloce ma accoppiato a uno schema non pensato per l'esterno) oppure passare da API/viste dedicate esposte dalla Piattaforma (più pulito). Deciso (D-079): **viste SQL in sola lettura con contratto documentato**, API per le scritture.
4. **Identità del personale:** gli utenti interni del Hub non sono `Utenti` della Piattaforma. Proposta: login con **Google Workspace (OIDC)** e ruoli/permessi gestiti nel Hub.
5. **White label:** l'isolamento è già "per deploy", ma non c'è un interruttore per i moduli: serve un **feature flag di configurazione** (`Modules:Support:Enabled`) applicato a UI, endpoint e token.

## 3. Matrice fonti autorevoli (bozza, da validare)

| Entità | Fonte autorevole oggi | Proposta |
|---|---|---|
| Account cliente / credenziali | Piattaforma (`Utenti` + Identity) | Invariata |
| Ordini, abbonamenti, rinnovi | WooCommerce (copia in Piattaforma) | Invariata; Hub legge |
| Dati fiscali, deleghe, pratiche | Piattaforma / Gestionale / bot | Da chiarire con il codice del Gestionale |
| Commercialista assegnato | `AssegnazioniConsulente` (Piattaforma) + campo AC (a mano) | **Piattaforma (D-016)**; Hub modifica via API Piattaforma; AC aggiornato in automatico fino a dismissione |
| Lead, opportunità, pipeline | ActiveCampaign | Hub (Fase 4) |
| Conversazioni assistenza | Tidio | Hub (Fase 3) |
| Task e progetti interni | ClickUp | Hub (Fase 5) |
| Utenti interni, team, ruoli | Sparsi (Identity Piattaforma, ClickUp, Google) | Hub + Google Workspace |
| Composizione micro team (commercialista + tax analyst) | Non formalizzata | **Hub (D-020)** |
| Micro team del cliente | — | **Derivato**: cliente → commercialista (Piattaforma) → micro team (Hub) |

## 4. To-be (bozza)

| Livello | Scelta | Stato |
|---|---|---|
| Frontend | React + TypeScript (Vite), shadcn/ui, TanStack Query/Table; poi React Flow, FullCalendar, dnd-kit | Confermato per la Fase 1 (D-060); librerie successive da confermare per fase |
| Backend | ASP.NET Core .NET 10 LTS, monolite modulare, EF Core, SignalR, servizio Windows per il background | Confermato (D-060) |
| Database | SQL Server, DB dedicato `ConsulensHub` | Confermato (D-082) |
| Autenticazione personale | Google Workspace (OIDC) | Confermato (D-023) |
| Integrazione Piattaforma | Viste SQL in sola lettura (utente SQL dedicato, solo `SELECT`) + API Piattaforma per le scritture (commercialista, micro team) | Confermato (D-079) |
| Email | Gmail API (1:1, ticket); ActiveCampaign transitorio; poi Brevo | Confermato (D-057, D-058) |
| Hosting | Server Windows/IIS (web) + servizio Windows (background); DB dedicato su SQL Server | Confermato (D-061): test e produzione sul .21, ambienti separati |
