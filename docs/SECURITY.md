# SECURITY

> Stato: **Fase 1 APPROVATA (D-084)** · **Fase 2 (§11) APPROVATA (D-106)** · **Fase 3 (§12) APPROVATA (D-118)**. Deriva da D-023, D-024, D-025, D-061, D-062, D-077, D-079, D-082, D-083.
> Perimetro: controlli del **Business Hub**. I problemi di sicurezza dei sistemi esistenti (OI-21, OI-22, OI-26, OI-30, OI-34) sono registrati come **rischi accettati** (D-062) e non sono pianificati qui; il Hub non li aggrava e non riusa quelle credenziali.

## 1. Dati trattati nella Fase 1

| Categoria | Esempi | Dove | Classe |
|---|---|---|---|
| Anagrafica cliente | nome, email, telefono, CF, P.IVA | letta dalle viste `hub.*`, non copiata (salvo indice di ricerca) | Personale |
| Profilo fiscale | regime, ATECO, cassa, deleghe | letto dalle viste | Personale riservato |
| Pagamenti | ordini, stato abbonamento, metodo (solo tipo, **mai** dati della carta) | letto dalle viste | Personale |
| Note e contatti | testo libero del personale | DB Hub | Personale (può contenere dati fiscali) |
| Personale interno | email Google, team, accessi | DB Hub | Personale |
| Audit e registro accessi | chi ha visto o modificato cosa | DB Hub | Riservato |

Il Hub non tratta dati di tenant white label (D-041): si collega solo ai DB Consulens.

## 2. Autenticazione e sessione
- Solo **Google Workspace (OIDC)**, solo dominio aziendale, solo utenti con `StaffUsers.IsActive` (D-023). Verifica in due passaggi imposta lato Google Workspace.
- Il Hub non conserva password.
- Sessione: cookie `HttpOnly`, `Secure`, `SameSite=Strict`, durata **8 ore** di lavoro con scadenza per inattività di **60 minuti**; protezione anti-CSRF (D-083).
- Disattivazione: un utente disattivato nel Hub o in Google perde l'accesso **alla richiesta successiva** (controllo di `IsActive` a ogni richiesta, con cache di 1 minuto).
- Persona uscita (D-077): accesso revocato, dati e attribuzioni conservati.

## 3. Autorizzazioni
- Permessi granulari presenti, configurati **aperti** (D-024, D-025): tutto il personale vede e fa tutto. Il controllo è sul server (filtro sugli endpoint); l'interfaccia nasconde solo ciò che verrebbe rifiutato. I permessi di ogni persona sono riletti al massimo ogni minuto (D-091).
- Il controllo è **sempre lato server**, anche se oggi aperto: restringere in futuro sarà solo configurazione.
- Super Amministratore: unico che può recuperare elementi cancellati e cambiare ruoli e permessi.
- Modulo assistenza (dalla Fase 2): disattivato di default, rifiutato anche lato API (D-003, D-040).

## 4. Audit e registro accessi (non disattivabili, D-025)
- `AuditLog`: ogni scrittura (prima/dopo), ogni esportazione, ogni modifica di configurazione e di permessi.
- `AccessLog`: ogni apertura della scheda cliente e del profilo fiscale (REQ-CLI-009).
- Tabelle **in sola aggiunta**: l'utente SQL dell'applicazione ha solo `INSERT` e `SELECT`; nessuna funzione dell'interfaccia le modifica o cancella.
- Consultabili da tutto il personale (D-024) in sola lettura.

