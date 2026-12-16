# Installazione sul server .21: ambiente di test

Guida passo per passo per installare il Business Hub sul server .21 con il database di **test** `ConsulensHub_Test`.
Serve a collaudare il Hub con dati e utenti veri prima della produzione. Per la produzione si ripetono gli stessi passi con il
database e l'indirizzo di produzione, **solo dopo** aver chiuso i punti in fondo a questa pagina.

Chi fa cosa:
- **Sviluppo** (sul Mac): prepara lo script delle migrazioni e i pacchetti da copiare.
- **Chi gestisce il .21** (accesso amministratore al server e a SQL Server): esegue i passi sul server.
- **Amministratore di Google Workspace**: aggiunge gli indirizzi di ritorno al client OAuth.

Nessun segreto va in questa guida, nel repository, in chat o per email: si scrivono solo sul server.

---

## 1. Cosa serve sul server

| Cosa | Dettaglio |
|---|---|
| Windows Server con IIS | ruoli **Web Server (IIS)** e **WebSocket Protocol** (serve alla chat e all'assistenza in tempo reale) |
| ASP.NET Core Hosting Bundle | **10.0.16 o successivo** (le versioni precedenti hanno una vulnerabilità, CVE-2026-128145). Contiene anche il runtime del Worker. Dopo l'installazione: `iisreset` |
| Certificato HTTPS | per l'indirizzo del Hub di test (es. `hub-test.<dominio interno>`). Fuori dallo sviluppo il Hub funziona **solo in HTTPS** (i cookie di sessione sono `Secure`) |
| Microsoft Defender | attivo: controlla gli allegati. Senza, gli allegati non si scaricano |
| SQL Server | istanza con il database `ConsulensHub_Test` e il database della Piattaforma di test (`Consulens`) |

Cartelle (esempio su `D:`; si possono cambiare, ma vanno tenute **fuori** dal sito):

| Cartella | Contenuto | Chi la legge e scrive |
|---|---|---|
| `D:\ConsulensHub\api` | il sito (API + interfaccia) | identità del pool IIS (sola lettura) |
| `D:\ConsulensHub\worker` | il servizio Worker | account del servizio (sola lettura) |
| `D:\ConsulensHub\allegati` | allegati di assistenza, attività, pratiche, chat | pool IIS e servizio Worker |
| `D:\ConsulensHub\chiavi` | chiavi di protezione dei dati (token Gmail, cookie) | **solo** pool IIS e servizio Worker |
| `D:\ConsulensHub\import` | esportazioni da ActiveCampaign e ClickUp, solo durante l'import | chi fa l'import; si svuota dopo |

---

## 2. Database

### 2.1 Utenti SQL
Tre accessi distinti (SECURITY.md §4–5):

| Utente | A cosa serve | Permessi su `ConsulensHub_Test` |
|---|---|---|
| `hub_migrations` | applicare le migrazioni (passo 2.2) | `db_owner`; usato solo durante gli aggiornamenti |
| `hub_app` | API e Worker | lettura e scrittura, audit in sola aggiunta (sotto) |
| `hub_platform_ro` | leggere i clienti dalla Piattaforma | solo `SELECT` sulle viste `hub.*` del database `Consulens` di test |

```sql
-- sul database ConsulensHub_Test, dopo il passo 2.2 (le tabelle devono esistere)
ALTER ROLE db_datareader ADD MEMBER [hub_app];
ALTER ROLE db_datawriter ADD MEMBER [hub_app];
DENY UPDATE, DELETE ON dbo.AuditLog TO [hub_app];   -- registro delle modifiche in sola aggiunta
DENY UPDATE, DELETE ON dbo.AccessLog TO [hub_app];  -- registro degli accessi in sola aggiunta
```

Le viste della Piattaforma: il DBA esegue `db/platform/hub-views.sql` sul database `Consulens` **di test** e dà a
`hub_platform_ro` il solo `SELECT` sullo schema `hub`.

### 2.2 Migrazioni del Hub
Lo script `migrations.sql` contiene tutte le migrazioni (dalla prima, `InitialOrganization`, all'ultima, `AddProjectsRelease3`).
È **idempotente**: applica solo quelle che mancano, quindi si può rieseguire.

Sul Mac, dalla cartella del repository:
```bash
cd src/backend
dotnet tool restore
dotnet ef migrations script --idempotent --context HubDbContext --project src/ConsulensHub.Core --startup-project src/ConsulensHub.Core -o ../../publish/migrations.sql
```

Sul server, con l'utente `hub_migrations` (SQL Server Management Studio, oppure):
```bat
sqlcmd -S <istanza> -d ConsulensHub_Test -U hub_migrations -i migrations.sql -b
```
`-b` ferma lo script al primo errore. **È il primo controllo vero su SQL Server**: finora le migrazioni sono state provate
solo con il database in memoria dei test. Se qualcosa fallisce, mandare a sviluppo il messaggio d'errore (non i dati).

Controllo: `SELECT COUNT(*) FROM dbo.__EFMigrationsHistory;` deve dare **23**.

### 2.3 Tabelle del motore delle automazioni (Elsa)
Elsa crea le sue tabelle da solo **al primo avvio del Worker**, quindi in quel momento l'utente del Worker deve poter creare
tabelle. Si fa così, una volta (e di nuovo solo quando si aggiorna Elsa):
```sql
ALTER ROLE db_ddladmin ADD MEMBER [hub_app];
-- avviare il Worker (passo 5), controllare nel registro eventi che sia partito, poi:
ALTER ROLE db_ddladmin DROP MEMBER [hub_app];
```

---

## 3. Pacchetti da copiare

Sul Mac, dalla cartella `src/backend` (la pubblicazione dell'API compila anche l'interfaccia):
```bash
dotnet publish src/ConsulensHub.Api -c Release -o ../../publish/api
dotnet publish src/ConsulensHub.Worker -c Release -o ../../publish/worker
```
Si copiano `publish/api` in `D:\ConsulensHub\api` e `publish/worker` in `D:\ConsulensHub\worker`.
Nei pacchetti non ci sono segreti: la configurazione si aggiunge sul server (passo 4).

---

## 4. Configurazione (variabili d'ambiente)

Le chiavi di configurazione diventano variabili d'ambiente con `__` al posto di `:` (es. `ConnectionStrings:Hub` →
`ConnectionStrings__Hub`). Si impostano:
- per l'**API**: sul pool di applicazioni IIS (passo 5.1, `appcmd ... environmentVariables`);
- per il **Worker**: sul servizio, nel valore `Environment` della sua chiave di registro (passo 5.2).

### 4.1 Minimo per il collaudo

| Variabile | API | Worker | Valore |
|---|:-:|:-:|---|
| `ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT` | ✓ | ✓ | `Staging` (mai `Development` sul server) |
| `ConnectionStrings__Hub` | ✓ | ✓ | `ConsulensHub_Test` con l'utente `hub_app` |
| `ConnectionStrings__Platform` | ✓ | ✓ | `Consulens` di test con l'utente `hub_platform_ro` |
| `DataProtection__KeysPath` | ✓ | ✓ | `D:\ConsulensHub\chiavi` |
| `Modules__Support__AttachmentsPath` | ✓ | ✓ | `D:\ConsulensHub\allegati` |
| `Authentication__Google__ClientId` | ✓ | ✓ | client OAuth (sezione "Accesso con Google" di DEVELOPMENT.md) |
| `Authentication__Google__ClientSecret` | ✓ | ✓ | segreto del client OAuth (il Worker li usa per leggere Gmail) |
| `StaffAccess__AllowedDomains__0` | ✓ | | dominio Google Workspace aziendale |
| `StaffAccess__BootstrapSuperAdminEmail` | ✓ | | email del primo Super Amministratore |

Nella console Google, tra gli **URI di reindirizzamento autorizzati** del client, aggiungere:
- `https://<hub di test>/signin-google` (accesso);
- `https://<hub di test>/api/v1/me/gmail/callback` (email 1:1);
- `https://<hub di test>/api/v1/support/mailboxes/callback` (caselle dell'assistenza, se si accende il modulo).

### 4.2 Da lasciare spento nel collaudo iniziale
Senza le loro chiavi queste parti restano spente e il resto del Hub funziona:

| Parte | Si accende con | Quando |
|---|---|---|
| Assistenza | `Modules__Support__Enabled=true` | quando si vuole provare il widget e le caselle (DEVELOPMENT.md, "Assistenza") |
| Invii massivi Brevo | `Modules__Email__BrevoApiKey` e le altre chiavi `Modules__Email__*` | dopo il DPA con Brevo |
| WooCommerce | `Modules__Commerce__Woo*` (chiave **in sola lettura**) | per vedere abbonamenti e ordini |
| ActiveCampaign | `Modules__ActiveCampaign__*` | attenzione: con la chiave vera il Hub **scrive** in ActiveCampaign (tag, campi, liste). Nel collaudo usare un account AC di prova, oppure lasciarlo spento |
| Calendly | `Modules__Calendly__*` | per le call prenotate |
| Consegna alla Piattaforma | `PlatformApi__BaseUrl`, `PlatformApi__ApiKey` | solo verso la Piattaforma di **test** |
| Rapporto del tempo per persona | `Modules__Projects__TimeReportEnabled` | **resta `false`** finché OI-37 non è chiuso |
| Accesso eccezionale alla chat | `Modules__Chat__AuditEnabled` | **resta `false`** finché OI-37 non è chiuso |

Le chiavi esatte di ogni integrazione sono in DEVELOPMENT.md, nella sezione del modulo.

---

## 5. Installazione

### 5.1 Sito IIS (API e interfaccia)
1. **Pool di applicazioni** `ConsulensHub`: *.NET CLR version* = **No Managed Code**, *Start Mode* = AlwaysRunning, identità
   `IIS AppPool\ConsulensHub`.
2. **Sito** `ConsulensHub` con percorso `D:\ConsulensHub\api`, binding **HTTPS** con il certificato, e il pool `ConsulensHub`.
   Un binding HTTP, se c'è, serve solo a reindirizzare su HTTPS.
3. Variabili d'ambiente del pool, una per riga (prompt dei comandi come amministratore):
   ```bat
   %windir%\system32\inetsrv\appcmd.exe set config -section:system.applicationHost/applicationPools /+"[name='ConsulensHub'].environmentVariables.[name='ASPNETCORE_ENVIRONMENT',value='Staging']" /commit:apphost
   ```
   e così per ogni variabile del passo 4. I valori finiscono in `applicationHost.config`, leggibile solo dagli amministratori.
4. Permessi delle cartelle: `IIS AppPool\ConsulensHub` in lettura su `api`, in lettura e scrittura su `allegati` e `chiavi`.
5. Limite di caricamento: lasciare `maxAllowedContentLength` al valore predefinito (30 MB) o più.

### 5.2 Servizio Windows (Worker)
```bat
sc.exe create "ConsulensHub Worker" binPath= "\"C:\Program Files\dotnet\dotnet.exe\" D:\ConsulensHub\worker\ConsulensHub.Worker.dll" start= delayed-auto obj= "NT SERVICE\ConsulensHubWorker"
```
In alternativa si usa un account di servizio di dominio dedicato (serve se SQL Server è su un'altra macchina con
l'autenticazione di Windows).

Variabili d'ambiente del servizio: in `regedit`, chiave
`HKLM\SYSTEM\CurrentControlSet\Services\ConsulensHub Worker`, nuovo valore **multistringa** `Environment` con una riga per
variabile (`NOME=valore`). Permessi delle cartelle all'account del servizio: lettura su `worker`, lettura e scrittura su
`allegati` e `chiavi`.

Prima dell'avvio fare il passo 2.3 (Elsa). Poi:
```bat
sc.exe start "ConsulensHub Worker"
```
Gli errori di avvio si leggono nel **Visualizzatore eventi › Registri di Windows › Applicazione**.

---

## 6. Primi controlli

1. `https://<hub di test>/health` risponde `Healthy`.
2. Il Super Amministratore indicato in `BootstrapSuperAdminEmail` accede con Google: viene creato al primo accesso.
3. **Amministrazione › Personale**: abilitare i colleghi del collaudo, poi team e micro team.
4. **Amministrazione › Spazi**: creare gli spazi (o lasciarli all'import di ClickUp, passo 7).
5. Aprire un cliente dalla ricerca: se compare "dati dei clienti non ancora collegati", manca `ConnectionStrings__Platform`
   o il permesso sulle viste `hub.*`.
6. Aprire la **Chat** da due browser: un messaggio deve comparire nell'altro senza ricaricare. Se non succede, mancano i
   WebSocket su IIS.
7. Visualizzatore eventi: nessun errore ripetuto del Worker.

---

## 7. Import dei dati veri nel database di test

Il personale va creato **prima** degli import, altrimenti responsabili e assegnatari restano vuoti. Le cartelle esportate si
copiano in `D:\ConsulensHub\import`, e dopo l'import si cancellano insieme ai rapporti (contengono email di clienti).

Sempre prima la prova, che legge e conta senza scrivere:
```bat
cd /d D:\ConsulensHub\worker
dotnet ConsulensHub.Worker.dll ac-import D:\ConsulensHub\import\ac-export D:\ConsulensHub\import\ContattiAC.csv --dry-run
dotnet ConsulensHub.Worker.dll clickup-import D:\ConsulensHub\import\clickup-export --dry-run
```
Poi gli stessi comandi senza `--dry-run`. I comandi usano le variabili d'ambiente del servizio solo se si lanciano con lo
stesso account; altrimenti impostare `ConnectionStrings__Hub` e `ConnectionStrings__Platform` nella finestra del prompt prima
di lanciarli, e chiuderla alla fine.

L'esportazione delle offerte di ActiveCampaign va **rifatta** prima dell'import (quella sul Mac è vecchia). Il consenso
marketing (`Modules__Crm__AcImport__ConsentColumns`) resta vuoto finché chi segue la privacy non decide: nessun contatto
importato riceve offerte.

---

## 8. Aggiornare il Hub di test

1. Sul Mac: rigenerare `migrations.sql` e i pacchetti (passi 2.2 e 3).
2. Sul server: fermare il pool `ConsulensHub` e il servizio `ConsulensHub Worker`.
3. Eseguire `migrations.sql` con `hub_migrations` (applica solo le nuove).
4. Sostituire i file in `api` e `worker` (la configurazione resta: è nelle variabili d'ambiente).
5. Avviare pool e servizio, e rifare i controlli 1, 2 e 7 del passo 6.

---

## 9. Prima della produzione

Da chiudere prima di ripetere questi passi sul database di produzione:
- testo della **politica di conservazione** (D-069), da applicare nel Hub;
- **prova di ripristino** del backup del database del Hub;
- decisione sul **consenso marketing** dei contatti di ActiveCampaign;
- **DPA con Brevo** e autenticazione del dominio mittente (SPF, DKIM, DMARC);
- esposizione su Internet **solo** di: widget, modulo lead, disiscrizione `/u/*` e webhook di Brevo, WooCommerce, Calendly e
  ActiveCampaign (`/api/public/v1/*`). Tutto il resto resta interno;
- parere del consulente del lavoro (**OI-37**): fino ad allora rapporto del tempo e accesso eccezionale restano spenti.
