# Requirements

> Stato: **ORG, CLI, HUB approvati (Fase 1, D-080)** · PRA, SUP, CRM in bozza. I requisiti derivano dalle decisioni in `DECISIONS.md` e vanno approvati per modulo prima dello sviluppo.
> Formato: `REQ-<MODULO>-NNN` · descrizione · fonte · criteri di accettazione.

## ORG — Utenti, team, accessi · APPROVATO (D-080)

| ID | Requisito | Fonte |
|---|---|---|
| REQ-ORG-001 | Login del personale solo con account Google Workspace del dominio aziendale; accesso solo agli utenti abilitati nel Hub | D-023 |
| REQ-ORG-002 | Team: Operativo, Marketing e Supporto, Amministrativo, Commerciale (configurabili) | D-018, D-038 |
| REQ-ORG-003 | Micro team (commercialista + tax analyst) gestiti nel Hub e copiati automaticamente in Piattaforma | D-020, D-022 |
| REQ-ORG-004 | Tutto il personale vede e può fare tutto; permessi granulari presenti ma configurati aperti | D-024, D-025 |
| REQ-ORG-005 | Ruolo Super Amministratore che configura tutto senza sviluppo | D-038 |
| REQ-ORG-006 | Registro degli accessi ai dati sensibili e audit log non disattivabile | D-025 |

Criteri di accettazione (estratto):
- Un account Google esterno al dominio non può accedere.
- Disattivando un account Google, l'utente perde l'accesso al Hub alla sessione successiva.
- Rimuovendo un tax analyst da un micro team, la Piattaforma ne riflette la rimozione entro 60 secondi; in caso di errore gli amministratori ricevono un avviso.
- Ogni apertura di scheda fiscale, documento, esportazione e modifica di configurazione produce una voce di audit non cancellabile.

## CLI — Scheda cliente (Fase 1) · APPROVATO (D-080)

| ID | Requisito | Fonte |
|---|---|---|
| REQ-CLI-001 | Intestazione: anagrafica, stato cliente, stato abbonamento (evidenza rinnovo fallito/in sospeso/scaduto), tag, commercialista e micro team, azioni rapide | D-026, D-030 |
| REQ-CLI-002 | Profilo fiscale da Piattaforma: regime, forma giuridica, ATECO, inizio attività, cassa previdenziale, stato deleghe | D-026, D-030 |
| REQ-CLI-003 | Acquisti e pagamenti da WooCommerce (data, prodotto, importo, metodo carta/bonifico, stato) | D-029, D-030, D-081 |
| REQ-CLI-004 | Cronologia unificata con filtri (note, conversazioni, pagamenti, pratiche): note AC + pagamenti + pratiche + eventi di sistema; conversazioni dalla Fase 2 (in Fase 1 Tidio non è leggibile, D-028) | D-026, D-028, D-030 |
| REQ-CLI-005 | Pratiche aperte; ticket/chat aperti dalla Fase 2 | D-026, D-028 |
| REQ-CLI-006 | Cambio del commercialista assegnato dal Hub, scritto in Piattaforma e propagato ad AC | D-016 |
| REQ-CLI-007 | Riquadro abbonamento: piano, stato, prossimo rinnovo, metodo, prossimo tentativo di addebito, ticket videocall disponibili | D-030, D-081 |
| REQ-CLI-008 | Avviso in evidenza per rinnovo fallito con azione "Registra contatto" (contatto tracciato in cronologia) | D-029, D-030 |
| REQ-CLI-009 | Ogni apertura della scheda produce una voce nel registro accessi | D-025, D-030 |
| REQ-CLI-010 | Collegamenti rapidi alla Piattaforma e agli ordini WooCommerce del cliente | D-030 |

## HUB — Struttura generale (Fase 1) · APPROVATO (D-080)

| ID | Requisito | Fonte |
|---|---|---|
| REQ-HUB-001 | Menu laterale con i moduli; quelli non ancora rilasciati sono nascosti o marcati con la fase | D-030 |
| REQ-HUB-002 | Ricerca globale (Ctrl K) per nome, email, telefono, codice fiscale, P.IVA, numero ordine; risultati raggruppati per tipo, filtrabili, navigabili da tastiera | D-030 |
| REQ-HUB-003 | Centro notifiche: Tutte / Non lette / Menzioni, segna come lette, preferenze per canale (Hub, email) | D-030, D-072 |
| REQ-HUB-004 | **Persone online** nell'intestazione di ogni pagina: iniziali delle persone del personale con il Hub aperto negli ultimi 2 minuti (al massimo 4, poi "+N"), nome al passaggio del mouse. Nessuno storico: la presenza vive solo in memoria sul server e non si registra | D-163 · PROPOSTA AI approvata |

## PRA — Pratiche (Fase 3) · APPROVATO (D-117)

Perimetro (D-114): tipi di pratica **Servizio plus** e **Dichiarazione dei redditi**; credito d'imposta escluso. Priorità: dichiarazione online entro fine marzo 2027 (D-116).
Legenda: requisiti con fonte "D-…" = confermati; "PROPOSTA AI" = da confermare con l'approvazione.