## 5. Database e segreti
- **Utente SQL del Hub sul DB `Consulens`**: solo `SELECT` sulle viste dello schema `hub` (D-079); nessun accesso alle tabelle.
- **Utente SQL del Hub sul DB `ConsulensHub`**: lettura/scrittura sulle proprie tabelle, solo `INSERT`/`SELECT` su audit e registro accessi, nessun permesso di modificare lo schema (le migrazioni usano un utente separato, solo durante il rilascio).
- **Segreti fuori dal codice e dal repository**: stringhe di connessione, segreto OIDC Google, credenziali di servizio verso la Piattaforma e chiave ActiveCampaign del Hub in variabili d'ambiente del server o in archivio cifrato di Windows (DPAPI); file di configurazione con segreti esclusi da Git. Controllo automatico dei segreti nei commit (GitHub secret scanning / gitleaks).
- Credenziali di servizio Hub → Piattaforma dedicate e revocabili (D-083).

## 6. Rete ed esposizione (D-061)
- Hub in IIS sul server .21, raggiungibile in HTTPS tramite il reverse proxy esistente (HSTS, TLS 1.2+).
- API della Piattaforma per il Hub raggiungibili **solo dalla rete interna**.
- Intestazioni di sicurezza: `Content-Security-Policy` restrittiva, `X-Content-Type-Options`, `Referrer-Policy`, `frame-ancestors 'none'`.
- Limitazione delle richieste per utente sulle API (ricerca, esportazioni).

## 7. Server .21: test e produzione insieme (rischio accettato, OI-33)
Mitigazioni minime per la Fase 1:
- Due siti IIS, due pool applicativi con **identità diverse**, due database (`ConsulensHub_Test`, `ConsulensHub`), due utenti SQL: il test non può leggere né scrivere la produzione.
- Nell'ambiente di test **nessun dato reale**: dati fittizi o anonimizzati.
- Backup della produzione con le procedure esistenti (vedi §9).

## 8. Applicazione
- Validazione degli input lato server; query solo parametrizzate (EF Core).
- Testo delle note mostrato come testo (niente HTML eseguibile) per evitare script iniettati.
- Esportazioni (dalle fasi successive): conferma esplicita per azioni massive, voce di audit (OI-27).
- Dipendenze: solo librerie mature con licenza verificata (CLAUDE.md); controllo automatico delle vulnerabilità note (`dotnet list package --vulnerable`, `npm audit`, Dependabot).
- Log applicativi senza dati personali in chiaro (email e CF mascherati).

## 9. Backup e ripristino
- `ConsulensHub` incluso nei backup SQL Server esistenti; obiettivo proposto: **perdita massima 24 h** (backup completo giornaliero) e **ripristino entro 1 giorno lavorativo**, da confermare con le procedure attuali.
- Prova di ripristino prima della messa in produzione della Fase 1.
- Il Hub non è fonte dei dati della Piattaforma: un suo guasto non perde anagrafiche, profili fiscali o ordini.

## 10. GDPR
- Base giuridica dei dati clienti: esecuzione del contratto con il cliente (gestione del servizio); il Hub non aggiunge finalità nuove nella Fase 1.
- Accesso limitato al personale, tracciato (§4).
- **Conservazione**: si applica la politica di conservazione già esistente (D-069). **Testo da acquisire prima della Fase 1 in produzione**; fino ad allora nessuna cancellazione automatica.
- Il registro dei trattamenti va aggiornato con il Hub come nuovo strumento (a cura del titolare).
- Fornitori esterni nella Fase 1: Google (login). Nessun dato cliente inviato a servizi esterni nuovi.

## Valori confermati (D-084)
- Sessione 8 h, inattività 60 min.
- Backup: perdita massima 24 h, ripristino entro 1 giorno lavorativo (da verificare con le procedure attuali).

## 11. Assistenza (Fase 2)

### 11.1 Dati nuovi
| Categoria | Esempi | Classe |
|---|---|---|
| Conversazioni e email | testo dei messaggi, spesso con dati fiscali o di pagamento | Personale riservato |
| Allegati | documenti fiscali, schermate, qualsiasi file (D-094) | Personale riservato, potenzialmente dannoso |
| Contatti del sito | nome, email, consenso privacy | Personale |
| Token delle caselle Gmail | accesso in lettura e invio a una casella | Segreto |

