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

## PRA — Pratiche servizi plus

| ID | Requisito | Fonte |
|---|---|---|
| REQ-PRA-001 | Pratica creata automaticamente dall'ordine WooCommerce di un servizio plus; tipo di servizio dal prodotto | D-011, D-013 |
| REQ-PRA-002 | Tipi di pratica configurabili, ciascuno con le proprie fasi (Servizio plus: Presa in carico → In lavorazione → Evasa; Dichiarazione dei redditi: 6 fasi; altri) | D-013, D-053 |
| REQ-PRA-003 | Assegnata al micro team del cliente; responsabile = commercialista | D-014, D-020 |
| REQ-PRA-004 | Al cambio di commercialista le pratiche aperte passano al nuovo micro team; le evase restano | D-017 |
| REQ-PRA-005 | Avvisi SLA: presa in carico entro 2 gg lavorativi; ferma nella stessa fase oltre 10 gg lavorativi | D-036 |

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

## CRM — Vendita e attivazione

| ID | Requisito | Fonte |
|---|---|---|
| REQ-CRM-001 | Opportunità di vendita: dal lead all'acquisto; l'acquisto chiude l'opportunità come vinta | D-053 |
| REQ-CRM-002 | Regime fiscale come campo dell'opportunità; viste filtrate per regime | D-053 |
| REQ-CRM-003 | Fonte del lead strutturata (canale, campagna, modulo); integrazione Meta Lead Ads e form del sito | D-050 |
| REQ-CRM-004 | Processo di attivazione cliente: affidamento → cambio commercialista o apertura P.IVA → deleghe → operativo; stato cliente visibile in scheda | D-053 |
| REQ-CRM-005 | Migrazione solo di pipeline e automazioni in uso; archivio esportato del resto | D-053 |