| ID | Requisito | Fonte |
|---|---|---|
| REQ-PRA-001 | Pratica "Servizio plus" creata automaticamente da ogni riga d'ordine WooCommerce **pagata** di un prodotto servizio plus; il servizio viene dal prodotto. Abbinamento prodotto → servizio configurabile nel Hub; una riga d'ordine crea una sola pratica anche se letta più volte | D-011, D-013 · abbinamento e idempotenza: PROPOSTA AI |
| REQ-PRA-002 | Tipi di pratica configurabili dal Super Amministratore, ciascuno con le proprie fasi ordinate: Servizio plus (Presa in carico → In lavorazione → Evasa), Dichiarazione dei redditi (Questionario firmato → Delega firmata → Precompilata richiesta → Precompilata scaricata → Dichiarazione in lavorazione → Evasa). Ogni fase può essere segnata "in attesa del cliente" (sospende gli avvisi di pratica ferma) | D-013, D-053, D-116 · fase "in attesa del cliente": PROPOSTA AI |
| REQ-PRA-003 | Pratica assegnata al micro team del cliente; responsabile = commercialista; chiunque del micro team può lavorarla. Riassegnazione manuale ad altro micro team, registrata | D-014, D-020 |
| REQ-PRA-004 | Al cambio di commercialista le pratiche aperte passano al nuovo micro team, le evase restano; notifica al nuovo micro team con l'elenco, voce nello storico della pratica e nel registro modifiche | D-017 |
| REQ-PRA-005 | Avvisi SLA in orario lavorativo, non bloccanti: presa in carico (uscita dalla prima fase interna) entro 2 gg lavorativi; ferma nella stessa fase oltre 10 gg lavorativi. Avviso al micro team, evidenza in bacheca e in dashboard | D-036 |
| REQ-PRA-006 | Dichiarazione dei redditi: la pratica nasce dall'**evento della Piattaforma "questionario firmato"** (dichiarazione compresa nell'abbonamento) o dall'**ordine pagato** (acquisto a parte); gli eventi della Piattaforma sul lato cliente (questionario, delega, documenti) fanno avanzare le fasi corrispondenti; il Hub comunica alla Piattaforma lo stato di lavorazione da mostrare al cliente. Eventi idempotenti | D-115, D-116 |
| REQ-PRA-007 | Creazione manuale di una pratica (cliente, tipo, servizio) per i casi non automatici; voce nello storico "creata a mano da …" | PROPOSTA AI |
| REQ-PRA-008 | Dettaglio pratica: fasi con avanzamento, attività collegate, note interne con menzioni e notifiche, allegati (regole di D-094/D-111), collegamenti a ticket e ordine, storico completo. La pratica compare nella scheda cliente (pratiche aperte e cronologia) e nella ricerca globale | D-011, D-026, REQ-CLI-004/005 |
| REQ-PRA-009 | Pagina Pratiche: bacheca per fasi con scelta del tipo, filtri (micro team, responsabile, solo le mie, servizio, in ritardo) ed elenco ordinabile; spostamento di fase con conferma, anche all'indietro | PROPOSTA AI |
| REQ-PRA-010 | Collegamento ticket ↔ pratica dalla conversazione di assistenza (completa REQ-SUP-008) | D-037, D-105 |
| REQ-PRA-011 | Migrazione da ActiveCampaign: le offerte **aperte** della pipeline SERVIZI PLUS (e della sua copia di micro team) diventano pratiche nella fase corrispondente, con le note come prima nota; le offerte chiuse restano nell'archivio esportato. Import idempotente con rapporto | D-053 · regola: PROPOSTA AI |

## ATT — Attività operative (Fase 3) · APPROVATO (D-117)

Primo rilascio delle attività (D-045): solo attività di lavoro collegate a clienti, pratiche e ticket. ClickUp resta attivo fino alla Fase 5.

| ID | Requisito | Fonte |
|---|---|---|
| REQ-ATT-001 | Attività con titolo, descrizione, scadenza (data, ora facoltativa), assegnatario (persona o micro team), **cliente strutturato** (ricerca per nome, email, CF, P.IVA) e collegamento facoltativo a una pratica o a un ticket | D-034, D-047 |
| REQ-ATT-002 | Stati Da fare → In corso → Fatta; checklist interna; riapertura possibile | D-045 · stati: PROPOSTA AI |
| REQ-ATT-003 | Creazione da ticket e da pratica, ereditando cliente e collegamento; l'attività compare nella scheda cliente, nella pratica e nel ticket | D-034, D-047 |
| REQ-ATT-004 | Pagina Attività con viste Elenco (raggruppato: in ritardo, oggi, questa settimana, più avanti), Bacheca per stato e Calendario settimanale; filtri per assegnatario, micro team, cliente; vista predefinita "assegnate a me e al mio micro team" | D-045 · viste della Fase 3: PROPOSTA AI |
| REQ-ATT-005 | Commenti con menzioni e allegati sull'attività | D-045 |
| REQ-ATT-006 | Notifiche (Hub ed email secondo le preferenze, D-072): assegnazione, menzione, scadenza il giorno stesso e ritardo | D-072 · eventi: PROPOSTA AI |
| REQ-ATT-007 | Dashboard: riquadro "Il mio lavoro di oggi" con attività, pratiche e conversazioni assegnate a me o al mio micro team | PROPOSTA AI |

Esclusi dalla Fase 3 (arrivano in Fase 5, D-045): spazi, cartelle e liste, Gantt, dipendenze, ricorrenze, tracciamento tempo, campi personalizzati, chat interna, migrazione dei task ClickUp. Esclusa: creazione massiva (D-049).

Criteri di accettazione (estratto, PROPOSTA AI):
- Lo stesso ordine WooCommerce letto due volte, o lo stesso evento della Piattaforma ricevuto due volte, non crea pratiche doppie (test automatico).
- Cambiando commercialista a un cliente, le sue pratiche aperte passano al nuovo micro team e quelle evase no (test automatico).
- Una pratica nella prima fase da 3 giorni lavorativi genera un solo avviso al micro team.
- Un'attività creata da un ticket ha già cliente e collegamento compilati.

## SUP — Customer Care