### 11.2 Interruttore del modulo e white label (D-003, D-040, D-041)
- `Modules:Support:Enabled` nel deploy, **spento di default**: senza, il menu non lo mostra, le API di §1 Assistenza e §4 rispondono `404`, SignalR rifiuta la connessione e il Worker non legge le caselle.
- La Piattaforma mostra il widget solo con il proprio interruttore attivo e solo ai clienti `NORM_USER`; il Hub accetta solo token firmati con la chiave della Piattaforma Consulens (API §5): un'istanza white label non può aprire sessioni.

### 11.3 Widget e sessioni
- Il widget è una pagina del Hub in iframe: il codice della Piattaforma e del sito non può leggere la conversazione, e il Hub non esegue codice di quelle pagine.
- `frame-ancestors` del solo widget limitato alle origini configurate (`https://app2.consulens.online`, `https://consulens.online`); il resto del Hub resta `frame-ancestors 'none'`.
- Il token della Piattaforma vale **2 minuti e una volta sola**, firmato ES256 con chiave privata che resta nella Piattaforma; il Hub ha solo la chiave pubblica.
- Sessione del widget: token casuale di 256 bit, nel DB solo l'impronta; **12 ore** per il cliente della Piattaforma, **30 giorni** per il visitatore del sito; revocabile. Un cliente vede solo le proprie conversazioni; un visitatore solo quelle della propria sessione (un altro dispositivo con la stessa email non vede lo storico: l'email non è verificata).
- Visitatori ed email: l'abbinamento a un cliente per indirizzo email **non è un'identità verificata**; il widget non mostra mai dati della scheda cliente e l'operatore vede l'indicazione "identità non verificata".
- Anti-spam senza servizi esterni (D-095): campo nascosto anti-bot, limiti per indirizzo IP (es. 5 nuove sessioni e 30 messaggi ogni 10 minuti), dimensione massima dei messaggi; i limiti sono configurabili.

### 11.4 Allegati (D-094)
- Massimo **25 MB** per file; nome interno casuale, salvati fuori dalla cartella del sito e fuori dal DB, con permessi NTFS solo per le identità dei due servizi del Hub.
- **Controllo antivirus con Microsoft Defender** già presente su Windows Server (nessuna licenza aggiuntiva) prima che il file sia scaricabile; file infetti restano bloccati e segnalati.
- Download sempre come file (`Content-Disposition: attachment`, `X-Content-Type-Options: nosniff`, tipo `application/octet-stream`); anteprima solo per immagini verificate (PNG, JPEG, GIF, WebP) generate dal Hub. Mai HTML, SVG o PDF aperti nel browser del Hub.
- Ogni download registrato nel registro accessi (D-025).

### 11.5 Messaggi ed email
- Messaggi mostrati sempre come **testo** (niente HTML eseguibile), sia nel Hub sia nel widget; i link sono resi cliccabili dal Hub con `rel="noopener noreferrer"`.
- Email HTML ridotte a testo lato server; l'originale si conserva come allegato, soggetto alle regole di §11.4.
- **Note interne mai fuori dal Hub**: widget, email, statistiche per il cliente ed esportazioni le escludono; test automatico dedicato (criterio di accettazione di REQ-SUP-005).
- Cicli di email evitati (API §6 Esclusioni); limite di invii per destinatario.

