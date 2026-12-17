# Sviluppo in locale

Guida pratica per avviare e modificare il Business Hub sul proprio computer. Per installarlo sul server .21 vedi [DEPLOYMENT.md](DEPLOYMENT.md).

## Requisiti
- **.NET SDK 10** (la versione è fissata in `global.json`).
- **Node.js 24** con npm.
- **Sul server (.21)**: ASP.NET Core Runtime / Hosting Bundle **10.0.16 o successivo**. Le 10.0.0–10.0.15 hanno una vulnerabilità di negazione del servizio (CVE-2026-128145): l'aggiornamento del pacchetto nel progetto non basta, va aggiornato anche il runtime installato.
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
Apri http://localhost:5173: senza sessione compare la pagina di accesso; dopo l'accesso, la struttura del Hub con il menu
laterale. In sviluppo Vite inoltra all'API le richieste a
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
- Senza la stringa `ConnectionStrings:Hub` l'applicazione parte comunque (controllo di salute, pagine), ma nessuno può accedere.
- I clienti si leggono dalle viste `hub.*` della Piattaforma (`db/platform/hub-views.sql`, da far eseguire al DBA
  sul DB `Consulens` di test): `dotnet user-secrets set "ConnectionStrings:Platform" "<stringa con l'utente SQL di sola lettura>"`.
  Senza questa stringa le pagine dei clienti rispondono "dati dei clienti non ancora collegati" (503).