| ID | Requisito | Fonte |
|---|---|---|
| REQ-SUP-001 | Canali: chat in Piattaforma (cliente autenticato), chat sito pubblico, email da tutte le caselle Workspace configurate per i ticket (Gmail API; `assistenza@` e quelle aggiunte) | D-031, D-097, D-100 |
| REQ-SUP-002 | Chat e ticket sullo stesso backend | Brief 6.4 |
| REQ-SUP-003 | Orari lun–ven 9:00–17:30, festività configurabili; fuori orario messaggio automatico e apertura ticket (clienti autenticati senza richiesta email) | D-035 |
| REQ-SUP-004 | Nuove chat e ticket in una coda condivisa del team Supporto; presa in carico da chi risponde per primo; assegnazione a operatore o micro team, senza vincoli di competenza | D-032, D-038, D-092 |
| REQ-SUP-005 | Note interne con menzioni e notifiche, mai visibili al cliente | D-034 |
| REQ-SUP-006 | Creazione di attività collegata da ticket (con il modulo attività, Fase 3) | D-034, D-105 |
| REQ-SUP-007 | Categorie configurabili (default: Abbonamenti e pagamenti, Fatturazione, Piattaforma, Domande fiscali, Consigli sull'attività) e tag | D-037, D-039 |
| REQ-SUP-008 | Collegamento del ticket ad abbonamento, fattura, F24, dichiarazione, delega, pratica, opportunità (Fase 2: abbonamento, ordine, delega; gli altri con nuove viste o con le Fasi 3–4) | D-037, D-105 |
| REQ-SUP-009 | Risposte predefinite create e modificate da tutti gli operatori, con variabili nome e cognome, abbonamento, commercialista | D-039, D-102 |
| REQ-SUP-010 | SLA misurati in orario lavorativo con avvisi (chat 5 min; ticket 4 h; fiscale 2 gg) | D-036 |
| REQ-SUP-011 | Valutazione facoltativa da 1 a 5 (con commento) quando la conversazione è risolta; statistiche di assistenza | D-039, D-101 |
| REQ-SUP-012 | Modulo disattivato di default; attivo solo con `Modules:Support:Enabled`; backend rifiuta istanze non Consulens | D-003, D-040, D-041 |
| REQ-SUP-013 | Import di tutto lo storico Tidio come conversazioni del Hub (chiuse, idempotente, collegate ai clienti per email) | D-042, D-109, D-112 |
| REQ-SUP-014 | Cliente non collegato: risposta anche via email da `assistenza@`; la risposta via email continua lo stesso ticket; storico completo delle proprie conversazioni nella chat della Piattaforma | D-093 |
| REQ-SUP-015 | Allegati di qualsiasi tipo in chat e ticket, max 25 MB, con antivirus prima della disponibilità e download registrato | D-094 |
| REQ-SUP-016 | Widget del sito pubblico: nome, email e consenso privacy prima del primo messaggio; contatto creato come lead; email di un cliente collegata alla scheda ma non considerata identità verificata; anti-spam senza CAPTCHA di terze parti | D-095 |
| REQ-SUP-017 | Stati Nuovo, In carico, In attesa del cliente, Risolto, Chiuso; chiusura automatica dopo 7 giorni (configurabile) da Risolto; messaggio prima della chiusura = riapertura, dopo = nuovo ticket collegato | D-096 |
| REQ-SUP-018 | Nuova chat: suono nel Hub e notifica del browser | D-099 |

Criteri di accettazione (estratto):
- Un cliente autenticato in Piattaforma apre la chat senza inserire dati e l'operatore vede subito la sua scheda.
- Fuori orario la chat di un cliente autenticato diventa ticket senza richiesta di email.
- Una nota interna non compare mai nel widget né nelle email al cliente (test automatico).
- Con `Modules:Support:Enabled=false` il widget non viene renderizzato e le API di assistenza rispondono 403/404.
- Due operatori che rispondono contemporaneamente allo stesso ticket vedono l'avviso di risposta in corso dell'altro (caso limite brief §12).

## Versione base delle Fasi 4–6 · APPROVATO (D-122)

Obiettivo: ogni area del Hub funziona in una forma minima, così il personale lavora già nel Hub; le parti avanzate restano nelle fasi complete. Le fonti indicano cosa è già deciso; **PROPOSTA AI** = da confermare con l'approvazione.

### CRM — Lead e vendita (base della Fase 4)

| ID | Requisito | Fonte |
|---|---|---|
| REQ-CRM-001 | **Opportunità di vendita** nel Hub: persona (nome, email, telefono), regime fiscale, fonte strutturata (canale, campagna, modulo), commerciale assegnato, fase, valore, note e cronologia. Fasi fisse: **Da contattare → In contatto → Vinta / Persa** (motivo della perdita obbligatorio) | D-053, D-051 · fasi: PROPOSTA AI |
| REQ-CRM-002 | Pagina **Vendite**: bacheca per fasi ed elenco, filtri per regime, commerciale, fonte, "solo le mie"; dettaglio con cronologia, note, attività collegate (REQ-ATT) | D-053 |
| REQ-CRM-003 | Ingresso dei lead: **creazione manuale** e **modulo del sito** (endpoint pubblico con protezione anti-spam e consenso marketing registrato). Meta Lead Ads: fase completa | D-050 · Meta rinviato: PROPOSTA AI |
| REQ-CRM-004 | **Assegnazione a turno** tra i commerciali disponibili (attivi e non assenti), registrata in cronologia; riassegnazione manuale | D-064 |
| REQ-CRM-005 | **Lead inattivi**: avviso al commerciale dopo 30 giorni senza attività, chiusura automatica "persa – nessuna risposta" dopo 90; soglie configurabili | D-066 |
| REQ-CRM-006 | **Vinta**: a mano, oppure automaticamente quando la stessa email compra un abbonamento (ordine pagato, appena disponibile D-081); l'opportunità vinta si collega al cliente della Piattaforma | D-053, D-029 |
| REQ-CRM-007 | Lead già cliente: se l'email corrisponde a un cliente della Piattaforma, l'opportunità lo mostra con il collegamento alla scheda | PROPOSTA AI |
| REQ-CRM-008 | Migrazione **all'avvio in produzione**, da export fatti dall'utente: contatti AC (CSV, fatto il 2026-12-15) e **tutte le offerte** AC (CSV). Si importa tutto: offerte aperte delle pipeline per regime → opportunità aperte (quelle ferme da oltre 90 giorni chiuse come "persa – nessuna risposta", D-066); offerte chiuse → opportunità vinte/perse come storico; offerte di attivazione e servizi plus → pratiche (REQ-ATV-004, REQ-PRA-011). **Le note AC migrano sempre**: note delle offerte sull'opportunità o sulla pratica, note dei contatti sulla cronologia del cliente (REQ-CLI-004) o sull'opportunità. Non si importano i dati del documento d'identità, ID Stripe e indirizzi IP. Import idempotente con rapporto | D-053, D-066, D-121 · regole di import: PROPOSTA AI Fonti: contatti dall'export CSV, il resto (offerte di ogni stato, note, pipeline, utenti, disiscrizioni) dalle API (D-124). |
| REQ-CRM-009 | Statistiche base: nuovi lead della settimana per fonte e commerciale, opportunità vinte e perse per commerciale | D-068, D-067 |
| REQ-CRM-010 | Pagina **Lead** (`/lead`): i contatti con un'opportunità aperta o persa, cioè non ancora clienti; schede Tutti / Da contattare / In contatto / Persi con i numeri, ricerca per nome, email o telefono, filtri per fonte e commerciale; colonne lead (codice e regime), fonte, commerciale, fase (con motivo se persa), valore, ultima attività. Le opportunità vinte non compaiono. La pagina "Vendite" si chiama **Pipeline contatti** | D-163 |

### ATV — Attivazione cliente (base della Fase 4)

| ID | Requisito | Fonte |
|---|---|---|
| REQ-ATV-001 | L'attivazione è un **tipo di pratica per regime**: "Attivazione forfettario", "Attivazione semplificato", "Attivazione ordinario" (stesso motore della Fase 3), ognuno con la sua bacheca e le sue fasi, all'inizio uguali: **Affidamento → Cambio commercialista o Apertura P.IVA → Deleghe → Operativo** (finale); assegnata al micro team del cliente | D-053, D-162 · uso del motore pratiche: PROPOSTA AI |
| REQ-ATV-002 | Nasce quando un'opportunità diventa **vinta** con cliente collegato, oppure a mano, nel tipo del regime dell'opportunità. Per segnare vinta una vendita nel Hub il regime è obbligatorio (forfettario, semplificato o ordinario); se è vinta da un acquisto senza regime, l'attivazione si apre quando il regime viene indicato | D-053, D-162 |
| REQ-ATV-003 | La scheda cliente mostra lo **stato di attivazione** (fase attuale o "Operativo") | D-053 |
| REQ-ATV-004 | Migrazione: i clienti oggi nelle fasi di attivazione delle pipeline per regime (non ancora operativi) diventano pratiche di attivazione nella fase corrispondente | D-053 · PROPOSTA AI |

### PRJ — Progetti (base della Fase 5)

| ID | Requisito | Fonte |
|---|---|---|
| REQ-PRJ-001 | **Spazi** (uno per team, più spazi condivisi) e **progetti** dentro gli spazi; membri dello spazio, accesso aperto a tutti come da D-024 | D-046, D-024 |
| REQ-PRJ-002 | I progetti contengono **attività** (le stesse di REQ-ATT: assegnatario, scadenza, checklist, commenti, allegati); un'attività sta al massimo in un progetto | D-045 · PROPOSTA AI |
| REQ-PRJ-003 | **Stati personalizzati** per progetto (default Da fare, In corso, Fatto) e viste **Elenco, Bacheca, Calendario** del progetto | D-044 |
| REQ-PRJ-004 | Pagina **Progetti** con elenco per spazio, avanzamento (attività fatte / totali) e scadenza del progetto | PROPOSTA AI |
| REQ-PRJ-005 | Fase completa (dopo la base): sotto-attività, Gantt, dipendenze, ricorrenze, campi personalizzati, tracciamento tempo, modelli, obiettivi, chat, automazioni, migrazione da ClickUp | D-044, D-045 |

### PRJ — Progetti completi, primo rilascio "Lavoro quotidiano" (Fase 5) · APPROVATI (D-139)

Ordine dei rilasci in D-133; perimetro completo confermato in D-045 e D-137. Dati di partenza dall'esportazione di ClickUp (D-134): 5 spazi, 6 cartelle, 40 liste, 726 attività del 2026.

| ID | Requisito | Fonte |
|---|---|---|
| REQ-PRJ-101 | **Cartelle** dentro gli spazi, con i progetti dentro le cartelle o direttamente nello spazio. Nello spazio Operativo le **cartelle dei micro team** si creano e si rinominano da sole dai micro team dell'organizzazione e si archiviano quando il micro team è disattivato | D-046 |
| REQ-PRJ-102 | **Sotto-attività**: un'attività può avere sotto-attività (un solo livello), ognuna con responsabile, scadenza e stato propri; l'attività mostra quante sono fatte. Completare l'attività con sotto-attività aperte chiede conferma | D-044 · un livello: PROPOSTA AI |
| REQ-PRJ-103 | **Responsabile e partecipanti** su tutte le attività del Hub; i partecipanti ricevono le notifiche e vedono l'attività in "Attività che seguo" | D-138 |
| REQ-PRJ-104 | **Priorità** delle attività (urgente, alta, normale, bassa, nessuna), visibile e filtrabile in tutte le viste | D-044 · PROPOSTA AI |
| REQ-PRJ-105 | **Campi personalizzati** definiti per spazio (validi per tutti i suoi progetti) o per singolo progetto. Tipi: testo, testo lungo, numero, valuta, data, casella sì/no, menu a tendina, scelta multipla, persona, email, telefono, link. Valori compilabili nel dettaglio dell'attività e nella vista Tabella | D-044, D-137 · tipi: PROPOSTA AI |
| REQ-PRJ-106 | **Vista Tabella** del progetto (oltre a Elenco, Bacheca e Calendario): colonne scelte tra quelle standard e i campi personalizzati, ordinamento, filtri, raggruppamento per stato, responsabile o priorità, modifica direttamente nella cella. Ogni persona ritrova colonne e filtri come li ha lasciati | D-044 |
| REQ-PRJ-107 | **Modelli di attività** (titolo, descrizione, checklist, sotto-attività, priorità, campi, responsabile, scadenza relativa "dopo N giorni") e **modelli di progetto** (stati, campi, attività con scadenze relative alla data di inizio). Si crea da modello una cosa alla volta: la creazione massiva resta esclusa | D-044, D-049 |
| REQ-PRJ-108 | **Tipo di pratica "Disdetta"** con fasi Da elaborare → In elaborazione → Abbonamento concluso / Disdetta rifiutata, collegato al cliente e, se presente, al suo abbonamento WooCommerce; quando l'abbonamento risulta annullato o scaduto la pratica lo mostra e le automazioni ricevono l'evento | D-135 · fasi ed evento: PROPOSTA AI |
| REQ-PRJ-109 | **Migrazione da ClickUp** con un comando del Worker, prima in prova (solo conteggi) e poi vera; rilanciandola aggiunge solo ciò che manca. Corrispondenze: spazi → spazi; cartelle → cartelle (quelle T-1, T-2, T-3 si collegano ai micro team con lo stesso nome); liste → progetti (le archiviate restano archiviate); stati → stati personalizzati del progetto con il loro tipo (da fare, in corso, fatto); attività e sotto-attività con descrizione, priorità, scadenze, date originali, responsabile e partecipanti (membri riconosciuti per email); checklist; commenti e risposte, con autore e data originali; definizioni dei campi; dipendenze conservate (visibili dal secondo rilascio) | D-134 · PROPOSTA AI |
| REQ-PRJ-110 | Nella migrazione la lista **Disdette** diventa pratiche "Disdetta" nella fase corrispondente; le attività con un'email di cliente nel titolo o nella descrizione si collegano al cliente; un **rapporto** elenca membri non riconosciuti, attività senza cliente riconosciuto, allegati (solo nome e link) e attività scartate | D-047, D-135 · PROPOSTA AI |
| REQ-PRJ-111 | Lo spazio **Partnership** si migra come spazio di progetti finché la gestione delle partnership non sarà definita (OI-36); lo spazio IT & Bugs si migra con i suoi stati da sviluppo software | D-136, OI-36 · PROPOSTA AI |
| REQ-PRJ-112 | ClickUp resta attivo in parallelo fino al collaudo del terzo rilascio (D-045); la migrazione si può rilanciare per portare le attività create nel frattempo | D-045, D-133 |

Rinviato al terzo rilascio: obiettivi e dashboard, chat interna, ricorrenze, automazioni sui progetti.

#### Progetti completi — secondo rilascio "Pianificazione" (APPROVATO, D-144)

| ID | Requisito | Fonte |
|---|---|---|
| REQ-PRJ-201 | **Data di inizio** facoltativa su tutte le attività, accanto alla scadenza; l'inizio non può essere dopo la scadenza. La migrazione da ClickUp porta anche le date di inizio | D-141 · PROPOSTA AI |
| REQ-PRJ-202 | **Vista Gantt** del progetto: una riga per attività (sotto-attività rientrate sotto la madre), barra dall'inizio alla scadenza; con la sola scadenza barra di un giorno; senza date l'attività non compare ma è contata ("N attività senza date"). Scala giorno, settimana, mese; oggi evidenziato; colore per stato | D-044, D-045 · PROPOSTA AI |
| REQ-PRJ-203 | Nel Gantt si **trascina** una barra per spostarla e se ne **allunga** il bordo per cambiarne le date; si **collegano** due barre per creare una dipendenza. Chi non può modificare l'attività vede il Gantt in sola lettura | D-044 · PROPOSTA AI |
| REQ-PRJ-204 | **Dipendenze** di un solo tipo ("B inizia quando A è finita"), anche tra progetti diversi; si aggiungono e tolgono dal Gantt e dalla pagina dell'attività ("Attende" / "Blocca"); non si possono creare cicli. Completare un'attività che attende altre non fatte chiede conferma | D-141 · PROPOSTA AI |
| REQ-PRJ-205 | **Spostamento automatico**: se un'attività finisce più tardi di quando inizia una che la attende, il Hub sposta in avanti quella successiva mantenendone la durata, e a catena le seguenti. Non sposta all'indietro, non sposta le attività fatte. Prima di salvare mostra quante attività verranno spostate; le persone interessate ricevono una notifica; ogni spostamento è nel registro | D-141 |
| REQ-PRJ-206 | **Registrazione del tempo** su un'attività: timer (avvia/ferma, uno solo attivo per persona, visibile in alto in ogni pagina) o inserimento manuale (giorno, durata, nota). Ognuno modifica e cancella solo le proprie registrazioni | D-142 · PROPOSTA AI |
| REQ-PRJ-207 | **Stima** facoltativa sull'attività; l'attività mostra stima, tempo registrato in totale e il proprio | D-142 · PROPOSTA AI |
| REQ-PRJ-208 | **Totali** senza dettaglio per persona: per attività, per progetto (anche nella Tabella come colonne "Stima" e "Tempo") e per cliente (scheda cliente: tempo del mese e degli ultimi 12 mesi, dalle attività collegate al cliente o alle sue pratiche) | D-142, D-143 |
| REQ-PRJ-209 | **Il mio tempo**: ognuno vede le proprie registrazioni per settimana e per mese | D-143 · PROPOSTA AI |
| REQ-PRJ-210 | **Rapporto mensile per persona e per cliente** (pagina Rapporti › Tempo), con esportazione CSV: solo con il permesso dedicato `time.report`, non assegnato a nessun ruolo di default; ogni consultazione ed esportazione va nel registro degli accessi | D-142, D-143 |
| REQ-PRJ-211 | Prima di attivare il rapporto per persona in produzione vanno chiusi gli adempimenti verso i dipendenti (OI-37) | D-143 |

Esclusi: tempo fatturabile ed esportazione per la fatturazione; altri tipi di dipendenza (inizio-inizio, fine-fine); spostamento automatico all'indietro; percorso critico e linee di base del Gantt.

#### Progetti completi — terzo rilascio "Il resto" (APPROVATO, D-152)
Dopo il collaudo di questo rilascio ClickUp si può spegnere (D-045, D-133).

| ID | Requisito | Fonte |
|---|---|---|
| REQ-PRJ-301 | **Chat — canali**: un **canale generale "Consulens"** per tutto il personale (D-154); un canale per ogni spazio e per ogni progetto, creato da solo, con i membri dello spazio o tutto il personale (spazi condivisi); **canali liberi** creati da chi ha `projects.write`, pubblici (tutti possono entrare) o privati (solo invitati) | D-146 · PROPOSTA AI |
| REQ-PRJ-302 | **Chat — messaggi diretti** tra due persone o in gruppo (fino a 9 persone); li leggono solo i partecipanti | D-146, D-147 |
| REQ-PRJ-303 | **Chat — messaggi**: in tempo reale; testo con formattazione semplice e link; menzioni (@persona, @canale); risposte in un filo; reazioni; modifica e cancellazione dei propri messaggi (resta "messaggio cancellato"); allegati fino a 25 MB con antivirus come nelle attività; messaggi fissati; ricerca nei canali a cui si partecipa | D-146 · PROPOSTA AI |
| REQ-PRJ-304 | **Chat — non letti e notifiche**: contatore dei non letti per canale e in totale nel menu; notifica per menzioni e messaggi diretti; ogni canale si può silenziare | D-146 · PROPOSTA AI |
| REQ-PRJ-305 | **Trasforma in attività**: da un messaggio si crea un'attività (titolo e descrizione dal messaggio, progetto del canale se c'è) con il link al messaggio, e nel filo compare il link all'attività | D-146 |
| REQ-PRJ-306 | **Accesso eccezionale ai messaggi diretti**: chi ha il permesso dedicato `chat.audit` (non dato a nessun ruolo di default, non compreso nel Super Amministratore) apre una conversazione solo scrivendo il motivo; ogni apertura nel registro degli accessi; spento in produzione finché OI-37 non è chiuso | D-147 |
| REQ-PRJ-307 | **Dashboard** già pronte, una per spazio e una per progetto: attività per stato, in ritardo, in scadenza questa settimana, carico per responsabile (attività aperte), tempo registrato rispetto alla stima (totali, senza persone), avanzamento degli obiettivi collegati; filtri per periodo e per responsabile | D-148 |
| REQ-PRJ-308 | **Obiettivi**: nome, descrizione, responsabile, scadenza, cartella di obiettivi; traguardi di tipo numero (valore iniziale, attuale e da raggiungere, aggiornato a mano con lo storico), sì/no, completamento di attività scelte o di un progetto (calcolato); avanzamento = media dei traguardi | D-149 |
| REQ-PRJ-309 | **Obiettivi — visibilità**: tutti vedono gli obiettivi; li crea e modifica chi ha `projects.write`; il valore di un traguardo lo aggiorna il responsabile dell'obiettivo o chi ha `projects.manage` | D-149 · PROPOSTA AI |
| REQ-PRJ-310 | **Attività ricorrenti**: su un'attività con scadenza si imposta la ricorrenza (ogni N giorni, settimane, mesi, anni; giorno preciso del mese; data di fine facoltativa) e se la copia nasce **alla chiusura** (predefinito) o **a calendario** (creata dal Worker N giorni prima della scadenza successiva); la copia porta descrizione, checklist, sotto-attività, responsabile, partecipanti, campi; la ricorrenza si toglie o si cambia in ogni momento | D-150 |
| REQ-PRJ-311 | **Automazioni sui progetti**: nuovi inizi (attività creata, cambio di stato, cambio di responsabile, scadenza tra N giorni o passata, commento aggiunto, priorità cambiata; filtrabili per spazio e progetto) e azioni (cambia stato, assegna, aggiungi partecipante, cambia priorità o scadenza, crea sotto-attività, commenta, applica un modello) nello stesso editor; le crea solo chi ha `automations.manage`; stesse protezioni (simulazione, una volta per evento, blocco dei cicli, limite orario) | D-151 |
| REQ-PRJ-312 | **Migrazione**: dalla chat e dalle dashboard di ClickUp non si migra nulla (la chat non è esportabile, le dashboard si rifanno); gli obiettivi esportati sono zero | D-134 · PROPOSTA AI |