### 11.6 Caselle Gmail (D-097, D-100)
- Autorizzazione per singola casella con l'account della casella; nessuna delega a livello di dominio.
- Token di aggiornamento cifrato con ASP.NET Data Protection (chiavi protette da DPAPI della macchina e dell'identità del servizio); revocabile dalla console Google o scollegando la casella nel Hub.
- Collegare, scollegare o riautorizzare una casella: solo Super Amministratore, con audit.
- Chiavi di Data Protection in `DataProtection:KeysPath`: cartella leggibile solo dalle identità di API e Worker, chiavi protette con DPAPI della macchina (D-113). Senza, le chiavi non sono condivise e il Worker non può leggere i token.
- Autorizzazione con un account diverso dalla casella: rifiutata e revocata subito; lo stato dell'autorizzazione firmato, legato a chi l'ha chiesta e valido 10 minuti.

### 11.7 GDPR
- Base giuridica: esecuzione del contratto per i clienti; per i visitatori del sito, risposta alla richiesta e consenso privacy raccolto prima del primo messaggio, con versione del testo (D-095).
- Conservazione di conversazioni, allegati e contatti secondo la politica esistente (D-069), compreso lo storico importato da Tidio (D-042, D-112).
- Fornitori esterni nuovi: nessuno. Google (Gmail API) è già fornitore; Tidio resta fino alla dismissione; lo storico si importa da CSV esportati dall'interfaccia e dalla casella `assistenza@` (D-112). I CSV contengono dati personali: restano sul computer di chi importa solo il tempo necessario e non entrano nel repository.
- Registro dei trattamenti da aggiornare con l'assistenza nel Hub (a cura del titolare).

## 12. Pratiche e attività (Fase 3)

### 12.1 Dati nuovi
| Categoria | Esempi | Classe |
|---|---|---|
| Pratiche | servizio, fasi, note, storico; per la dichiarazione l'anno e lo stato | Personale riservato (le note possono contenere dati fiscali) |
| Attività | titolo, descrizione, commenti, cliente collegato | Personale (può contenere dati fiscali) |
| Allegati di pratiche e attività | documenti d'identità, visure, documenti fiscali | Personale riservato, potenzialmente dannoso |
| Chiave della Piattaforma verso il Hub | accesso a `POST /api/platform/v1/events` | Segreto |

### 12.2 Autorizzazioni e registri
- Permessi `cases.*` e `tasks.*` nel catalogo (D-091), aperti nel ruolo "Personale"; `cases.configure` solo Super Amministratore. Controllo sempre sul server.
- Apertura del dettaglio di una pratica registrata in `AccessLog` (sezione `Case`), come la scheda cliente; ogni download di allegato registrato.
- Ogni scrittura in `AuditLog`: creazione, cambio fase, riassegnazione, configurazione di tipi, fasi e prodotti, cancellazione di attività e note.

### 12.3 Eventi dalla Piattaforma (API §7)
- Chiave dedicata, diversa da quella che il Hub usa verso la Piattaforma (API §2): compromettere una non dà l'altra. Nel Hub solo l'impronta; rotazione senza fermo con due chiavi valide insieme.
- Accesso solo dalla rete interna (restrizione IP su IIS) e solo HTTPS; limite di 16 KB per evento e di richieste al minuto.
- La Piattaforma manda solo identificativi e date (cliente, anno, tipo di evento): nessun documento o dato fiscale passa da questa API.
- Un evento non può creare dati per un cliente che non esiste nelle viste `hub.*`, né spostare indietro una pratica.

### 12.4 Allegati
- Stesse regole di §11.4 (25 MB, antivirus Defender, solo download, anteprima solo di immagini verificate, cartella separata con permessi NTFS solo per i servizi del Hub), in una cartella distinta da quella dell'assistenza. Valgono anche con il modulo assistenza spento.

### 12.5 GDPR
- Base giuridica: esecuzione del contratto (erogazione dei servizi acquistati e della dichiarazione).
- Conservazione secondo la politica esistente (D-069); le note importate dalle offerte AC seguono le stesse regole.
- Nessun fornitore esterno nuovo.


---

## 13. Versione base delle Fasi 4–6 (CRM, attivazione, progetti, email) · APPROVATO (D-123)

### 13.1 Dati nuovi
| Categoria | Esempi | Classe |
|---|---|---|
| Lead e opportunità | nome, email, telefono, regime, fonte della campagna, note | Personale |
| Consensi marketing | consenso, data, fonte, testo accettato, disiscrizione | Personale, prova di conformità (da conservare) |
| Email 1:1 | testo delle email con clienti e lead | Personale riservato (possibili dati fiscali) |
| Token Gmail del personale | refresh token con `gmail.send` e `gmail.readonly` | Segreto |
| Chiave API di Brevo, segreto del webhook | | Segreto |
| Progetti | nomi, descrizioni, attività interne | Interno |

### 13.2 Autorizzazioni e registri
- Permessi `crm.*`, `projects.*`, `email.send` nel ruolo "Personale" (D-024, D-065 per i collaboratori esterni); `crm.configure`, `projects.manage` solo Super Amministratore; `campaigns.manage` solo a chi lo riceve esplicitamente (un invio massivo raggiunge migliaia di persone).
- `AuditLog` per: creazione e cambio fase delle opportunità, assegnazioni, chiusure automatiche, import, configurazione dei commerciali, modifiche ai consensi, ogni invio massivo (chi, quando, filtro, numero destinatari) e ogni esclusione manuale.
- Apertura di un'opportunità con cliente collegato: `AccessLog` come la scheda cliente.

### 13.3 Endpoint pubblici
- `POST /api/public/v1/leads`: solo HTTPS, origini ammesse (dominio del sito), 16 KB, limite per IP (es. 5 al minuto, 50 al giorno), campo esca e tempo minimo; mai informazioni su contatti esistenti nella risposta; IP conservato solo come impronta con sale, per 90 giorni. Un CAPTCHA esterno si valuta solo se lo spam lo richiede (nuovo fornitore).
- `/u/{token}` (disiscrizione): token firmato e con scopo dedicato, valido per un solo indirizzo; nessun dato personale nell'URL; nessun login; protezione contro le richieste automatiche dei filtri antispam (la disiscrizione avviene con il POST di conferma o con `List-Unsubscribe-Post`).
- `POST /api/public/v1/brevo/webhook`: segreto lungo e casuale, confronto a tempo costante, IP di Brevo, idempotenza per id evento, 16 KB.
- Esposizione come le API del widget (D-002 resta: il resto del Hub non è raggiungibile da Internet).

### 13.4 Gmail dell'operatore (REQ-EML-001)
- Consenso esplicito dell'operatore, revocabile dal Hub e da Google; refresh token cifrato con Data Protection; nessun token nel frontend o nei log.
- Lettura limitata ai thread avviati dal Hub (`GmailThreadId` noto): il Hub non elenca né importa altre email della casella (D-071).
- Uscita del dipendente (D-077): consenso revocato e token cancellato alla disattivazione.

### 13.5 Invii massivi (Brevo)
- Brevo è un **nuovo responsabile del trattamento**: prima dell'uso serve l'accordo sul trattamento dei dati (DPA) e la verifica che i dati restino nell'UE (Brevo è un'azienda francese); da annotare nel registro dei trattamenti.
- Offerte ai lead solo con consenso valido e registrato; link di disiscrizione e intestazioni `List-Unsubscribe` sempre presenti nel marketing; avvisi di servizio ai clienti senza consenso marketing ma mai con contenuti promozionali (D-056).
- Dominio mittente autenticato (SPF, DKIM, DMARC) prima del primo invio.
- Il testo HTML è ripulito sul server (niente script, iframe, moduli); le immagini sono link pubblici scelti dall'operatore.
- Doppia protezione contro gli errori: invio di prova obbligatorio e conferma del numero esatto di destinatari.

