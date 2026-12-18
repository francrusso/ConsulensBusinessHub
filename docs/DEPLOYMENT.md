# Installazione sul server .21: ambiente di test

Guida passo per passo per installare il Business Hub sul server .21 con il database di **test** `ConsulensBusinessHub`.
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
| .NET 10 | **non si installa**: i pacchetti contengono già .NET 10.0.16 (pubblicazione *self-contained*). Serve solo il modulo ASP.NET Core di IIS, già presente sul .21 con le versioni 8 e 9 (un Hosting Bundle qualsiasi dalla 6 in su lo installa) |
| Certificato HTTPS | per l'indirizzo del Hub di test (es. `hub-test.<dominio interno>`). Fuori dallo sviluppo il Hub funziona **solo in HTTPS** (i cookie di sessione sono `Secure`) |
| Microsoft Defender | attivo: controlla gli allegati. Senza, gli allegati non si scaricano |
| SQL Server | sul .21 è **SQL Server 2019** (15.0.2000.5, senza aggiornamenti cumulativi: conviene installare l'ultimo CU). Il Hub è impostato per il 2019 (livello di compatibilità 150); dopo un passaggio a SQL Server 2022 si alza con `Database__CompatibilityLevel=160`. Serve il database del Hub (sul .21: `ConsulensBusinessHub`); il Hub non accede ai database della Piattaforma (D-155) |

Cartelle (esempio su `D:`; si possono cambiare, ma vanno tenute **fuori** dal sito):

| Cartella | Contenuto | Chi la legge e scrive |
|---|---|---|
| `C:\ConsulensBusinessHubDeploy\api` | il sito (API + interfaccia) | identità del pool IIS (sola lettura) |
| `C:\ConsulensBusinessHubDeploy\worker` | il servizio Worker | account del servizio (sola lettura) |
| `C:\ConsulensBusinessHubDeploy\allegati` | allegati di assistenza, attività, pratiche, chat | pool IIS e servizio Worker |
| `C:\ConsulensBusinessHubDeploy\chiavi` | chiavi di protezione dei dati (token Gmail, cookie) | **solo** pool IIS e servizio Worker |
| `C:\ConsulensBusinessHubDeploy\import` | esportazioni da ActiveCampaign e ClickUp, solo durante l'import | chi fa l'import; si svuota dopo |

---

## 2. Database

### 2.1 Utenti SQL
Tre accessi distinti (SECURITY.md §4–5):

| Utente | A cosa serve | Permessi su `ConsulensBusinessHub` |
|---|---|---|
| `hub_migrations` | applicare le migrazioni (passo 2.2) | `db_owner`; usato solo durante gli aggiornamenti |
| `hub_app` | API e Worker | lettura e scrittura, audit in sola aggiunta (sotto) |

```sql
-- sul database ConsulensBusinessHub, dopo il passo 2.2 (le tabelle devono esistere)
ALTER ROLE db_datareader ADD MEMBER [hub_app];
ALTER ROLE db_datawriter ADD MEMBER [hub_app];
DENY UPDATE, DELETE ON dbo.AuditLog TO [hub_app];   -- registro delle modifiche in sola aggiunta
DENY UPDATE, DELETE ON dbo.AccessLog TO [hub_app];  -- registro degli accessi in sola aggiunta
```

**Piattaforma: viste in sola lettura sul database `Consulens` di test del .21** (D-158). Lo script `db/platform/hub-views.sql`
(copia in `publish/hub-views.sql`) si esegue sul database `Consulens` **di test**, mai su quello di produzione: crea lo schema `hub`
con le viste e il ruolo `hub_reader`, senza toccare tabelle o dati. Poi le identità del sito e del Worker entrano solo in quel ruolo:
```sql
USE Consulens;
CREATE USER [IIS APPPOOL\ConsulensHub] FOR LOGIN [IIS APPPOOL\ConsulensHub];
CREATE USER [NT SERVICE\ConsulensHubWorker] FOR LOGIN [NT SERVICE\ConsulensHubWorker];
ALTER ROLE hub_reader ADD MEMBER [IIS APPPOOL\ConsulensHub];
ALTER ROLE hub_reader ADD MEMBER [NT SERVICE\ConsulensHubWorker];
```
e sul pool `ConsulensHub` e nel valore `Environment` del servizio si aggiunge
`ConnectionStrings__Platform=Server=localhost;Database=Consulens;Integrated Security=True;Encrypt=True;TrustServerCertificate=True`.

### 2.2 Migrazioni del Hub
Lo script `migrations.sql` contiene tutte le migrazioni (dalla prima, `InitialOrganization`, all'ultima, `AddActivationTypes`).
È **idempotente**: applica solo quelle che mancano, quindi si può rieseguire.

Sul Mac, dalla cartella del repository:
```bash
cd src/backend
dotnet tool restore
dotnet ef migrations script --idempotent --context HubDbContext --project src/ConsulensHub.Core --startup-project src/ConsulensHub.Core -o ../../publish/migrations.sql
```

Sul server, con l'utente `hub_migrations` (SQL Server Management Studio, oppure):
```bat
sqlcmd -S <istanza> -d ConsulensBusinessHub -U hub_migrations -i migrations.sql -b
```
`-b` ferma lo script al primo errore. **È il primo controllo vero su SQL Server**: finora le migrazioni sono state provate
solo con il database in memoria dei test. Se qualcosa fallisce, mandare a sviluppo il messaggio d'errore (non i dati).

Controllo: `SELECT COUNT(*) FROM dbo.__EFMigrationsHistory;` deve dare **26**.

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
dotnet publish src/ConsulensHub.Api -c Release -r win-x64 --self-contained true -o ../../publish/api
dotnet publish src/ConsulensHub.Worker -c Release -r win-x64 --self-contained true -o ../../publish/worker
```
Si copiano `publish/api` in `C:\ConsulensBusinessHubDeploy\api` e `publish/worker` in `C:\ConsulensBusinessHubDeploy\worker`.
I pacchetti contengono .NET 10 (versione fissata in `src/backend/Directory.Build.targets`, almeno 10.0.16 per la
vulnerabilità CVE-2026-128145): sul server non va installato. Nei pacchetti non ci sono segreti: la configurazione si aggiunge sul server (passo 4).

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
| `ConnectionStrings__Hub` | ✓ | ✓ | `ConsulensBusinessHub` con l'utente `hub_app` |
| `DataProtection__KeysPath` | ✓ | ✓ | `C:\ConsulensBusinessHubDeploy\chiavi` |
| `Modules__Support__AttachmentsPath` | ✓ | ✓ | `C:\ConsulensBusinessHubDeploy\allegati` |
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
| ActiveCampaign (lettura) | `Modules__ActiveCampaign__BaseUrl`, `Modules__ActiveCampaign__ApiToken` | servono all'allineamento (righe sotto). Con la sola chiave il Hub **legge** e basta |
| ActiveCampaign (scrittura) | `Modules__ActiveCampaign__SendCommands=true` | **resta `false` (o assente) sul .21**: acceso, il Hub scrive in ActiveCampaign (tag, campi, liste) |
| Allineamento con ActiveCampaign | `Modules__Sync__ActiveCampaign__Enabled=true` | dopo l'import (passo 7). Acceso, opportunità, contatti e note di AC diventano di sola lettura nel Hub (D-159) |
| ClickUp (lettura) | `Modules__ClickUp__ApiToken`, `Modules__ClickUp__TeamId` | token personale di ClickUp, solo nei segreti del servizio Worker e del pool |
| Allineamento con ClickUp | `Modules__Sync__ClickUp__Enabled=true` | dopo l'import (passo 7). Acceso, spazi, progetti e attività di ClickUp diventano di sola lettura nel Hub |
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
2. **Sito** `ConsulensHub` con percorso `C:\ConsulensBusinessHubDeploy\api`, binding **HTTPS** con il certificato, e il pool `ConsulensHub`.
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
sc.exe create ConsulensHubWorker DisplayName= "ConsulensHub Worker" binPath= "C:\ConsulensBusinessHubDeploy\worker\ConsulensHub.Worker.exe" start= delayed-auto obj= "NT SERVICE\ConsulensHubWorker"
```
In alternativa si usa un account di servizio di dominio dedicato (serve se SQL Server è su un'altra macchina con
l'autenticazione di Windows).

Variabili d'ambiente del servizio: in `regedit`, chiave
`HKLM\SYSTEM\CurrentControlSet\Services\ConsulensHubWorker`, nuovo valore **multistringa** `Environment` con una riga per
variabile (`NOME=valore`). Permessi delle cartelle all'account del servizio: lettura su `worker`, lettura e scrittura su
`allegati` e `chiavi`.

Il Worker scrive i suoi file di lavoro (i lock del motore delle automazioni, `App_Data\locks`) nella cartella `Worker__DataPath`
(`C:\ConsulensBusinessHubDeploy\worker-dati`), l'unica, oltre ad allegati e chiavi, in cui il servizio ha il permesso di scrivere.

Prima dell'avvio fare il passo 2.3 (Elsa). Poi:
```bat
sc.exe start ConsulensHubWorker
```
Gli errori di avvio si leggono nel **Visualizzatore eventi › Registri di Windows › Applicazione**.

---

## 6. Primi controlli

1. `https://<hub di test>/health` risponde `Healthy`.
2. Il Super Amministratore indicato in `BootstrapSuperAdminEmail` accede con Google: viene creato al primo accesso.
3. **Amministrazione › Personale**: abilitare i colleghi del collaudo, poi team e micro team.
4. **Amministrazione › Spazi**: creare gli spazi (o lasciarli all'import di ClickUp, passo 7).
5. Aprire un cliente dalla ricerca: anagrafica, profilo fiscale, deleghe e commercialista arrivano dalle viste del database
   `Consulens` di test (D-158).
6. Aprire la **Chat** da due browser: un messaggio deve comparire nell'altro senza ricaricare. Se non succede, mancano i
   WebSocket su IIS.
7. Visualizzatore eventi: nessun errore ripetuto del Worker.

---

## 7. Import dei dati veri nel database di test

Il personale va creato **prima** degli import, altrimenti responsabili e assegnatari restano vuoti. Le cartelle esportate si
copiano in `C:\ConsulensBusinessHubDeploy\import`, e dopo l'import si cancellano insieme ai rapporti (contengono email di clienti).

Sempre prima la prova, che legge e conta senza scrivere:
```bat
cd /d C:\ConsulensBusinessHubDeploy\worker
ConsulensHub.Worker.exe ac-import C:\ConsulensBusinessHubDeploy\import\ac-export C:\ConsulensBusinessHubDeploy\import\ContattiAC.csv --dry-run
ConsulensHub.Worker.exe clickup-import C:\ConsulensBusinessHubDeploy\import\clickup-export --dry-run
```
Poi gli stessi comandi senza `--dry-run`. I comandi usano le variabili d'ambiente del servizio solo se si lanciano con lo
stesso account; altrimenti impostare `ConnectionStrings__Hub` nella finestra del prompt prima
di lanciarli, e chiuderla alla fine.

L'esportazione delle offerte di ActiveCampaign va **rifatta** prima dell'import (quella sul Mac è vecchia). Il consenso
marketing (`Modules__Crm__AcImport__ConsentColumns`) resta vuoto finché chi segue la privacy non decide: nessun contatto
importato riceve offerte.

---

## 8. Aggiornare il Hub di test

1. Sul Mac: rigenerare `migrations.sql` e i pacchetti (passi 2.2 e 3). **Lo script va eseguito a ogni aggiornamento**, anche
   quando l'ultima modifica non tocca il database: il server può essere indietro di più commit, e senza le migrazioni mancanti
   le pagine rispondono "An error occurred while processing your request." (colonne o tabelle che non esistono).
2. Sul server: fermare **solo** l'Hub. Mai `iisreset`: ferma tutti i siti IIS del .21, compresi test e demo della Piattaforma.
   Nel Prompt dei comandi come amministratore (in PowerShell scrivere il percorso per esteso,
   `C:\Windows\System32\inetsrv\appcmd.exe`, e sempre `sc.exe`, non `sc`):
   ```bat
   %windir%\system32\inetsrv\appcmd.exe stop site /site.name:ConsulensHub
   %windir%\system32\inetsrv\appcmd.exe stop apppool /apppool.name:ConsulensHub
   sc.exe stop ConsulensHubWorker
   ```
3. Controllare che sia tutto fermo **prima di copiare**, altrimenti la copia fallisce con "impossibile accedere al file" (file in uso):
   - `sc.exe query ConsulensHubWorker` deve dire `STOPPED` (con `STOP_PENDING` aspettare qualche secondo). Se resta acceso:
     `taskkill /im ConsulensHub.Worker.exe /f`, poi ricontrollare, perché Windows può riavviarlo da solo dopo una chiusura forzata;
   - `%windir%\system32\inetsrv\appcmd.exe list wp` non deve mostrare righe con `applicationPool:ConsulensHub`. Se ce n'è una,
     `taskkill /pid <numero> /f` **solo** su quel numero: le altre righe sono i pool degli altri siti;
   - se la copia fallisce ancora: *Monitoraggio risorse › CPU › Handle associati*, cercare `ConsulensBusinessHubDeploy` per vedere
     chi tiene aperto il file (anche antivirus o una finestra di Esplora file).
4. Eseguire `migrations.sql` con `hub_migrations` (applica solo le nuove). In Management Studio controllare che sia selezionato il
   database `ConsulensBusinessHub`. Uno `1` tra i risultati è normale (righe aggiornate da una migrazione); gli errori sono nella
   scheda *Messages*. Controllo: `SELECT COUNT(*) FROM ConsulensBusinessHub.dbo.__EFMigrationsHistory;` = numero di migrazioni
   nel repository.
5. Fare una copia di sicurezza e sostituire i file (la configurazione resta: è nelle variabili d'ambiente). `allegati`, `chiavi` e
   `worker-dati` non si toccano:
   ```bat
   robocopy C:\ConsulensBusinessHubDeploy\api C:\ConsulensBusinessHubDeploy\backup-api /MIR
   robocopy C:\ConsulensBusinessHubDeploy\worker C:\ConsulensBusinessHubDeploy\backup-worker /MIR
   robocopy <cartella dei pacchetti>\api C:\ConsulensBusinessHubDeploy\api /E
   robocopy <cartella dei pacchetti>\worker C:\ConsulensBusinessHubDeploy\worker /E
   ```
   Nel riepilogo di `robocopy` la colonna **FAILED** deve essere 0. Per tornare indietro: rifare il passo 2 e copiare `backup-api` e
   `backup-worker` al loro posto con `/MIR`.
6. Avviare solo l'Hub:
   ```bat
   %windir%\system32\inetsrv\appcmd.exe start apppool /apppool.name:ConsulensHub
   %windir%\system32\inetsrv\appcmd.exe start site /site.name:ConsulensHub
   sc.exe start ConsulensHubWorker
   ```
7. Rifare i controlli 1, 2 e 7 del passo 6 e ricaricare l'Hub con Ctrl+F5 (il browser può tenere in cache l'interfaccia vecchia).

### 8.1 Allineamento con ActiveCampaign e ClickUp (D-159)
- Le variabili `Modules__Sync__*`, `Modules__ActiveCampaign__BaseUrl/ApiToken` e `Modules__ClickUp__*` vanno **sia** nel pool `ConsulensHub`
  (la pagina di stato e la sola lettura) **sia** nel servizio Worker (che fa i giri). `SendCommands` resta spento.
- Il Worker controlla ogni minuto: il primo giro rilegge tutto, poi uno ogni 15 minuti (`Modules__Sync__IntervalMinutes`) e la rilettura
  completa ogni notte alle 02:30 (`Modules__Sync__FullAt`, ora italiana). Un giro non riuscito si ripete dopo 15 minuti.
- Controllo: Amministrazione › Allineamento (solo Super Amministratore) mostra l'ultimo giro riuscito, gli errori e i giri recenti; "Aggiorna
  ora" e "Rileggi tutto" partono entro un minuto. Senza un giro riuscito da più di 2 ore i Super Amministratori ricevono una notifica.
- Per spegnere un sistema: `Modules__Sync__<Sistema>__Enabled=false` e riavvio; i dati restano nel Hub e tornano modificabili.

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

**Micro team del .21 con commercialista fittizio.** Sul database `Consulens` di test non ci sono i commercialisti dei micro team
`T-1`, `T-2`, `T-3`: sono stati creati con un ID Piattaforma di comodo (17/12/2026). Conseguenze: i clienti non vengono instradati a
quei micro team, e la coda verso la Piattaforma (`PlatformSyncOutbox`, messaggi `MicroTeamChanged`) contiene quegli ID. Prima di
configurare `PlatformApi` su questo Hub vanno corretti gli ID nei micro team e svuotati i messaggi in coda, altrimenti la Piattaforma
riceverebbe assegnazioni sbagliate.

## Collegamento ai clienti della Piattaforma tramite API (D-157, non in uso)

Non in uso sul .21 (D-158): con `ConnectionStrings__Platform` impostata il Hub legge le viste e la copia resta ferma.
Le API della Piattaforma sono solo nel branch locale `feature/hub-api` di ConsulensNew. Per usarle, il Hub legge i clienti dalle API della Piattaforma e ne tiene una copia nello schema `platform` del proprio database
(migrazione `AddPlatformCustomerCopy`). Finché le API non sono configurate la copia è vuota: le pagine dei clienti non mostrano nessuno.

1. **Chiave condivisa**: generarla sul server (almeno 32 caratteri) e non scriverla in nessun file né in chat:
   ```powershell
   [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
   ```
2. **Piattaforma** (sito `testapp2`, con la versione che contiene `feature/hub-api`): variabili sul suo pool IIS
   `HubApi__Key` = la chiave, `HubApi__AllowedIps__0` = l'indirizzo da cui arriva il Hub (sullo stesso server: quello con cui il Hub
   raggiunge `testapp2`, da verificare nei log della Piattaforma alla prima chiamata).
3. **Hub**: variabili `PlatformApi__BaseUrl` = `https://testapp2.consulens.online` e `PlatformApi__ApiKey` = la stessa chiave, sul pool
   `ConsulensHub` (per l'aggiornamento all'apertura della scheda) e nel valore `Environment` del servizio `ConsulensHubWorker`; poi riavvio
   di entrambi. Con `PlatformApi` configurato il Worker invia anche la coda delle scritture (commercialista, micro team): finché la
   Piattaforma non ha quelle API, i messaggi falliscono dopo i tentativi con un avviso ai Super Amministratori.
4. Controllo: nel registro eventi il Worker scrive "Customer copy refreshed: N customers…" entro 15 minuti dall'avvio.