Esclusi: dashboard componibili; chiamate audio e video nella chat; chat con i clienti (è l'assistenza, Fase 2); integrazione con Google Chat; creazione massiva da modello (D-049).

### EML — Email (base della Fase 6)

| ID | Requisito | Fonte |
|---|---|---|
| REQ-EML-001 | **Email 1:1 dalla scheda cliente e dall'opportunità** con Gmail API e l'account dell'operatore; email e risposte nella cronologia | D-071 |
| REQ-EML-002 | **Invio massivo con Brevo**: destinatari scelti con filtri (clienti per regime/stato abbonamento oppure lead), oggetto e testo con editor semplice (non ancora a blocchi), anteprima, **invio di prova obbligatorio**, invio con conferma | D-058, D-056, D-073 · editor semplice: PROPOSTA AI |
| REQ-EML-003 | **Consensi**: le offerte ai lead partono solo a chi ha il consenso marketing e contengono il link di disiscrizione; gli avvisi di servizio ai clienti no | D-056 |
| REQ-EML-004 | Esiti da Brevo (webhook): consegnata, aperta, click, rimbalzo, reclamo, disiscrizione; disiscritti e rimbalzi permanenti esclusi dagli invii successivi | D-058 |
| REQ-EML-005 | Fino alla Fase 6 completa le **email automatiche** restano in ActiveCampaign (D-057); editor a blocchi e automazioni email: fase completa | D-057, D-073 |

## SYN — Allineamento con ActiveCampaign e ClickUp · APPROVATI (D-160)

Fino allo spegnimento di ActiveCampaign e ClickUp il Hub si tiene aggiornato da solo leggendo le loro API (D-159). L'import dai file
esportati (REQ-CRM-008, REQ-PRJ-109) resta per il primo caricamento.

| ID | Requisito | Fonte |
|---|---|---|
| REQ-SYN-001 | Il Worker legge le API di ActiveCampaign e di ClickUp **ogni 15 minuti** (valore configurabile) e salva nel database del Hub gli elementi **nuovi e modificati** dall'ultima lettura. Ogni sistema ha il suo segno di "ultima lettura riuscita": un giro fallito si riprende al giro dopo, senza perdere modifiche | D-159 |
| REQ-SYN-002 | **ActiveCampaign:** contatti (nome, email, telefono, disiscrizioni), offerte (pipeline, fase, stato, valore, responsabile, date), note di contatti e offerte, pipeline e fasi. Valgono le stesse regole del primo import (D-124): pipeline escluse, abbinamento ai clienti per email, nessun documento d'identità, ID Stripe, IP | D-124, D-159 |
| REQ-SYN-003 | **Pratiche nate da un'offerta AC** (attivazione, servizio plus, dichiarazione) **seguono AC**: se l'offerta cambia fase, cambia anche la fase della pratica; una nuova offerta vinta apre la sua pratica come nel primo import. Attività e note aggiunte nel Hub alla pratica restano | D-159 |
| REQ-SYN-004 | **ClickUp:** spazi, cartelle, liste (progetti), stati, attività e sotto-attività (titolo, descrizione, stato, priorità, date, responsabile, partecipanti, campi), commenti, dipendenze; le **disdette** seguono lo stato della loro attività. Attività cancellate in ClickUp: nel Hub vanno nel cestino. Gli allegati restano esclusi (D-134) | D-134, D-159 |
| REQ-SYN-005 | Finché l'allineamento di un sistema è attivo, nel Hub i dati che arrivano da quel sistema **si consultano ma non si modificano** (campi e pulsanti disattivati, con la nota "aggiornato da ActiveCampaign / ClickUp"); il backend rifiuta le modifiche. Nel Hub si possono aggiungere note e attività proprie, che l'allineamento non tocca | D-159 |
| REQ-SYN-006 | **Persone:** responsabili e assegnatari si riconoscono per email tra il personale del Hub, come nel primo import; se un collega viene aggiunto dopo, gli elementi modificati da quel momento gli vengono assegnati | D-159 · PROPOSTA AI |
| REQ-SYN-007 | **Stato dell'allineamento** visibile al Super Amministratore: ultimo giro riuscito per sistema, elementi aggiornati, errori; avviso se un sistema non si aggiorna da più di 2 ore | PROPOSTA AI |
| REQ-SYN-008 | **Spegnimento per sistema** (passaggio definitivo al Hub): si spegne con una impostazione; prima dell'ultimo giro si fa un allineamento completo; da quel momento i dati diventano modificabili nel Hub e la fonte è il Hub | PROPOSTA AI |
| REQ-SYN-009 | **Sicurezza:** chiavi API solo sul server (variabili d'ambiente), sola lettura verso AC e ClickUp, richieste distanziate entro i limiti delle API, registro delle letture (quante richieste, quanti elementi) senza dati personali nei log | SECURITY · PROPOSTA AI |
| REQ-SYN-010 | **Aggiornamento immediato** tramite webhook di ActiveCampaign e ClickUp: a ogni modifica la notifica fa rileggere subito l'elemento cambiato; il giro ogni 15 minuti resta come rete di sicurezza | D-164 · **FUTURA**, da approvare |

## AUT — Automazioni (Fase 4 completa) · APPROVATI (D-130)

Perimetro: motore Elsa con editor visuale proprio (D-070); le automazioni le creano e le attivano anche colleghi non tecnici (D-126, D-127); le email automatiche restano in ActiveCampaign, comandate dal Hub (D-125). **PROPOSTA AI** = da confermare con l'approvazione.

| ID | Requisito | Fonte |
|---|---|---|
| REQ-AUT-001 | **Editor visuale** (pagina Automazioni): un blocco di inizio, passi in sequenza, ramificazioni sì/no, **attese** (per un tempo, fino a una data, fino a un evento con tempo massimo), fine. Testi e blocchi in italiano, con il linguaggio del lavoro (pratiche, fasi, opportunità, tag) | D-070, D-126 |
| REQ-AUT-002 | Stati: bozza, attiva, sospesa, archiviata. Ogni modifica di un'automazione attiva crea una **nuova versione**; le esecuzioni già partite finiscono con la versione con cui sono partite | Brief §6.9 · PROPOSTA AI |
| REQ-AUT-003 | **Inizi**: lead creato (per fonte e campagna); opportunità creata, cambio di fase, vinta, persa; pratica creata, cambio di fase, chiusa (per tipo); attività completata; ordine pagato (per prodotto); abbonamento: rinnovo tra N giorni, rinnovo non riuscito, sospeso, scaduto o annullato; call Calendly prenotata, annullata, no-show (per tipo di evento); avvio manuale su una persona dalla sua scheda | D-128, D-129 · PROPOSTA AI |
| REQ-AUT-004 | **Condizioni**: regime, fonte e campagna, prodotto o piano, micro team, commerciale, è cliente o lead, consenso marketing, fase attuale, tag presenti in ActiveCampaign, giorni da una data | PROPOSTA AI |
| REQ-AUT-005 | **Azioni nel Hub**: crea attività (assegnata a commerciale, micro team, persona scelta); assegna il commerciale (a turno o persona scelta); sposta un'opportunità o una pratica di fase; crea una pratica; aggiunge una nota interna; manda una notifica a una persona o a chi ha un ruolo | D-053 · PROPOSTA AI |
| REQ-AUT-006 | **Azioni verso ActiveCampaign**: aggiungi o togli un tag, aggiorna un campo personalizzato, aggiungi o togli da una lista, inserisci il contatto in un'automazione AC. Prima di ogni azione il Hub crea o aggiorna il contatto in AC (email, nome, telefono, consensi) | D-125 |
| REQ-AUT-007 | **Allineamento con ActiveCampaign**: i lead che entrano dal Hub (modulo del sito, manuali) arrivano anche in AC; disiscrizioni e rimbalzi di AC tornano nel Hub (webhook) e aggiornano il consenso; nessun contatto senza consenso entra in liste o automazioni di marketing | D-057, D-125 |
| REQ-AUT-008 | **Calendly**: il Hub riceve prenotazioni, annullamenti e no-show tramite webhook firmato e li collega al contatto o cliente per email; compaiono nella scheda | D-128 |
| REQ-AUT-009 | **Abbonamenti e ordini da WooCommerce** (transitorio, poi Piattaforma): API in sola lettura, webhook dei cambi di stato, riallineamento periodico; dietro un'interfaccia unica. Sblocca anche servizi plus automatici e opportunità vinta all'acquisto | D-129 |
| REQ-AUT-010 | **Protezioni**: simulazione obbligatoria prima di attivare (su chi avrebbe agito nell'ultimo mese e con quali azioni); la stessa automazione agisce su una persona una sola volta per evento; blocco dei cicli tra automazioni; pausa automatica e notifica a chi l'ha creata oltre una soglia di esecuzioni in un'ora; pulsante "Sospendi subito"; attivazioni, modifiche e sospensioni nel registro delle modifiche | D-127 |
| REQ-AUT-011 | **Storico esecuzioni**: per ogni automazione (chi è entrato, a che passo è, errori) e per ogni persona (scheda cliente e opportunità). Errori temporanei ripetuti in automatico; dopo i tentativi notifica a chi l'ha creata | Brief §6.9 · PROPOSTA AI |
| REQ-AUT-012 | **Permessi**: `automations.read` per vedere; `automations.manage` per creare, simulare e attivare, assegnato con i ruoli (non nel ruolo "Personale" di default, come gli invii massivi) | D-126 · PROPOSTA AI |
| REQ-AUT-013 | **Migrazione** delle automazioni AC (D-055), in quest'ordine: (1) quelle che oggi partono da una fase di pipeline AC, che smettono di funzionare quando le pipeline passano al Hub: il Hub manda un tag e l'automazione AC riparte da quel tag; (2) quelle già coperte dal Hub (assegnazioni, notifiche interne, fasi di attivazione): archiviate in AC; (3) le altre una per una con l'utente. PRECOMPILATA RICHIESTA e SCARICATA → "Da ridisegnare" (D-116); risparmio fiscale → archiviate (D-124); partnership → OI-36 | D-055, D-125 · PROPOSTA AI |
| REQ-AUT-014 | **Rinnovi**: il Hub tiene aggiornati in AC i campi con la data del prossimo rinnovo e lo stato dell'abbonamento, così le automazioni AC dei rinnovi continuano a funzionare finché non vengono ridisegnate. Cosa fanno oggi e con quali tempi: da chiarire | D-129 · PROPOSTA AI |

Esclusi da questa fase: testi e invio delle email automatiche nel Hub (restano in AC, D-125); Meta Lead Ads ed eventi di conversione Facebook (fase successiva); punteggio dei lead; test A/B.

### Rinviato alle fasi complete

Meta Lead Ads ed eventi di conversione Facebook; provvigioni (D-067, futuro); funzioni avanzate di progetto (REQ-PRJ-005); editor email a blocchi e automazioni email.