### 13.6 Import da ActiveCampaign
- I file esportati restano fuori dal repository e si cancellano dopo l'import riuscito; nessun dato del documento d'identità, ID Stripe, IP e user agent entra nel Hub (D-121).
- Consensi importati con fonte `ActiveCampaign` e data originale quando presente; contatti senza consenso documentato non ricevono offerte.

### 13.7 GDPR
- Base giuridica: lead e opportunità = misure precontrattuali richieste dall'interessato; offerte = consenso; email ai clienti = contratto.
- Conservazione secondo D-069; proposta per i lead persi senza diventare clienti: dati anonimizzati dopo 24 mesi dall'ultima attività, salvo consenso marketing attivo (da confermare con la politica esistente).

## 14. Automazioni (Fase 4 completa) · APPROVATO (D-131)
1. **Permessi**: `automations.read`, `automations.manage`; `automations.manage` non è nel ruolo "Personale" predefinito e si assegna con un ruolo dedicato (REQ-AUT-012). Creazione, modifica, simulazione, attivazione, sospensione e archiviazione nel registro delle modifiche, con il grafo prima e dopo.
2. **Protezioni contro gli errori** (D-127, REQ-AUT-010): simulazione obbligatoria della bozza esatta (stesso hash, meno di 24 ore) prima di attivare; una sola esecuzione per automazione ed evento (indice unico); blocco dei cicli oltre profondità 3; pausa automatica oltre la soglia oraria o dopo 5 errori consecutivi, con notifica a chi l'ha creata; "Sospendi subito" ferma anche le esecuzioni in attesa. La simulazione legge soltanto: nessuna chiamata ai servizi esterni.
3. **Segreti** (solo nei segreti del server, mai nel repository): chiave API di ActiveCampaign e segreto del suo webhook; chiave REST di WooCommerce **in sola lettura** e segreto dei webhook; token di Calendly e chiave di firma del webhook. In locale lo script di esportazione continua a usare le variabili d'ambiente (D-124).
4. **Dati verso ActiveCampaign** (minimizzazione): solo email, nome, cognome, telefono, consenso marketing, tag, liste e i campi scelti nei blocchi; mai dati fiscali, note, contenuti di ticket o pratiche. Un contatto senza consenso marketing non entra in liste o automazioni AC di marketing (blocco nel codice, non solo nell'editor).
5. **Dati ricevuti**: Calendly → solo email, nome, tipo di evento, orari e stato (le risposte del modulo non si salvano); WooCommerce → ordini e abbonamenti senza dati di carta (non li espone); AC → solo disiscrizioni e rimbalzi. Ogni webhook rifiuta firma o segreto errati con `401` senza dettagli, ha un limite di dimensione ed è idempotente.
6. **Elsa**: eseguito solo nel Worker; nessuna API né interfaccia di Elsa esposta (Elsa Studio escluso, D-070). Le definizioni Elsa si generano solo dalle versioni pubblicate dal Hub, con le sole attività Consulens (nessun blocco di codice o di chiamata HTTP libera). *Come realizzato (D-132):* in Elsa c'è un solo flusso fisso, scritto nel codice, con un'unica attività Consulens che interpreta la versione pubblicata dal Hub; dalle automazioni dei colleghi non nasce mai codice o configurazione di Elsa.
7. **Conservazione** (PROPOSTA AI, da allineare a D-069): esecuzioni e passi 24 mesi; eventi consumati 90 giorni; comandi AC completati 90 giorni; prenotazioni Calendly come le note del contatto.

## 15. Progetti completi, primo rilascio (Fase 5) · APPROVATO (D-140)
1. **Permessi**: visibilità aperta come nella base (D-024). Con `projects.write` si gestiscono cartelle, campi di progetto, modelli dello spazio, partecipanti e valori dei campi; con `projects.manage` (Super Amministratore) campi di spazio e modelli validi per tutti gli spazi. Le cartelle dei micro team le gestisce solo il Worker.
2. **Partecipanti**: chi viene aggiunto riceve una notifica e può togliersi da solo; si possono aggiungere solo persone attive del personale.
3. **Valori dei campi**: validati sul server secondo il tipo (lunghezze massime, numeri e date ben formati, opzioni e persone esistenti, link solo `http`/`https`, email e telefono in formato valido); mostrati sempre come testo, mai come HTML. Campi email e telefono possono contenere dati personali: se l'attività è collegata a un cliente rientrano nell'esportazione e nella cancellazione GDPR del cliente (§10).
4. **Modelli**: contenuto JSON validato con gli stessi limiti delle attività (titolo, descrizione, voci di checklist, numero di sotto-attività); la creazione da modello è idempotente (`Idempotency-Key`).
5. **Registro delle modifiche**: definizione e archiviazione di campi, cartelle e modelli; partecipanti e valori dei campi nello storico dell'attività.
6. **Migrazione da ClickUp**: si esegue sul server con la configurazione del Worker, leggendo i file di `clickup_export.py`; non serve il token di ClickUp. Autori non riconosciuti salvati solo come nome (nessun account creato). Il rapporto contiene email di clienti: si scrive in una cartella fuori dal repository e si cancella insieme ai file dell'esportazione dopo la verifica. Il token di ClickUp usato per l'esportazione va rigenerato a esportazione finita.
7. **Disdetta**: stessi permessi delle pratiche (§12); il collegamento all'abbonamento mostra solo stato, piano e date (nessun dato di pagamento).

## 16. Progetti completi, secondo rilascio "Pianificazione" (Fase 5) · APPROVATO (D-145)
1. **Date e dipendenze**: chi può modificare un'attività può cambiarne le date e le dipendenze. Lo spostamento automatico può cambiare date di attività di altri progetti e altre persone: è ammesso perché deciso (D-141), ma è sempre annotato nel registro e notificato a responsabili e partecipanti delle attività spostate; al massimo 500 attività per singolo spostamento, oltre si rifiuta con un messaggio.
2. **Tempo delle persone** (D-143): le API restituiscono le registrazioni di una persona solo a lei stessa; i totali per attività, progetto e cliente non contengono mai il dettaglio per persona. Nessuno, nemmeno il Super Amministratore senza `time.report`, vede il tempo altrui.
3. **Permesso `time.report`**: non assegnato a nessun ruolo di default, si assegna a persone o ruoli nominati; ogni consultazione ed esportazione del rapporto va nel registro degli accessi (chi, quando, quale mese, quale filtro). Il CSV si genera al momento e non resta salvato sul server.
4. **Prima della produzione** il rapporto per persona resta disattivato (`Modules:Projects:TimeReportEnabled = false`) finché OI-37 non è chiuso; le registrazioni del tempo invece si possono usare subito.
5. **Conservazione**: le registrazioni del tempo seguono la politica di conservazione dei dati del personale (D-069); in caso di cessazione di una persona restano nei totali.
6. **Libreria Gantt**: SVAR React Gantt (MIT), aggiunta in DEPENDENCIES con le sue sotto-librerie; nessun caricamento da CDN.

## 17. Progetti completi, terzo rilascio "Il resto" (Fase 5) · APPROVATO (D-153)
1. **Riservatezza della chat**: canali privati e messaggi diretti li leggono solo i membri, anche per il Super Amministratore. Il controllo è sul server su ogni richiesta e sull'iscrizione ai gruppi in tempo reale; la ricerca cerca solo nei canali di cui si è membri; le notifiche non riportano il testo dei diretti oltre l'anteprima.
2. **Accesso eccezionale** (D-147): permesso `chat.audit`, non compreso nel Super Amministratore e non dato a nessun ruolo di default; motivo obbligatorio; lettura per 60 minuti, senza diventare membri e senza poter scrivere; ogni apertura nel registro degli accessi con il motivo; nessuna notifica ai partecipanti (da confermare con il consulente). Spento in produzione (`Modules:Chat:AuditEnabled=false`) finché OI-37 non è chiuso.
2bis. **Canale generale "Consulens"** (D-154): lo leggono tutti i colleghi attivi con la chat; non è privato, quindi non va usato per dati di clienti che non servono a tutti; @canale a tutti solo per i Super Amministratori.
3. **Contenuti**: i messaggi si mostrano come testo con una formattazione semplice resa dal client (grassetto, corsivo, codice, link), mai HTML; i link sono cliccabili solo se `http`/`https`, con `rel="noopener noreferrer"`; nessuna anteprima automatica dei link (eviterebbe richieste verso siti esterni dal server).
4. **Allegati della chat**: stessi controlli degli allegati delle attività (25 MB, antivirus prima del download, download registrato).
5. **Abusi**: al massimo 30 messaggi al minuto per persona; messaggi fino a 10.000 caratteri; @canale nei canali con più di 20 membri solo per gli amministratori del canale.
6. **Obiettivi e dashboard**: le dashboard mostrano il tempo solo come totali, mai per persona (D-143); il carico per responsabile conta le attività aperte, non il tempo.
7. **Ricorrenze**: il Worker crea al massimo una copia per attività e per scadenza (idempotente); una ricorrenza non può creare più di 366 copie in un anno.
8. **Automazioni sui progetti**: solo con `automations.manage` (D-151); valgono le protezioni della §14; le azioni sui progetti non escono dal Hub.
9. **Conservazione**: messaggi, reazioni, allegati della chat e storico dei traguardi seguono la politica di conservazione (D-069); in attesa del testo, nessuna cancellazione automatica. La chat entra nell'esportazione dei dati di un dipendente solo per i messaggi scritti da lui.

## 18. Allineamento con ActiveCampaign e ClickUp · APPROVATO (D-161)
1. **Chiavi**: AC usa `Modules:ActiveCampaign:BaseUrl/ApiToken` (già previste, §14); ClickUp `Modules:ClickUp:ApiToken` e `TeamId`. Solo
   variabili d'ambiente del Worker sul server, mai nel repository né in chat. Le chiavi di AC e ClickUp danno accesso completo (non
   esistono chiavi di sola lettura): il codice dell'allineamento usa **solo richieste GET**, verificato dai test.