- Il **Worker** (`src/ConsulensHub.Worker`) aggiorna l'indice della ricerca globale ogni 5 minuti: ha bisogno delle stesse
  stringhe `ConnectionStrings:Hub` e `ConnectionStrings:Platform` (user-secrets del progetto Worker in sviluppo, variabili
  d'ambiente sul server). Senza, la ricerca risponde ma non trova nulla.
- **Consegna alla Piattaforma** (Worker): resta spenta, e le modifiche ai micro team aspettano in coda, finché non sono
  impostati `PlatformApi:BaseUrl` (indirizzo `https` interno della Piattaforma) e `PlatformApi:ApiKey` (segreto: user-secrets
  in sviluppo, variabile d'ambiente `PlatformApi__ApiKey` sul server, mai nel repository).
- **Collegamenti rapidi** della scheda: modelli di indirizzo nella sezione `CustomerLinks` di `appsettings.json` dell'API
  (`{customerId}`, `{wordPressId}`, `{email}`, `{taxCode}`, `{vatNumber}`); per l'ambiente di test si sovrascrivono con le
  variabili d'ambiente (es. `CustomerLinks__PlatformCustomer`).

## Accesso con Google Workspace (D-023)

Il login usa OpenID Connect con Google. Serve un **client OAuth** creato da un amministratore di Google Workspace
nella [Google Cloud Console](https://console.cloud.google.com/):

1. Crea (o scegli) un progetto Google Cloud dell'organizzazione.
2. **Google Auth Platform › Branding / Audience**: tipo di utenti **Interno** (solo account del dominio aziendale).
3. **Clients › Create client** › tipo **Web application**, nome "Consulens Business Hub".
4. **Authorized redirect URIs**:
   - sviluppo: `http://localhost:5173/signin-google`
   - test: `https://<indirizzo del Hub di test>/signin-google`
   - produzione: `https://<indirizzo del Hub>/signin-google`
5. Annota **Client ID** e **Client secret**: il secret **non va mai** in chat, email o nel repository.

Configurazione in locale (user secrets, fuori dal repository):
```bash
cd src/backend/src/ConsulensHub.Api
dotnet user-secrets init
dotnet user-secrets set "Authentication:Google:ClientId" "<client id>"
dotnet user-secrets set "Authentication:Google:ClientSecret" "<client secret>"
dotnet user-secrets set "StaffAccess:AllowedDomains:0" "<dominio Google Workspace aziendale>"
dotnet user-secrets set "StaffAccess:BootstrapSuperAdminEmail" "<email del primo Super Amministratore>"
```
Sul server le stesse chiavi diventano variabili d'ambiente con `__` (es. `Authentication__Google__ClientSecret`).

Regole applicate (SECURITY.md §2, testate in `ConsulensHub.Tests`):
- entra solo chi ha un account del dominio aziendale (claim `hd` di Google), email verificata, ed è **abilitato** nel
  Hub (`StaffUsers`, attivo);
- il primo Super Amministratore viene creato al suo primo accesso da `BootstrapSuperAdminEmail`, **solo finché non
  esiste nessun Super Amministratore**;
- sessione in cookie `HttpOnly`, `SameSite=Strict`, 60 minuti di inattività, massimo 8 ore; un utente disattivato
  perde l'accesso entro un minuto;
- senza `Authentication:Google:*` il pulsante di accesso risponde "non configurato"; senza `ConnectionStrings:Hub`
  nessuno può accedere.

## Database
- `ConsulensHub` (dati del Hub): in sviluppo un'istanza SQL Server di sviluppo (es. container Docker di SQL Server su
  Mac, oppure il DB `ConsulensHub_Test` sul .21 se raggiungibile in VPN). **Mai il database di produzione.**
- Viste `hub.*` della Piattaforma (DATABASE_SCHEMA §A): si leggono dal DB `Consulens` di **test** con l'utente SQL
  dedicato in sola lettura.

### Migrazioni
Lo strumento `dotnet-ef` è nel manifesto degli strumenti del repository (`dotnet tool restore` la prima volta).
```bash
cd src/backend
dotnet ef migrations add <Nome> --context HubDbContext --project src/ConsulensHub.Core --startup-project src/ConsulensHub.Core --output-dir Persistence/Migrations
dotnet ef migrations script --idempotent --context HubDbContext --project src/ConsulensHub.Core --startup-project src/ConsulensHub.Core -o ../../publish/migrations.sql
```
Lo script SQL idempotente si esegue sul database con l'utente dedicato alle migrazioni (SECURITY.md §5), mai con
l'utente dell'applicazione. La prima migrazione è `InitialOrganization` (personale, team, micro team, audit, coda verso
la Piattaforma, chiavi di idempotenza).

Permessi dell'utente SQL dell'applicazione (SECURITY.md §4–5), da eseguire una volta per database:
```sql
ALTER ROLE db_datareader ADD MEMBER [<utente applicazione>];
ALTER ROLE db_datawriter ADD MEMBER [<utente applicazione>];
DENY UPDATE, DELETE ON dbo.AuditLog TO [<utente applicazione>];   -- audit in sola aggiunta
DENY UPDATE, DELETE ON dbo.AccessLog TO [<utente applicazione>];  -- registro accessi in sola aggiunta
```

## Organizzazione (API)
Personale, team e micro team sono sotto `/api/v1/staff`, `/teams`, `/micro-teams`, audit in `/api/v1/audit`
(API_SPECIFICATION §1). Ogni modifica scrive la voce di audit nella stessa transazione; le modifiche ai micro team mettono in
coda (`PlatformSyncOutbox`) il messaggio per la Piattaforma, inviato dal Worker (da sviluppare). Le modifiche richiedono
`If-Match` con la versione letta e l'intestazione anti-CSRF; le creazioni accettano `Idempotency-Key`.

## Assistenza (Fase 2)
- Il modulo è spento di default: si accende con `Modules:Support:Enabled = true` (API e Worker). Spento, le sue API e i canali in tempo reale rispondono 404 e il menu non mostra "Assistenza".
- Origini dei siti che possono incorporare il widget: `Modules:Support:WidgetAllowedOrigins` (es. `https://consulens.online`); servono anche a `frame-ancestors`.
- Inserimento nel sito WordPress (nel footer, una sola volta):
  ```html
  <script src="https://<indirizzo del Hub>/widget/embed.js" data-privacy-url="https://consulens.online/privacy-policy/" async></script>
  ```
- Inserimento nella Piattaforma, provvisorio finché non c'è il token firmato (D-108): in `Views/Shared/_Layout.cshtml` al posto dello script Tidio, sempre solo per i clienti collegati. Aggiungere `https://app2.consulens.online` a `WidgetAllowedOrigins`.
  ```cshtml
  @* Chat di assistenza Consulens (Business Hub, D-108) *@
  @if (SignInManager.IsSignedIn(User) && User.IsInRole("NORM_USER"))
  {
      <script src="https://<indirizzo del Hub>/widget/embed.js"
              data-privacy-url="https://consulens.online/privacy-policy/"
              data-name="@($"{userModel.Nome} {userModel.Cognome}".Trim())"
              data-email="@User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value"
              async></script>
  }
  ```
- Il frontend ha due pagine: `index.html` (Hub) e `widget.html` (widget); `npm run build` le produce entrambe.
- Caselle email (D-097, D-100, D-113):
  - Client Google: quello dell'accesso (`Authentication:Google`) o uno dedicato in `Modules:Support:Email:ClientId`/`ClientSecret` (segreti, mai nel repository). Nella console Google aggiungere l'indirizzo di ritorno `https://<indirizzo del Hub>/api/v1/support/mailboxes/callback` (o impostarlo in `Modules:Support:Email:RedirectUri`) e abilitare la Gmail API; schermata di consenso di tipo **Interno**.
  - `DataProtection:KeysPath`: cartella delle chiavi condivisa da API e Worker (es. `D:\ConsulensHub\chiavi`), leggibile solo dalle loro due identità.
  - Collegamenti nelle email delle chat non lette: `Modules:Support:Email:PlatformChatUrl` e `WebsiteChatUrl`.
  - Poi da **Amministrazione › Assistenza › Caselle email**: "Collega casella", quindi "Autorizza con Google" accedendo con l'account della casella.
- Allegati (D-094, D-111): cartella in `Modules:Support:AttachmentsPath`, fuori dal sito (es. `D:\ConsulensHub\allegati`), leggibile e scrivibile solo dalle identità dei servizi API e Worker; se vuota si usa una cartella nei dati locali dell'utente. Controllo con Microsoft Defender (`Modules:Support:Antivirus = Defender`, predefinito; `MpCmdRunPath` per un percorso diverso). Su un Mac o un computer senza Defender, solo in sviluppo: `Modules:Support:Antivirus = None` (fuori dallo sviluppo l'API non parte). Su IIS il limite di `maxAllowedContentLength` deve restare almeno 30 MB (il valore predefinito).
- Il Worker, con il modulo acceso, legge le caselle ogni minuto e invia la coda delle email ogni 10 secondi; chiude le conversazioni risolte e cancella gli allegati mai inviati da più di 24 ore (ogni 5 minuti) e controlla ogni minuto i tempi di risposta superati, notificando Supporto o micro team (D-107).
- Storico Tidio (D-112): comando del Worker, eseguito a mano, che non avvia i lavori in background.
  ```bash
  cd src/backend
  dotnet run --project src/ConsulensHub.Worker -- tidio-import chats <cartella dei CSV> --dry-run
  dotnet run --project src/ConsulensHub.Worker -- tidio-import email <casella> --before <aaaa-mm-gg> --dry-run
  ```
  Configurazione in `Modules:Support:TidioImport` (`AutomaticSenders`, `FileHosts`, `AgentEmailDomains`, `SessionGapHours`). Procedura completa in `MIGRATION_PLAN.md`. Lo script `tools/tidio_export.py` esporta i CSV dal pannello Tidio (Playwright per Python).
- Orari, festività, chiusura automatica e obiettivi SLA si cambiano dalla pagina **Amministrazione › Assistenza** (Super Amministratore) e sono salvati in `AppSettings`, `BusinessHours`, `Holidays`; `Modules:Support:AutoCloseDays` della configurazione vale solo finché il Super Amministratore non salva un valore.

### Vendite (CRM, versione base delle Fasi 4–6)
- Commerciali del turno (D-064): pagina **Amministrazione › Commerciali** (Super Amministratore). Senza commerciali i nuovi lead restano senza assegnazione.
- Inattività (D-066): avviso dopo 30 giorni, chiusura come persa dopo 90; valori in `AppSettings` (`Crm:Inactivity:WarnDays`, `Crm:Inactivity:CloseDays`). Il Worker controlla ogni ora, collega i contatti al cliente con la stessa email e cancella gli invii del modulo più vecchi di 90 giorni.
- Modulo pubblico del sito (`POST /api/public/v1/leads`): si accende impostando `Modules:Crm:IpHashSalt` (segreto lungo e casuale, mai nel repository) e `Modules:Crm:LeadFormAllowedOrigins` (es. `https://www.consulens.it`). Come il widget, è l'unica parte del Hub da esporre su Internet oltre a `/api/support/v1/widget` (D-002).
- Migrazione da ActiveCampaign (D-124): i contatti dall'export CSV del sito AC; il resto con `tools/ac_export.py` (solo libreria standard di Python, sola lettura). Si lancia sul proprio computer con la chiave in variabili d'ambiente, mai nel repository:
  ```bash
  export AC_API_URL="https://<account>.api-us1.com"
  export AC_API_TOKEN="<chiave da Impostazioni › Sviluppatore>"
  python3 tools/ac_export.py ~/ac-export --check
  python3 tools/ac_export.py ~/ac-export
  unset AC_API_TOKEN
  ```
  Scrive un file JSON Lines per risorsa (utenti, pipeline, fasi, offerte di ogni stato, campi delle offerte, note, liste, iscrizioni); se si interrompe, rilanciandolo salta i file già completi. La cartella resta fuori dal repository e si cancella dopo l'import.
- Import nel Hub (sul server, con la configurazione del Worker; prima la prova):
  ```bash
  ConsulensHub.Worker ac-import <cartella di ac_export.py> <ContattiAC.csv> --dry-run
  ConsulensHub.Worker ac-import <cartella di ac_export.py> <ContattiAC.csv>
  ```
  Regole in D-124. Rilanciandolo aggiunge solo ciò che manca e apre le attivazioni dei clienti trovati nel frattempo. Configurazione `Modules:Crm:AcImport`: `AccountTimeZone` (fuso delle date del CSV, `America/Chicago`), `ConsentColumns` (colonne del CSV che valgono come consenso marketing: **vuoto** finché il titolare del trattamento non decide), `StaleDays` (90). I disiscritti dalle liste AC non ricevono email di marketing.

### Migrazione da ClickUp (Fase 5 completa)
- Esportazione (D-134) con `tools/clickup_export.py` (solo libreria standard di Python, sola lettura). Si lancia sul proprio computer con il token personale di ClickUp in una variabile d'ambiente, mai nel repository. Il token vede solo ciò che vede il suo utente: usare un account membro di tutti gli spazi.
  ```bash
  export CLICKUP_API_TOKEN="<token da ClickUp › Impostazioni › App>"
  python3 tools/clickup_export.py ~/clickup-export --check
  python3 tools/clickup_export.py ~/clickup-export
  unset CLICKUP_API_TOKEN
  ```
  Scrive un file JSON Lines per risorsa: workspace, membri, spazi, cartelle, liste, campi personalizzati, attività e sotto-attività (anche chiuse e archiviate), commenti con risposte, dati degli allegati (non i file), tempo registrato, obiettivi. La chat di ClickUp non è esportata. Se si interrompe, rilanciandolo salta i file già completi e riprende commenti e allegati dall'ultima attività fatta. Al massimo ~90 richieste al minuto. La cartella resta fuori dal repository e si cancella dopo l'import.
- Import nel Hub (REQ-PRJ-109, 110) con il comando del Worker, sul server, dopo aver copiato la cartella esportata. Prima in prova (legge e conta, non scrive nulla), poi per davvero:
  ```bash
  dotnet ConsulensHub.Worker.dll clickup-import C:\percorso\clickup-export --dry-run
  dotnet ConsulensHub.Worker.dll clickup-import C:\percorso\clickup-export
  ```
  Si può rilanciare: aggiunge solo ciò che manca (riconosce spazi, cartelle, progetti, attività e commenti dall'id di ClickUp). Il rapporto elenca le attività senza cliente, le persone non riconosciute tra il personale, gli allegati non importati e le disdette saltate; contiene email di clienti e va cancellato con l'esportazione. Il personale va creato nel Hub **prima** dell'import, altrimenti responsabili e partecipanti restano vuoti.
- **Secondo rilascio "Pianificazione"** (D-144, D-145): migrazione `AddProjectsRelease2` (data di inizio, stima, tempo registrato, timer). Rilanciando `clickup-import` si aggiungono le date di inizio alle attività già importate che non le hanno.
  - `Modules:Projects:TimeReportEnabled` (predefinito `false`): accende il rapporto mensile del tempo per persona (`/rapporti/tempo`). Va lasciato spento in produzione finché OI-37 non è chiuso; anche acceso, lo vede solo chi ha `time.report` assegnato con un ruolo (non basta essere Super Amministratore).
- **Terzo rilascio "Il resto"** (D-152, D-153, D-154): migrazione `AddProjectsRelease3` (chat, obiettivi, ricorrenze).
  - Chat in tempo reale su `/hubs/chat` (SignalR, stesso accesso del resto del Hub): IIS deve avere i WebSocket attivi.
  - `Modules:Chat:AuditEnabled` (predefinito `false`): accende l'accesso eccezionale ai messaggi privati. Va lasciato spento in produzione finché OI-37 non è chiuso; anche acceso, serve `chat.audit` assegnato con un ruolo.
  - Il Worker, ogni 15 minuti, crea le copie a calendario delle attività ricorrenti e gli eventi di scadenza per le automazioni sui progetti.
  - Il Worker ferma ogni 10 minuti i timer rimasti accesi oltre 12 ore: registra 12 ore e avvisa la persona, che corregge la registrazione.
- Cartelle dei micro team: il Worker le allinea ogni 15 minuti nello spazio indicato da `Projects:MicroTeamSpaceId` (impostazione del Hub); se manca, usa lo spazio chiamato "Operativo".

### Email (versione base della Fase 6)
- **Email 1:1 (Gmail di ogni persona):** usa il client Google dell'accesso del personale (o `Modules:Support:Email:ClientId/ClientSecret`). Tra gli URI di reindirizzamento autorizzati del client va aggiunto `https://<hub>/api/v1/me/gmail/callback` (oppure quello in `Modules:Email:GmailRedirectUri`), e nella schermata di consenso gli ambiti `gmail.send` e `gmail.readonly`. Ogni persona collega il proprio account dalla pagina **Email**; il Worker legge ogni 5 minuti solo i thread avviati dal Hub.
- **Invii massivi (Brevo)**, sezione `Modules:Email`, solo nei segreti del server:
  - `BrevoApiKey` (segreto): senza, gli invii massivi restano spenti;
  - `BrevoWebhookSecret` (segreto lungo e casuale): in Brevo il webhook transazionale va configurato su `https://<hub pubblico>/api/public/v1/brevo/webhook/<segreto>`; facoltativo `BrevoWebhookIps` per accettare solo gli IP di Brevo;
  - `AllowedSenders`: mittenti ammessi, di un dominio autenticato in Brevo (SPF, DKIM, DMARC);
  - `TestDomains`: domini degli indirizzi di prova (vuoto = domini dei mittenti);
  - `PublicBaseUrl`: indirizzo pubblico del Hub per il link di disiscrizione (obbligatorio per le offerte).
- **Da esporre su Internet**, come il widget e il modulo lead: `/u/*` (disiscrizione) e `/api/public/v1/brevo/webhook/*`. Il resto del Hub resta interno.
- Il permesso `campaigns.manage` non è nel ruolo "Personale": va dato con un ruolo dedicato (o Super Amministratore).
- Migrazione `AddEmail`. Prima del primo invio: accordo sul trattamento dei dati (DPA) con Brevo e registro dei trattamenti (SECURITY §13.5).

### Automazioni e integrazioni (Fase 4 completa)
- **Motore (Elsa Workflows 3.11, D-132):** gira solo nel Worker, con le sue tabelle nel database del Hub (create dalle migrazioni di Elsa all'avvio del Worker). Nessuna interfaccia di Elsa è esposta. Migrazione del Hub `AddAutomations`.
- **WooCommerce** (D-129), sezione `Modules:Commerce`, solo nei segreti del server:
  - `WooBaseUrl`, `WooConsumerKey`, `WooConsumerSecret`: chiave REST **in sola lettura**. Senza, la copia di ordini e abbonamenti non si aggiorna;
  - `WooWebhookSecret`: segreto dei webhook. In WooCommerce i webhook "Ordine aggiornato" e "Abbonamento aggiornato" vanno su `https://<hub pubblico>/api/public/v1/woocommerce/webhook`;
  - `RenewalDueDays` (7): quanti giorni prima del rinnovo parte l'evento "rinnovo in arrivo".
- **ActiveCampaign** (D-125), sezione `Modules:ActiveCampaign`:
  - `BaseUrl` e `ApiToken` (segreto): senza, la coda non parte e l'editor non mostra tag, liste, campi e automazioni AC;
  - `WebhookSecret` (segreto lungo e casuale): in AC il webhook "Disiscrizione" e "Rimbalzo" va su `https://<hub pubblico>/api/public/v1/activecampaign/webhook/<segreto>`;
  - `RenewalDateFieldId`, `SubscriptionStatusFieldId`: id dei campi AC con la data del prossimo rinnovo e lo stato dell'abbonamento (REQ-AUT-014); vuoti = non aggiornati;
  - `SendCommands` (false): solo acceso il Worker invia ad AC la coda dei comandi (tag, campi, liste); spento il Hub legge soltanto;
  - `SyncLeads` (true): i lead nuovi del Hub vanno anche in AC (solo dati di contatto);
  - `MaxRequestsPerSecond` (4).
- **Calendly** (D-128), sezione `Modules:Calendly`:
  - `ApiToken` (segreto, token personale): serve solo a leggere i tipi di evento per l'editor;
  - `WebhookSigningKey` (segreto): la chiave scelta quando si crea l'abbonamento al webhook (piano Teams) su `https://<hub pubblico>/api/public/v1/calendly/webhook`, eventi `invitee.created`, `invitee.canceled`, `invitee_no_show.created`, `invitee_no_show.deleted`;
  - `OrganizationUri`: facoltativo, altrimenti quella del token.
- **Da esporre su Internet**: i tre webhook sopra. Il resto del Hub resta interno.
- Il Worker invia la coda AC ogni 2 secondi e riaggiorna gli elenchi di AC e Calendly ogni 6 ore (anche a mano dall'editor, "Aggiorna elenchi").
- Il permesso `automations.manage` non è nel ruolo "Personale": va dato con un ruolo dedicato.

### Allineamento con ActiveCampaign e ClickUp (D-159, D-161)
- **Codice:** `Modules/Sync`. `AcSyncService` e `ClickUpSyncService` leggono le API (solo GET: `IAcReader`, `IClickUpReader`) con le regole
  dell'import; `SyncRunner` decide cosa è dovuto, tiene `SyncStates` e il registro `IntegrationRuns` (job `sync.<sistema>.<tipo>`) e avvisa i
  Super Amministratori (`SyncStale`); `SyncWorker` lo chiama ogni minuto. Migrazione `AddSourceSync`.
- **Configurazione** `Modules:Sync`: `ActiveCampaign:Enabled`, `ClickUp:Enabled` (false), `IntervalMinutes` (15), `FullAt` ("02:30"),
  `OverlapMinutes` (5), `StaleHours` (2). `Modules:ClickUp`: `ApiToken` (segreto), `TeamId`, `MaxRequestsPerMinute` (80).
- **Sola lettura:** `SourceGuard` rifiuta con 409 `source_managed` le modifiche ai dati del sistema acceso; le viste hanno `managedBy` e
  `readOnly`, l'interfaccia mostra `ManagedNotice`. Note, attività, allegati e commenti del Hub restano liberi.
- **API:** `GET /api/v1/admin/sync`, `POST /api/v1/admin/sync/{system}/run`; pagina Amministrazione › Allineamento.

## Regole di lavoro
- Prima di scrivere codice di un modulo: requisiti approvati in `docs/DECISIONS.md` (Fase 1: D-080).
- Nuova dipendenza → verificare la licenza e annotarla in `docs/DEPENDENCIES.md`.
- Ogni modifica funzionale con il suo test; `dotnet test` e `npm run build` devono passare prima del commit.