2. **Lettura e scrittura separate**: configurare la chiave di AC per leggere **non** deve accendere l'invio di comandi ad AC (tag, liste,
   campi delle automazioni, §14). Nuova impostazione `Modules:ActiveCampaign:SendCommands`, spenta per default e spenta sul .21: oggi
   l'invio parte appena la chiave c'è.
3. **Accensione**: `Modules:Sync:ActiveCampaign:Enabled` e `Modules:Sync:ClickUp:Enabled` (spente per default), `Modules:Sync:IntervalMinutes`
   (15), `Modules:Sync:FullAt` (02:30). Lo spegnimento (REQ-SYN-008) è un'impostazione: prima si lancia un giro completo dalla pagina di stato.
4. **Limiti delle API**: AC al massimo 4 richieste al secondo (limite 5), ClickUp al massimo 80 al minuto (limite 100 sul piano base);
   sulle risposte 429 si aspetta il tempo indicato (`Retry-After`, `X-RateLimit-Reset`). Un giro che fallisce non avanza il `Watermark`.
5. **Dati**: valgono le esclusioni del primo import (documento d'identità, ID Stripe/PayPal, IP, user agent; pipeline escluse); i
   consensi marketing restano fuori finché il titolare non decide. Nei log e in `SyncRuns` solo conteggi e messaggi tecnici, mai email,
   nomi o testi di note.
6. **Sola lettura nel Hub** (REQ-SYN-005): il controllo è nel server (409 `source_managed`), non solo nell'interfaccia; il registro delle
   modifiche (audit) registra gli aggiornamenti dell'allineamento come attore "Allineamento ActiveCampaign/ClickUp".
7. **Stato e avvisi**: solo il Super Amministratore vede lo stato e lancia un giro; se un sistema non ha giri riusciti da più di 2 ore,
   i Super Amministratori ricevono una notifica nel Hub (una per episodio).
8. **Hub di test (.21)**: i dati che arrivano sono reali (come il primo import, D-159); valgono le stesse cautele del database di test.
