# Registro delle decisioni

> Fonte unica di ciò che è stato deciso. Gli agenti AI **non devono** richiedere di nuovo
> informazioni già presenti qui come "Confermato".
>
> Legenda stato: **CONFERMATO** · **PROPOSTA AI** · **DA DECIDERE** · **ESCLUSO** · **FUTURO**

## Formato

```
### D-NNN — Titolo
- Stato:
- Data:
- Contesto:
- Decisione:
- Alternative considerate:
- Conseguenze:
- Riferimenti: (OI-xx, REQ-xx)
```

---

## Requisiti confermati dal brief iniziale (2026-12-03)

### D-001 — Sistemi da sostituire
- Stato: CONFERMATO
- Decisione: Tidio, ActiveCampaign e ClickUp vengono sostituiti progressivamente. Google Workspace, WordPress/WooCommerce, Gestionale e Piattaforma Consulens restano.

### D-002 — Business Hub solo interno
- Stato: CONFERMATO
- Decisione: Il Hub è usato solo dal personale Consulens. Nessun Customer Hub per partner, nessuna assistenza personalizzata per partner white label.

### D-003 — Assistenza disattivabile per white label
- Stato: CONFERMATO
- Decisione: Live chat e ticketing disattivati nelle versioni white label, sia in UI sia nelle autorizzazioni backend, con isolamento dati e accessi.

### D-004 — Migrazione progressiva
- Stato: CONFERMATO
- Decisione: Il Hub nasce come aggregatore; i software esistenti continuano a funzionare finché ciascun modulo non è collaudato. Ordine delle fasi modificabile.

### D-005 — Architettura modulare, no microservizi superflui
- Stato: CONFERMATO

### D-006 — Metodo di lavoro
- Stato: CONFERMATO
- Decisione: Analisi prima dello sviluppo; una domanda principale alla volta; wireframe/mockup approvati prima delle UI principali; codice AI revisionato e collaudato prima del rilascio.

---

### D-008 — Repository della Piattaforma
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: la Piattaforma Consulens è il repo `~/Desktop/coding/ConsulensNew` (GitHub `Goodware-Systems/ConsulensNew`). Gli altri repo locali (ConsulensHr, ConsulensPartner, consulens-woofattura…) non sono rilevanti per il Hub.
- Riferimenti: ARCHITECTURE §1

### D-009 — Repository del Gestionale
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: il Gestionale è il repo `Goodware-Systems/GestionaleConsulens` (clonato in `~/Desktop/coding/GestionaleConsulens`, branch `master2`), che contiene anche `GestionaleUnsicWeb` e `WidgetServerFirma`.
- Riferimenti: ARCHITECTURE §1

### D-010 — Uso attuale di pratiche e pipeline "SERVIZI PLUS"
- Stato: CONFERMATO (descrizione dell'as-is)
- Data: 2026-12-03
- Contesto: OI-23.
- Fatti:
  - Quando un cliente acquista un **servizio plus** su WooCommerce, in ActiveCampaign viene creata un'**offerta (deal) nella pipeline "SERVIZI PLUS"** sul contatto con la stessa email usata per l'acquisto (stessa email di abbonamento e servizi).
  - L'**avanzamento operativo** del servizio è tracciato tramite le **fasi della pipeline** e **tutte le note** sono scritte sull'offerta in ActiveCampaign.
  - Le **pratiche del gestionale** vengono aperte automaticamente in corrispondenza, ma **oggi non sono usate** dal team operativo.
- Conseguenza: la pipeline AC svolge oggi il ruolo di **strumento operativo di erogazione** (post-vendita), non solo commerciale. L'email è la chiave di collegamento tra WooCommerce, AC e Piattaforma.

### D-011 — Separare opportunità commerciale e pratica di erogazione
- Stato: CONFERMATO (assorbita ed estesa da D-053)
- Data: 2026-12-03
- Proposta: nel Hub due oggetti distinti:
  - **Opportunità** (CRM, pre-vendita): lead → trattativa → vinta/persa.
  - **Pratica** (erogazione, post-vendita): nasce automaticamente dall'ordine WooCommerce di un servizio plus, ha un **flusso a fasi per tipo di servizio**, operatore/team assegnato, scadenze, note, task, allegati, storico; visibile nella scheda cliente e collegabile ai ticket.
- Motivo: oggi la stessa pipeline AC mescola vendita ed erogazione; separarle permette SLA, carichi di lavoro e automazioni corretti.
- Alternative: (a) replicare il modello AC (pipeline unica); (b) riattivare le pratiche del gestionale desktop.
- Da decidere: se le tabelle `Pratiche`/`FlussiLavorazione` del gestionale vengono migrate nel Hub e dismesse.

### D-012 — Struttura attuale della pipeline "SERVIZI PLUS" (da screenshot)
- Stato: CONFERMATO (as-is, da screenshot del 2026-12-03)
- Fasi visibili: **PRESA IN CARICO** (26 offerte aperte) → **IN LAVORAZIONE** (11) → **EVASA** (17). Eventuali fasi successive non visibili.
- Le fasi sono **uguali per tutti i servizi**; il titolo dell'offerta è il nome del servizio.
- Servizi osservati: Variazione CCIAA; Iscrizione CCIAA; Iscrizione CCIAA + SCIA; Variazione/Integrazione codice ATECO AdE (ditta individuale); Iscrizione INAIL; Ravvedimento operoso F24; Servizio Civis modifica delega F24; Variazioni dichiarazione dei redditi e rateizzo F24; Conferma credito dichiarazione dei redditi.
- Osservazioni:
  - Titoli non uniformi per lo stesso servizio ("Pratiche CCIAA", "Pratiche in CCIAA", "Pratiche Variazione CCIAA") → reportistica per servizio inaffidabile.
  - Valore offerta incoerente (€0 / €100) → non utilizzabile per fatturato.
  - 20 offerte su 26 in "Presa in carico" hanno **task scaduti da 3–5 mesi**: nessun controllo efficace su ritardi e scadenze.
  - La maggior parte delle offerte non ha task: i passi reali sono probabilmente nelle note.

### D-013 — Fasi delle pratiche
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione (precisata da D-053: fasi configurabili per tipo di pratica): le pratiche dei servizi plus hanno **tre fasi uguali per tutti i servizi plus**: Presa in carico → In lavorazione → Evasa. Nessun flusso specifico per servizio.
- Conseguenze: il tipo di servizio è un attributo della pratica (derivato dal prodotto WooCommerce), non determina le fasi.
- Futuro (non confermato): checklist facoltative per tipo di servizio, se emergerà il bisogno.

### D-014 — Assegnazione delle pratiche
- Stato: CONFERMATO (as-is e regola)
- Data: 2026-12-03
- Decisione: la pratica è assegnata al **commercialista assegnato al cliente**. Oggi è un campo sia del contatto sia dell'offerta in ActiveCampaign.
- Nota: la Piattaforma ha una propria assegnazione 1:1 cliente → consulente (`AssegnazioniConsulente`, default al consulente principale alla registrazione), **non sincronizzata** con il campo AC (`ActiveCampaignService` non invia il consulente). Vedi OI-25.

### D-015 — Aggiornamento attuale del commercialista assegnato
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatti: l'assegnazione o il cambio del commercialista viene fatto **a mano in due posti**: campo personalizzato in ActiveCampaign e pannello amministratore della Piattaforma.

### D-016 — Fonte autorevole del commercialista assegnato
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: fonte unica = **Piattaforma (`AssegnazioniConsulente`)**, perché governa già i permessi di visibilità dei consulenti. Il Hub mostra e modifica l'assegnazione scrivendo sulla Piattaforma; il campo AC viene aggiornato automaticamente fino alla dismissione di AC; le pratiche aperte seguono il nuovo assegnatario secondo regola da definire.
- Alternativa scartata: il Hub come fonte (più accoppiamento, modifiche alla Piattaforma).
- Ogni cambio di assegnazione è registrato nell'audit log (chi, quando, da → a).
- Regola sulle pratiche aperte: vedi D-017.

### D-017 — Pratiche aperte al cambio di commercialista
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: quando cambia il commercialista assegnato a un cliente, **tutte le sue pratiche aperte passano automaticamente al nuovo commercialista**. Le pratiche evase restano attribuite a chi le ha lavorate (storico invariato).
- Comportamento proposto (PROPOSTA AI, da confermare insieme ai task): notifica al nuovo assegnatario con l'elenco delle pratiche ricevute; riassegnazione registrata nello storico della pratica e nell'audit log; riassegnazione massiva possibile quando un dipendente lascia l'azienda.

### D-018 — Struttura organizzativa interna
- Stato: CONFERMATO
- Data: 2026-12-03
- Team:
  1. **Team Operativo** — commercialisti e tax analyst, organizzati in **micro team** (coppie commercialista + tax analyst).
  2. **Team Marketing e Supporto**
  3. **Amministrativo**
  4. **Commerciale**
- Da chiarire: numero di persone per team; ruolo del tax analyst rispetto a clienti e pratiche; eventuali collaboratori esterni.

### D-019 — Il cliente appartiene al micro team
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: il cliente è di fatto seguito dal **micro team** (commercialista + tax analyst), non dal solo commercialista.

### D-020 — Modello di assegnazione al micro team
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione:
  - La **Piattaforma resta fonte del commercialista assegnato** (D-016, invariata).
  - La **composizione dei micro team** (quale tax analyst lavora con quale commercialista) è un dato organizzativo interno, gestito nel **Business Hub**.
  - Il micro team del cliente si **ricava**: cliente → commercialista (Piattaforma) → micro team (Hub). Nessun secondo campo da tenere allineato.
  - Pratiche, ticket e attività del cliente sono **visibili e lavorabili da tutto il micro team**; il commercialista resta il **responsabile**, chiunque dei due può prendere in carico.
  - D-017 si applica al micro team: cambiando commercialista, le pratiche aperte passano al nuovo micro team.
- Da verificare: il tax analyst oggi vede in Piattaforma i clienti del suo commercialista? (`AssegnazioniConsulente` è 1:1 cliente → consulente.)

### D-021 — Accesso attuale dei tax analyst alla Piattaforma
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatti: i tax analyst usano **l'account del commercialista** del loro micro team per accedere alla Piattaforma. Vedi OI-26.

### D-022 — Dove risiede la composizione dei micro team
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: **opzione A** — la composizione dei micro team è gestita nel **Business Hub** (conferma D-020) e **copiata automaticamente nella Piattaforma** per i controlli di accesso.
- Alternativa scartata: B (composizione nella Piattaforma).
- Requisiti conseguenti (PROPOSTA AI, da confermare in SECURITY/INTEGRATIONS):
  - Copia affidabile: evento registrato nella stessa transazione della modifica (outbox), invio idempotente con tentativi automatici.
  - **Revoche prioritarie**: la rimozione di una persona da un micro team deve arrivare in Piattaforma entro pochi secondi; se la copia fallisce, allarme agli amministratori.
  - Riconciliazione periodica Hub ↔ Piattaforma con segnalazione delle differenze.
  - Se il Hub non è raggiungibile, la Piattaforma usa l'ultima composizione ricevuta.

### D-023 — Autenticazione del personale nel Business Hub
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: tutto il personale (quattro team ed eventuali collaboratori) accede al Hub con il **proprio account Google Workspace aziendale** (OpenID Connect). Nessuna password gestita dal Hub.
- Conseguenze (PROPOSTA AI): accesso consentito solo al dominio aziendale e solo a utenti abilitati nel Hub; la disattivazione dell'account Google revoca l'accesso; ruoli e permessi restano gestiti nel Hub; verifica in due passaggi da imporre lato Google Workspace.

### D-024 — Visibilità dei dati nel Business Hub
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: **tutto il personale vede tutti i dati di tutti i clienti** (fiscali, pratiche, pagamenti, assistenza, CRM, attività), indipendentemente da team e micro team.
- Nota: diverso dalla Piattaforma, dove un consulente vede solo i clienti assegnati; il micro team (D-020) nel Hub determina responsabilità e assegnazioni, non la visibilità.

### D-025 — Tutele associate alla visibilità totale
- Stato: CONFERMATO (parzialmente)
- Data: 2026-12-03
- Confermato:
  1. **Registro degli accessi** ai dati sensibili (apertura scheda fiscale, documenti, download): chi, quando, cosa.
  3. **Permessi granulari presenti nel modello**, configurati inizialmente come "tutti vedono tutto e possono fare tutto": restringere in futuro è configurazione, non sviluppo.
- Respinto:
  2. Esportazioni massive e funzioni di amministrazione **non sono riservate**: tutto il personale può esportare e amministrare.
- Rischio residuo accettato: vedi OI-27.
- Vincolo tecnico (PROPOSTA AI, coerente con le regole del progetto): l'audit log registra anche esportazioni e azioni di amministrazione e **non può essere disattivato né cancellato** dall'interfaccia, da nessun utente.

### D-026 — Flusso attuale di assistenza e priorità della scheda cliente
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Flusso di oggi quando un cliente scrive (Tidio, ticket o live chat):
  1. Stato abbonamento e acquisti → **WooCommerce**
  2. Comunicazioni precedenti → **note di ActiveCampaign** (contatto e offerte)
  3. Altri ticket/chat aperti → **Tidio**
  4. Profilo fiscale (regime, ATECO, dati fiscali) → **Piattaforma**
- Conseguenza (confermata e dettagliata in D-030): la prima versione della scheda cliente mostra in una sola schermata:
  - intestazione: anagrafica, commercialista e micro team, **stato abbonamento**;
  - **profilo fiscale**: regime, ATECO, forma giuridica, dati fiscali (dalla Piattaforma);
  - **acquisti** (ordini e abbonamenti; letti dalle copie WooCommerce già presenti nella Piattaforma, con eventuale lettura diretta da WooCommerce);
  - **cronologia unificata** delle comunicazioni: note AC + conversazioni Tidio;
  - **ticket e chat aperti** e **pratiche aperte**.

### D-027 — Piano Tidio attuale
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatto: piano **Growth**. Secondo la documentazione Tidio l'OpenAPI (conversazioni/ticket) è riservata a Plus/Premium, ma nell'account (Sviluppatore → Tidio APIs) è stato possibile **generare le credenziali API**. Gli endpoint effettivamente utilizzabili (conversazioni, ticket, contatti) vanno verificati con una prova tecnica prima dello sviluppo. Le credenziali non vanno mai scritte in chat, nel codice o nei documenti.

### D-028 — Conversazioni Tidio nella Fase 1
- Stato: **CONFERMATO — opzione A** (2026-12-03, dopo la prova tecnica)
- Decisione:
  - **Fase 1**: la scheda cliente **non** mostra conversazioni e ticket Tidio; la cronologia contiene note AC, pagamenti, pratiche ed eventi di sistema. Il riquadro "Ticket e chat aperti" compare dalla Fase 2.
  - **Fase 2 (passaggio)**: si attiva il piano **Tidio Plus per un solo mese**, si importa tutto lo storico via OpenAPI (D-042), poi si disdice Tidio. *(Superato da D-112: niente Plus, storico da CSV delle chat e Gmail.)*
  - Alternative scartate: Plus subito (costo fino alla dismissione); export manuale su Growth (probabilmente incompleto per i ticket).
- Proposta originale:
- Data: 2026-12-03
- Proposta: la scheda cliente della Fase 1 mostra in **sola lettura** conversazioni e ticket Tidio tramite API, se la prova tecnica conferma l'accesso agli endpoint sul piano Growth. In caso contrario si torna all'opzione "niente Tidio nella Fase 1 + sostituzione anticipata".
- Tidio resta comunque il primo sistema da sostituire (ROADMAP).
- Esito prova tecnica (2026-12-03): **HTTP 403** su tutti gli endpoint con il piano Growth. La condizione della proposta non è soddisfatta (vedi OI-28).

### D-029 — Pagamenti degli abbonamenti
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatto: i clienti pagano tramite **WooCommerce con gateway Stripe**. Fonte autorevole di ordini, abbonamenti e stato dei rinnovi: **WooCommerce** (pagamento effettivo: Stripe).
- Rinnovi e pagamenti falliti gestiti da **WooCommerce Subscriptions** (tentativi automatici ed email al cliente; l'abbonamento passa in stato "in sospeso" se il pagamento non riesce).
- Alcuni clienti pagano con **bonifico**: l'ordine viene segnato **manualmente come completato** in WooCommerce. Il Hub legge comunque lo stato da WooCommerce.
- Pagamento fallito: il cliente riceve l'email automatica di WooCommerce/Stripe; inoltre il **personale lo contatta manualmente via Tidio** per chiedere di pagare (processo manuale, non tracciato in modo strutturato).
- PROPOSTA AI (da decidere con le automazioni): segnalazione degli abbonamenti in sospeso nella scheda cliente e in una vista dedicata; eventuale attività automatica all'Amministrativo o promemoria al cliente dopo N giorni.
- FUTURO (idea AI): riconoscimento automatico dei bonifici in entrata sul conto Consulens, sfruttando le integrazioni bancarie già presenti (FlowPay/Fabrick).

### D-030 — Contenuto della scheda cliente v1 (Fase 1)
- Stato: **CONFERMATO** (wireframe approvato il 2026-12-03)
- Data: 2026-12-03
- Wireframe: canvas "Consulens Business Hub – Wireframe Fase 1" (https://claude.ai/artifact/WqZHepRjaGTqCirSRnVLEX), tavole Scheda cliente, Ricerca globale, Centro notifiche.
- Struttura generale del Hub: menu laterale (moduli delle fasi successive visibili ma marcati con la fase), barra superiore con ricerca globale (Ctrl K), campanella notifiche, menu utente.
- Scheda cliente, sezioni:
  1. **Intestazione**: anagrafica (nome, email, telefono, P.IVA, cliente dal), stato del cliente, stato abbonamento (evidenza di rinnovo fallito/in sospeso/scaduto), tag (regime, fonte, servizi), **micro team** (commercialista + tax analyst) con azione "Cambia commercialista" (D-016); azioni rapide (nuova nota, apri in Piattaforma, apri ordini WooCommerce; avvia chat dalla Fase 2).
  2. **Avviso in evidenza** per rinnovo fallito, con azione "Registra contatto" (D-029).
  3. **Abbonamento**: piano, stato, prossimo rinnovo, metodo di pagamento, tentativi di addebito, ticket videocall disponibili.
  4. **Profilo fiscale** (Piattaforma): regime, forma giuridica, ATECO, inizio attività, cassa previdenziale, stato deleghe.
  5. **Acquisti e pagamenti** (WooCommerce): data, prodotto, importo, metodo (carta/bonifico), stato.
  6. **Pratiche aperte** e **ticket/chat aperti** (questi ultimi dalla Fase 2: in Fase 1 non disponibili, D-028).
  7. **Cronologia unificata** con filtri (Tutto, Note, Conversazioni, Pagamenti, Pratiche): note AC importate, conversazioni, eventi di pagamento, cambi di fase delle pratiche, eventi di sistema (es. assegnazione commercialista).
  8. Indicazione che l'accesso alla scheda è registrato nel registro accessi (D-025).
- Ricerca globale: per nome, email, telefono, codice fiscale, P.IVA, numero ordine; risultati raggruppati per Clienti, Ordini, Ticket e chat, Pratiche, con filtri e navigazione da tastiera.
- Centro notifiche: pannello laterale con schede Tutte / Non lette / Menzioni, "segna tutte come lette", collegamento alle preferenze (Hub + email, D-072). Esempi di notifiche Fase 1: rinnovo fallito, menzione in nota, errore di sincronizzazione micro team, cambio commercialista.
- Conseguenze: REQ-CLI-001…010 e REQ-HUB-001…003 in `REQUIREMENTS.md`; sezione "Wireframe approvati" in `UI_UX_GUIDELINES.md`.

### D-031 — Canali di assistenza attuali
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Canali in ingresso:
  1. **Chat dentro la Piattaforma** (clienti autenticati, `NORM_USER`)
  2. **Chat sul sito pubblico** (WordPress; visitatori anonimi/prospect)
  3. **Ticket email di Tidio**
  4. **Email a `assistenza@consulens.online`**
- Nessun canale social (Messenger, Instagram, WhatsApp). Volumi mensili non ancora forniti.
- Le email ad `assistenza@` sono **inoltrate automaticamente a Tidio** e la risposta parte da Tidio. Al passaggio al Hub: l'inoltro viene sostituito dalla lettura diretta della casella via Gmail API (tipo di casella — utente o gruppo — da verificare in fase tecnica), con periodo di doppia ricezione per evitare perdite.
- Conseguenza (PROPOSTA AI): il Customer Care del Hub deve coprire widget autenticato in Piattaforma, widget pubblico sul sito con raccolta lead, ed **email-to-ticket** sulla casella di assistenza (Gmail API), con risposte inviate dalla stessa casella.

### D-032 — Primo livello di assistenza
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: tutte le chat e i ticket arrivano al **team Marketing e Supporto** (primo livello), che risponde sempre per primo. Solo le **domande fiscali** vengono inoltrate al **commercialista** (micro team) del cliente (secondo livello).
- Inoltro: vedi D-033.

### D-033 — Passaggio al commercialista e comunicazione interna sui ticket (as-is)
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatti:
  - Il supporto **assegna la conversazione al commercialista in Tidio**; il commercialista **risponde direttamente al cliente**.
  - Precisazioni per il collega: **nota interna in Tidio**.
  - Se supporto e commercialista devono discutere tra loro: **creano un task in ClickUp** e ne parlano nei commenti.
- Problema: la discussione interna su un caso sta in ClickUp, separata dalla conversazione in Tidio e dalla scheda cliente.

### D-034 — Discussione interna direttamente sul ticket
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione:
  - Nel ticket/conversazione del Hub: **note interne con menzioni** (@commercialista, @tax analyst) e notifica al menzionato; le note non sono mai visibili al cliente.
  - Discussione interna e conversazione con il cliente nello **stesso posto**, entrambe visibili nella cronologia della scheda cliente.
  - Il **task collegato** si crea dal ticket solo quando c'è lavoro da svolgere con scadenza (non per parlarsi); il task resta collegato a ticket e cliente.
  - Assegnazione al commercialista = assegnazione al micro team (D-020).

### D-035 — Orari di assistenza e comportamento fuori orario
- Stato: CONFERMATO (as-is e regola)
- Data: 2026-12-03
- Orario: **lunedì–venerdì, 9:00–17:30**.
- Fuori orario / nessun operatore in chat: messaggio automatico "siamo chiusi, ti rispondiamo prima possibile", con richiesta di lasciare email e messaggio → si apre un ticket.
- Miglioramenti (PROPOSTA AI):
  - Clienti autenticati in Piattaforma: **nessuna richiesta di email** (identità già nota); la conversazione diventa ticket automaticamente.
  - Sito pubblico: richiesta email (e consenso privacy) prima di aprire il ticket; il contatto diventa lead.
  - Calendario **festività** configurabile; tempi di risposta (SLA) calcolati solo in orario lavorativo.

### D-036 — Obiettivi sui tempi di risposta (SLA)
- Stato: CONFERMATO
- Data: 2026-12-03
- As-is: **nessun obiettivo** definito.
- Proposta: valori iniziali **misurati e mostrati, non bloccanti** (avvisi solo al superamento), calcolati in orario lavorativo (D-035); revisione dopo 2–3 mesi di dati reali.

| Indicatore | Obiettivo iniziale | Al superamento |
|---|---|---|
| Chat: prima risposta | 5 minuti | evidenza in coda |
| Ticket/email: prima risposta | 4 ore lavorative | avviso al team Supporto |
| Domanda fiscale (2° livello): risposta del micro team | 2 giorni lavorativi | avviso al micro team |
| Pratica: presa in carico → in lavorazione | 2 giorni lavorativi | avviso al micro team |
| Pratica ferma nella stessa fase | 10 giorni lavorativi | avviso al micro team e segnalazione in dashboard |

### D-037 — Categorie delle richieste di assistenza
- Stato: CONFERMATO (categorie e collegamenti) · instradamento rigido RESPINTO (vedi D-038)
- Data: 2026-12-03
- Categorie confermate: **Abbonamenti e pagamenti**, **Fatturazione**, **Piattaforma** (uso/problemi tecnici), **Domande fiscali**, **Consigli sull'attività**.
- Proposta di instradamento e collegamenti:

| Categoria | Gestita da | Collegabile a |
|---|---|---|
| Abbonamenti e pagamenti | Supporto (con Amministrativo se serve) | Abbonamento/ordine WooCommerce |
| Fatturazione | Supporto | Fattura in Piattaforma (n. documento, esito SDI) |
| Piattaforma | Supporto → **sviluppo** per i bug | Segnalazione tecnica (schermata, errore) |
| Domande fiscali | Micro team (2° livello) | F24, dichiarazione, delega, pratica |
| Consigli sull'attività | Micro team; possibile **opportunità commerciale** (servizio plus / consulenza a pagamento) | Opportunità CRM |

- La colonna "Gestita da" è solo un **default configurabile**, non un vincolo: chiunque può gestire qualsiasi categoria (D-038).

### D-038 — Nessun vincolo di competenza; configurazione da super amministratore
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione:
  - **Tutti possono gestire tutto**: nessuna categoria è riservata a un team; assegnazioni e passaggi sono liberi (D-032 resta la prassi abituale, non un blocco).
  - Deve esistere un **account/ruolo Super Amministratore** da cui configurare tutto senza sviluppo: categorie, regole di assegnazione predefinite, orari e festività, SLA, risposte predefinite, team e micro team, utenti, integrazioni, automazioni.
- Conseguenza: ogni regola di instradamento è **configurazione**, mai codice.

### D-039 — Funzionalità Tidio usate e proposta per quelle non usate
- Stato: CONFERMATO
- Data: 2026-12-03
- Usate oggi: **live chat**, **ticket email**, **risposte predefinite**, **tag sulle conversazioni**.
- Non usate: chatbot/Flows, Lyro (AI), valutazione dell'assistenza, statistiche Tidio.
- Decisione:
  - **Includere** statistiche di assistenza (servono già per misurare gli SLA, D-036) e una **valutazione semplice** a fine conversazione (1–5 o pollice su/giù, facoltativa).
  - **Escludere** chatbot/Flows.
  - **Futuro**: assistente AI e knowledge base (richiedono analisi privacy, OI-13).

### D-040 — Chat assente nel white label UNSIC (as-is)
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatto: i clienti dell'istanza UNSIC **non vedono** la chat Tidio.
- Requisito (coerente con D-003): il widget di assistenza del Hub si attiva solo con un'impostazione esplicita dell'istanza (`Modules:Support:Enabled`, default **disattivato**); il backend del Hub rifiuta richieste provenienti da istanze diverse da Consulens.

### D-041 — Database separato per il white label
- Stato: CONFERMATO
- Data: 2026-12-03
- Fatto: l'istanza UNSIC usa un **database separato** da quello di Consulens.
- Regola: il Business Hub si collega **solo** ai database Consulens; nessuna connessione, credenziale o integrazione verso database o istanze white label. Ogni nuovo partner white label dovrà seguire lo stesso schema (DB separato).

### D-042 — Storico Tidio da migrare
- **Superata da D-109** (lo storico si legge da una pagina apposita, non si importa nel Hub).
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: alla dismissione di Tidio si importa **tutto lo storico** delle conversazioni e dei ticket nel Hub, collegato ai clienti (match per email; i non riconosciuti restano come contatti/lead).
- Politica di conservazione: esistente, vedi D-069.

### D-043 — Uso attuale di ClickUp
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Usi:
  1. **Progetti interni**: sviluppo della Piattaforma, marketing.
  2. **Compiti personali e promemoria**.
  3. **Comunicazione tra team diversi**.
  4. **Gestione task e stato di avanzamento dei progetti**.
  5. Discussione interna sui casi di assistenza (sostituita da D-034).
- Da valutare (PROPOSTA AI successiva): se lo sviluppo software della Piattaforma debba restare nel Hub o passare a strumenti di sviluppo già in uso (GitHub Issues/Projects), dato che il codice è su GitHub.

### D-044 — Funzionalità ClickUp usate
- Stato: CONFERMATO (as-is, dichiarazione dell'utente)
- Data: 2026-12-03
- Fatto: vengono usate **tutte** le funzionalità elencate: gerarchia spazi/cartelle/liste; viste elenco, kanban, calendario, tabella, Gantt; stati personalizzati; sotto-attività e checklist; ricorrenze; dipendenze; campi personalizzati; tracciamento tempo; commenti e menzioni; chat; dashboard e obiettivi; modelli; automazioni.

### D-045 — Strategia di sostituzione di ClickUp
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: **Opzione A — ricostruire nel Hub tutte le funzionalità ClickUp usate** (D-044): gerarchia, tutte le viste incluso Gantt, stati personalizzati, sotto-attività/checklist, ricorrenze, dipendenze, campi personalizzati, tracciamento tempo, commenti/menzioni, chat, dashboard/obiettivi, modelli, automazioni.
- Alternative scartate: B (divisione per tipo di lavoro), C (strumento open source esterno).
- Conseguenze (PROPOSTA AI):
  - Resta la fase più ampia: sviluppo **per rilasci incrementali** (prima attività operative collegate ai clienti, poi progetti, viste avanzate, Gantt/dipendenze/obiettivi/tempo), con ClickUp attivo fino al collaudo completo.
  - Uso di librerie mature per i componenti complessi (Gantt, calendario, kanban, editor di testo), con verifica delle licenze.
  - Rischio accettato: OI-29.

### D-046 — Struttura attuale di ClickUp
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Struttura: **uno spazio per ogni team**; nello spazio **Operativo** **una cartella per ogni micro team**; inoltre **alcuni spazi condivisi tra più team** (progetti/argomenti trasversali).
- Conseguenza: gli spazi devono poter avere membri di team diversi (permessi per spazio configurabili, default aperti come da D-024).
- Proposta (PROPOSTA AI): nel Hub le cartelle dei micro team sono **create e aggiornate automaticamente** dai micro team definiti in organizzazione (D-020), non a mano.
- Da chiarire: liste dentro le cartelle dei micro team e struttura degli altri spazi.

### D-047 — Collegamento attività ↔ cliente
- Stato: CONFERMATO (as-is) · PROPOSTA AI (to-be)
- Data: 2026-12-03
- As-is: il cliente è identificato scrivendo la sua **email nel titolo o nella descrizione** del task ClickUp (testo libero, nessun collegamento strutturato).
- Proposta:
  - Nel Hub ogni attività ha un **campo cliente strutturato** (ricerca per nome, email, P.IVA, CF); l'attività compare nella scheda cliente.
  - Attività create da ticket/pratica ereditano automaticamente il cliente.
  - **Migrazione**: estrazione automatica delle email da titolo e descrizione per collegare i task ai clienti; i task con email non riconosciuta o assente finiscono in un report da verificare a mano.

### D-048 — Natura delle attività
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatto: **nessuna attività ricorrente** configurata; le attività sono **periodiche** (legate a periodi/scadenze) e **richieste spot**, create a mano.
- Nota: la funzione "ricorrenze" resta nel perimetro (D-045) ma non è prioritaria.
- Per i periodi (es. dichiarazione dei redditi) si crea **un'attività per ogni cliente** interessato, a mano.
- Creazione massiva da modello: esclusa (D-049).

### D-049 — Creazione massiva di attività periodiche
- Stato: ESCLUSO (l'utente non ne ha bisogno, 2026-12-03)
- Data: 2026-12-03
- Proposta: funzione "Campagna di attività":
  1. si sceglie un **modello** (titolo, descrizione, checklist, scadenza, campi);
  2. si filtrano i clienti (regime fiscale, forma giuridica, abbonamento attivo/tipo, micro team, tag);
  3. **anteprima** dell'elenco con esclusioni manuali;
  4. creazione di **un'attività per cliente**, collegata al cliente e assegnata al suo micro team;
  5. vista di avanzamento della campagna (quante completate, in ritardo, per micro team).
- Idempotenza: rilanciare la stessa campagna non duplica le attività dei clienti già inclusi; i nuovi clienti che rientrano nel filtro si possono aggiungere.

### D-050 — Pipeline ActiveCampaign esistenti
- Stato: CONFERMATO (as-is, parziale)
- Data: 2026-12-03
- Pipeline: **SERVIZI PLUS** (erogazione, D-010), **pipeline per regime fiscale**, **pipeline per micro team**.
- Fonti dei lead: **campagne Facebook e Instagram** e **form sul sito web**.
- Da chiarire: cosa rappresenta un'offerta nelle pipeline per regime e per micro team, e le loro fasi.
- Le campagne Meta usano il **modulo interno (Lead Ads)**: il lead compila i dati su Facebook/Instagram. Integrazione necessaria: Meta Lead Ads (webhook `leadgen` + Graph API), con mappatura campagna/modulo → fonte.
- Requisito (PROPOSTA AI): ogni lead registra la **fonte** (canale, campagna, form) per misurare le conversioni per campagna.

### D-051 — Struttura della pipeline per regime (es. "Forfettario", da screenshot)
- Stato: CONFERMATO (as-is, parziale)
- Data: 2026-12-03
- Fasi visibili: **Lead da contattare** (126 offerte, ~31.500 €) → **In contatto** (208, ~38.000 €) → **€ Abbonamento acquistato** (10) → **Affidamento** (7) → **Cambio commercialista in corso** (26) → (altre fasi non visibili).
- Il titolo dell'offerta indica **fonte/campagna** (es. "REGIME FORFETTARIO LUG26", "PROMO 197€ FORFETTARIO MAR25", "PAGINA CONTATTI SITO", "LEAD HOME / PREZZI", "PROMO … BLACKFRIDAY24").
- Uso di "azione successiva" (es. "Chiamare") e task con scadenza.
- Osservazioni:
  - La stessa pipeline unisce **vendita** (lead → contatto → acquisto) e **attivazione del cliente** (affidamento → cambio commercialista).
  - Fonte/campagna scritta nel **titolo** → statistiche per campagna non affidabili.
  - Offerte e task scaduti da 1–2 anni ancora aperti (es. promo Black Friday 2024): mancano regole di chiusura per lead inattivi; i valori della pipeline (~70.000 €) sono gonfiati.
  - Valore offerta incoerente (297 € / 0 €).
- **Automazioni per fase**: all'ingresso in ogni fase partono task, email di notifica interne, note sull'offerta ed email al cliente (dettaglio da raccogliere → AUTOMATION_ENGINE).

### D-052 — Analisi ActiveCampaign via API (sintesi)
- Stato: CONFERMATO (as-is, dati letti via API il 2026-12-03) — dettaglio in `AC_INVENTORY.md`
- Numeri: 28.723 contatti, 18 utenti, 244 tag, 113 campi contatto (molti duplicati: Nome/first_name, phone/Cellulare…), 13 campi offerta, 31 liste, 6 form, **28 pipeline**, **182 automazioni** (125 attive).
- Le pipeline coprono **sei tipi di processo diversi**:
  1. **Vendita + attivazione cliente per regime** (Forfettario, Semplificato, Ordinario): lead → contatto → acquisto → affidamento → cambio commercialista / apertura P.IVA → deleghe → **operativa**. I clienti attivi restano come offerte aperte nelle fasi finali (es. Forfettario: 620 "cambio commercialista effettuato", 569 "P.IVA operativa"); quasi nessuna offerta segnata "vinta" (2), 18.822 "perse".
  2. **Erogazione servizi**: SERVIZI PLUS (+ copia per un team), **DICHIARAZIONE DEI REDDITI 2026** (questionario firmato → delega firmata → precompilata richiesta → scaricata → in lavorazione → evasa; 882 evase).
  3. **Linea Credito d'imposta "Investimenti Mezzogiorno"** e affini (CIM, Industria 4.0, intermediari): processo di vendita e pratica con mandato, libro cespiti, richiesta AdE.
  4. **Consulenza/Risparmio fiscale** e report.
  5. **Partnership**: influencer, affiliati online/offline, ordini professionali, partner, agenzie plugin.
  6. **Prove prodotto**: plugin WooCommerce, Revolut.
  Inoltre pipeline **per micro team** (Forfettario | [persona]) **senza offerte aperte**, pipeline di test e copie.
- Automazioni principali per volume: assegnazione consulente commerciale; iscrizione da form Facebook; double opt-in newsletter; **invio eventi di conversione a Facebook**; notifica nuovo acquisto; sollecito lettera d'incarico OTP; gestione servizi plus; **rinnovi abbonamenti per regime**; automazioni di fase del ciclo cliente; flusso dichiarazione dei redditi; prenotazione call (deleghe, pre-apertura P.IVA).
- Molte automazioni attive sono legate a iniziative concluse (webinar 2022–2023, campagne passate) o a test.
- Sicurezza: la chiave API di ActiveCampaign è salvata in `appsettings.json` del repo della Piattaforma (OI-30).

### D-053 — Tre processi distinti nel Hub (revisione di D-011 e D-013)
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione:
  1. **Vendita** (CRM): lead → in contatto → … → **acquisto = opportunità vinta** (chiusa). Il regime è un campo dell'opportunità; viste filtrate per regime invece di una pipeline per regime. Fonte/campagna in campi strutturati.
  2. **Attivazione cliente (onboarding)**: parte con l'acquisto; fasi affidamento → cambio commercialista *oppure* apertura P.IVA → deleghe → operativo. Termina quando il cliente è operativo: lo **stato del cliente** si legge nella scheda, non come offerta aperta per sempre.
  3. **Pratiche di erogazione** con **tipi di pratica configurabili**, ognuno con le proprie fasi: Servizio plus (3 fasi, D-013), Dichiarazione dei redditi (6 fasi), Credito d'imposta, ecc.
     (2026-12-15: il credito d'imposta è escluso, D-114.)
- Conseguenze: D-013 resta valida per i servizi plus; le fasi diventano configurabili per tipo di pratica. Le pipeline per micro team non servono più (assegnazione derivata, D-020).
- Migrazione: si portano solo pipeline e automazioni in uso, il resto viene archiviato (esportato) senza ricostruirlo.

### D-054 — Linee di business attive
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: **tutte e sei** le linee sono attive e vanno gestite nel Hub: (1) vendita e attivazione per regime; (2) servizi plus e dichiarazione dei redditi; (3) credito d'imposta "Investimenti Mezzogiorno" con intermediari; (4) consulenza/report risparmio fiscale; (5) partnership (influencer, affiliati, ordini professionali, agenzie); (6) prove prodotto (plugin WooCommerce, Revolut).
- 2026-12-15: la linea (3) credito d'imposta **non serve più** e non entra nel Hub (D-114).

### D-055 — Criterio di migrazione delle automazioni AC
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: si ricostruiscono nel Hub solo le automazioni **attive che servono le sei linee (D-054)** e quelle trasversali (ingresso lead da form e Meta, assegnazione consulente commerciale, double opt-in, eventi di conversione Facebook, notifica acquisto, rinnovi per regime, solleciti lettera d'incarico, prenotazione call). Escluse e archiviate: automazioni di webinar ed eventi conclusi (2022–2023), campagne passate, test, copie, automazioni legate alle pipeline per micro team. L'elenco finale "migra / archivia" è in `AC_AUTOMATIONS_MIGRATION.md`, da validare dall'utente.
- 2026-12-03: le automazioni 2022–2023 di guide, call center, notifiche CIM e campagne risparmio fiscale **non sono più in uso** → archiviate.

### D-056 — Volumi e tipi di email marketing
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatti: **nessuna newsletter**. Invii massivi occasionali: **1–2 avvisi ai clienti** e, periodicamente, **offerte ai lead conservati**. Il resto sono email automatiche delle automazioni (D-051, D-052).
- Distinzione (PROPOSTA AI): avvisi ai clienti = comunicazioni di servizio (nessun consenso marketing richiesto); offerte ai lead = marketing (richiede consenso valido e link di disiscrizione).

### D-057 — Invio delle email marketing e automatiche
- Stato: CONFERMATO (transitorio, D-058)
- Data: 2026-12-03
- Decisione: le email (avvisi, offerte, email delle automazioni) **continuano a essere inviate tramite ActiveCampaign**, integrato con il Hub via **API e webhook**. Gmail API resta per email 1:1 e ticket.
- Proposte AI scartate: Amazon SES, Brevo.
- Conseguenze: il Hub aggiorna contatti, campi e tag in AC e/o avvia le automazioni di invio; AC notifica al Hub (webhook) aperture, click, disiscrizioni, bounce; i consensi devono restare allineati.

### D-058 — ActiveCampaign per le email: transitorio
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: l'invio tramite ActiveCampaign (D-057) è **transitorio**. Nella fase di sostituzione di AC il Hub avrà il proprio modulo email (editor, invii massivi e automatici, bounce, reclami, disiscrizioni) con **Brevo** come servizio di invio (scelta dell'utente, 2026-12-03), integrato dietro un'interfaccia sostituibile. D-001 resta valida.
- Contesto originario: D-001 prevede l'eliminazione di ActiveCampaign. Se AC resta come motore di invio, resta anche il suo costo (eventualmente con piano ridotto) e parte delle automazioni email resta in AC.

### D-059 — Team di sviluppo
- Stato: CONFERMATO (as-is)
- Data: 2026-12-03
- Fatti: lo sviluppo con Claude Code è svolto da **una sola persona** (l'utente), che è anche l'**unica revisora** del codice. **Nessuna esperienza con React**; l'utente chiede supporto.
- Conseguenze (PROPOSTA AI): vedi OI-32. Stack e metodo scelti per minimizzare ciò che va imparato e massimizzare i controlli automatici.

### D-060 — Stack tecnologico di base
- Stato: CONFERMATO (frontend React) · **CONFERMATO per la Fase 1** (dettagli, 2026-12-03) · librerie delle fasi successive da confermare quando servono
- Data: 2026-12-03
- Confermato: **frontend React (TypeScript)**; backend **C#/.NET** (competenza esistente).
- Confermato per la Fase 1: backend **ASP.NET Core .NET 10 LTS**, EF Core + SQL Server, SignalR, servizio Windows separato per i lavori in background, monolite modulare; frontend **Vite + React + TypeScript**, **shadcn/ui** (Radix + Tailwind) con token Consulens, **TanStack Query e Table**. Licenze: tutte MIT.
- Da confermare alla rispettiva fase, con verifica della licenza: React Flow, FullCalendar (solo edizione MIT, non Premium), dnd-kit, editor di testo ricco, GrapesJS/MJML, libreria Gantt.
- Proposta di dettaglio (da confermare in ARCHITECTURE):
  - Backend: ASP.NET Core su **.NET 10 LTS**, EF Core, SQL Server, SignalR (tempo reale), monolite modulare.
  - Frontend: Vite + React + TypeScript, componenti shadcn/ui (Radix + Tailwind), TanStack Query e Table, React Flow (editor automazioni), FullCalendar, dnd-kit (kanban), editor di testo ricco; libreria Gantt da scegliere verificando la licenza.
  - Tutte le licenze verificate prima dell'adozione (preferenza MIT/Apache/BSD).

### D-061 — Hosting su server Windows/IIS
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: il Hub è ospitato sui **server Windows/IIS** di Consulens, come la Piattaforma; esposto su internet tramite il reverse proxy esistente (necessario per widget chat e webhook Meta/AC/WooCommerce).
- Conseguenze tecniche (PROPOSTA AI):
  - Applicazione web in IIS con **WebSocket abilitati** (SignalR).
  - **Processi in background** (automazioni, sincronizzazioni, invii, webhook in coda) in un **servizio Windows separato** (.NET Worker), non nel pool IIS, per non perdere lavori ai riavvii del pool.
  - **Database dedicato** `ConsulensHub` (nome fissato in D-082) su SQL Server, con utenza applicativa a privilegi minimi (OI-21) e backup inclusi nelle procedure esistenti.
  - Ambienti: test sul server .21, produzione sul server di produzione, distinti da `ASPNETCORE_ENVIRONMENT` come la Piattaforma.
  - Deploy automatizzato via GitHub Actions da valutare per ridurre errori manuali.
- Server: **tutto sul server 10.0.1.21**, **produzione inclusa** (confermato dall'utente dopo segnalazione dei rischi, OI-33).
- Misure richieste (PROPOSTA AI, requisiti di SECURITY):
  - Il .21 è trattato come **server di produzione**: backup giornalieri verificati con prova di ripristino, monitoraggio, aggiornamenti di sicurezza, accessi ristretti e registrati.
  - Test e produzione del Hub separati: **database distinti** (`BusinessHub_Test`, `BusinessHub`), **siti IIS e pool distinti**, **servizi Windows distinti**, configurazioni e segreti distinti.
  - Limiti di risorse per l'ambiente di test (pool IIS, job) e import/migrazioni di prova eseguiti fuori orario.
  - La produzione del Hub non deve mai usare i database di collaudo della Piattaforma: per leggere i dati della Piattaforma di produzione si collega al SQL Server del .20 con utenza in sola lettura.

### D-062 — Nessuna "Fase 0" di correzioni di sicurezza sui sistemi esistenti
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: non si pianifica una fase dedicata a correggere i problemi di sicurezza rilevati nei sistemi esistenti (OI-21 credenziali `admin` nel gestionale, OI-22 password operatori in chiaro, OI-26 account condivisi, OI-30 chiave AC nel repo).
- Rischio accettato dall'utente; i punti restano registrati in OPEN_ISSUES.
- Vincoli che restano per il Hub (regole del progetto, brief §13): il Hub non usa l'utenza `admin` né credenziali condivise; nessun segreto nel codice o nel repo; utenze SQL dedicate a privilegi minimi; account personali per ogni utente.

### D-063 — Ordine delle fasi di rilascio
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione:
  1. **Fondamenta + Scheda cliente** (Google login, organizzazione e micro team, audit, integrazioni in lettura con Piattaforma, WooCommerce, AC, Tidio)
  2. **Customer Care** → dismissione **Tidio**
  3. **Pratiche e attività operative** → fine delle pipeline di erogazione in AC
  4. **CRM (vendita + attivazione) e Automation Engine**, email ancora via AC
  5. **Project management e funzionalità ClickUp complete** → dismissione **ClickUp**
  6. **Modulo email con Brevo** → dismissione **ActiveCampaign**
- Nessuna fase 0 (D-062).

### D-064 — Assegnazione dei lead ai commerciali
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: i nuovi lead sono assegnati **a turno (round robin) tra i commerciali disponibili**.
- As-is: oggi **due commerciali**: uno **interno** e uno **esterno** (collaboratore).
- Proposta (PROPOSTA AI): "disponibile" = attivo nel Hub e non segnato assente/in ferie; regola configurabile dal Super Amministratore (D-038); l'assegnazione è registrata nello storico del lead.
- Da chiarire: accesso del commerciale esterno ai dati (D-065).

### D-065 — Accesso dei collaboratori esterni
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: i collaboratori esterni (es. commerciale esterno) **vedono tutto** come i dipendenti (D-024). Accesso con account Google Workspace aziendale (D-023).
- Raccomandazione (non bloccante): nomina scritta a autorizzato/responsabile del trattamento per ogni collaboratore esterno; disattivazione immediata dell'account a fine collaborazione.
- Contesto: D-024 prevede che tutto il personale veda tutti i dati di tutti i clienti (inclusi dati fiscali). Un collaboratore esterno non è dipendente: per il GDPR serve un accordo di nomina (responsabile/autorizzato al trattamento) e l'accesso andrebbe limitato a quanto necessario.

### D-066 — Lead inattivi
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: lead/opportunità senza attività né avanzamento: **avviso al commerciale dopo 30 giorni**, **chiusura automatica come "persa – nessuna risposta" dopo 90 giorni**. Il contatto resta disponibile per future offerte (nel rispetto dei consensi).
- Proposta (PROPOSTA AI): soglie configurabili dal Super Amministratore; "attività" = nota, email, chiamata, cambio fase o task completato; alla migrazione da AC la stessa regola si applica alle offerte aperte ferme da oltre 90 giorni (chiuse come perse, storico conservato).

### D-067 — Provvigioni dei commerciali
- Stato: CONFERMATO — **per ora solo statistiche di vendita per commerciale**; calcolo provvigioni = **FUTURO** (indicazione dell'utente, 2026-12-03)
- Data: 2026-12-03
- Decisione: i commerciali (incluso l'esterno) sono pagati **anche a provvigione**; il Hub **calcola le provvigioni**.
- Esiste già un **portale partner** che gestisce le provvigioni **solo per i lead segnalati dai collaboratori/partner** (loro segnalazioni). Per evitare duplicazioni (PROPOSTA AI): il portale partner resta la fonte delle provvigioni sulle segnalazioni; il Hub calcola quelle dei commerciali e mostra il partner come fonte del lead.
- Proposta (PROPOSTA AI): la vendita è attribuita al commerciale assegnato all'opportunità vinta; base di calcolo = ordine WooCommerce pagato (fonte autorevole, D-029); provvigione maturata solo a pagamento incassato e stornata in caso di rimborso; regole configurabili dal Super Amministratore; report per periodo esportabile.

### D-068 — Indicatori prioritari (dashboard iniziale)
- Stato: CONFERMATO
- Data: 2026-12-03
- Indicatori principali:
  1. **Nuovi lead della settimana** (fonte: CRM del Hub / AC + Meta Lead Ads + form; per fonte e commerciale)
  2. **Abbonamenti venduti** (fonte: ordini WooCommerce pagati; per regime/prodotto, confronto col periodo precedente)
  3. **Rinnovi falliti** (fonte: WooCommerce Subscriptions in sospeso/falliti; con elenco clienti da sollecitare)
- Gli altri indicatori del brief (assistenza, pratiche, produttività, campagne, automazioni) arrivano con i rispettivi moduli.

### D-069 — Politica di conservazione dei dati
- Stato: CONFERMATO (esiste) · contenuto DA ACQUISIRE
- Data: 2026-12-03
- Fatto: Consulens ha **già una politica di conservazione dei dati**. Il Hub dovrà applicarla (cancellazione/anonimizzazione automatica per categoria di dato). Testo da acquisire e riportare in SECURITY.md — **rimandato** dall'utente (2026-12-03); da riprendere prima della Fase 1 in produzione.

### D-070 — Tecnologia del motore di automazioni
- Stato: CONFERMATO — **Opzione A**, a condizione che sia gratuito
- Data: 2026-12-03
- Verifica licenza (2026-12-03): `elsa-workflows/elsa-core` e `elsa-workflows/elsa-studio` sono **MIT** (file LICENSE sul ramo `main` dei repository ufficiali); progetto attivo. Vincolo: si usano **solo componenti open source MIT**, nessuna estensione a pagamento.
- Opzione A (scelta): **Elsa Workflows 3** (.NET, licenza MIT da verificare sul repository ufficiale) come **motore di esecuzione** (attese, "attendi evento", ripetizioni, versionamento, storico esecuzioni), eseguito nel servizio Windows (D-061); **editor visuale proprio in React Flow** con blocchi Consulens (trigger/condizioni/azioni del brief §6.9) che salva definizioni Elsa. Elsa Studio (Blazor, orientato agli sviluppatori) non esposto agli utenti.
- Opzione B: **motore proprio** su misura (React Flow + tabelle SQL + job): massimo controllo, ma da costruire e mantenere le parti più difficili (attese durevoli, ripetizioni, versioni, prevenzione duplicati e loop).
- Opzione C: **Elsa Studio così com'è** come editor: più rapido, ma interfaccia tecnica, in Blazor, incoerente col resto del Hub.
- Hangfire/Quartz: non necessari se si adotta Elsa (ha il proprio scheduling); da rivalutare solo per job non legati alle automazioni (OI-08).

### D-071 — Email del personale nella scheda cliente
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: nella cronologia del cliente compaiono **solo le email inviate o ricevute tramite il Hub** (ticket, `assistenza@`, email scritte dal Hub via Gmail API con l'account dell'operatore). Nessuna sincronizzazione automatica né collegamento manuale delle caselle Gmail personali.
- Conseguenza: per tracciare una comunicazione con il cliente, il personale scrive dal Hub (scheda cliente → "Invia email"); le risposte del cliente a quelle email rientrano nel Hub (thread Gmail).
- Escluse: sincronizzazione delle caselle personali, collegamento manuale.

### D-072 — Canali delle notifiche al personale
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: notifiche **nel Hub** (campanella e centro notifiche) e via **email**. Escluse: notifiche browser, Google Chat.
- Proposta di dettaglio (PROPOSTA AI): nel Hub tutte le notifiche; via email per default solo menzioni, assegnazioni e avvisi SLA, più riepilogo giornaliero facoltativo; preferenze per persona; email inviate da un account di servizio Google Workspace (es. `noreply@`), non tramite ActiveCampaign.

### D-073 — Editor email
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: **editor visuale a blocchi (drag & drop)** per le email (Fase 6).
- Proposta tecnica (PROPOSTA AI): GrapesJS con preset/plugin MJML per generare HTML compatibile con i client di posta; licenze da verificare prima dell'adozione; modelli salvati e riutilizzabili; anteprima desktop/mobile e invio di prova obbligatorio prima di un invio massivo.

### D-074 — Identità visiva del Hub
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: il Hub adotta l'**identità visiva Consulens** (logo, colori, caratteri), ripresa dai token della Piattaforma (`ConsulensNew/.../wwwroot/assets/css/custom.css`).
- Token rilevati: primario navy `#1C2D44`; accento blu `#256EFF`; secondario azzurro `#DEECFF`; testo `#345577`; caratteri **Quasimoda** (titoli) e **Poppins** (testo). Dettaglio in `UI_UX_GUIDELINES.md`.
- Da verificare: licenza d'uso di Quasimoda (carattere commerciale) per il Hub.

### D-075 — Caso limite: dipendente assente
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione:
  - **Micro team**: l'altro membro copre automaticamente (vede già tutto); nessuna riassegnazione; le nuove notifiche vanno al membro presente.
  - **Supporto e commerciali**: chi è assente viene saltato nel round robin dei nuovi ticket/lead; i suoi elementi aperti restano assegnati ma compaiono nella vista **"Assegnati ad assenti"**, da cui chiunque può prenderli in carico.
  - L'assenza (inizio/fine) è impostata dalla persona o dal Super Amministratore.

### D-076 — Caso limite: cliente con abbonamento scaduto o in sospeso
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione: il cliente può **sempre** usare chat e ticket. Il ticket/conversazione mostra in evidenza lo stato "abbonamento scaduto/in sospeso" all'operatore, che può usarlo per sollecitare il rinnovo.

### D-077 — Caso limite: dipendente che lascia l'azienda
- Stato: CONFERMATO
- Data: 2026-12-03
- Decisione:
  1. Disattivazione dell'account Google → accesso al Hub revocato; il Super Amministratore segna la persona come "uscita" (con data).
  2. Elenco di tutto il lavoro aperto (ticket, pratiche, attività, lead, opportunità) con **riassegnazione massiva** a uno o più colleghi.
  3. Se era commercialista: proposta di riassegnazione dei suoi clienti a un nuovo commercialista (scritto in Piattaforma, D-016); le pratiche aperte seguono il nuovo micro team (D-017).
  4. Se era tax analyst: il commercialista resta solo finché non viene associato un nuovo tax analyst.
  5. **Conservazione integrale**: l'utente non viene mai eliminato; **tutti i suoi dati, messaggi, conversazioni, note, commenti e storico restano** consultabili e attribuiti a lui (mostrato come "uscito"). Nessuna cancellazione automatica legata all'uscita.

### D-078 — Regole per i casi limite (brief §12)
- Stato: CONFERMATO
- Data: 2026-12-03

| Caso | Regola |
|---|---|
| Due operatori sullo stesso ticket | Indicatore "sta scrivendo"; avviso prima dell'invio se l'altro ha già risposto |
| Cliente con più abbonamenti | Tutti visibili in scheda; ticket collegabile a uno specifico |
| Dipendente cambia team | Lavoro aperto resta a lui; nuove assegnazioni seguono il nuovo team |
| Task eliminato | Cestino, recuperabile dal Super Amministratore; voce di audit |
| Pagamento fallito | Indicatori e scheda cliente (D-068); solleciti automatici da decidere con le automazioni |
| Disiscrizione marketing | Stop immediato marketing su Hub e AC; comunicazioni di servizio e ticket continuano |
| Email non consegnata | Indirizzo segnato non valido; avviso a chi ha inviato nel ticket/scheda |
| Automazione eseguita due volte | Riconoscimento del duplicato (chiave di idempotenza), nessuna azione ripetuta |
| Automazione modificata durante l'esecuzione | Esecuzioni in corso sulla versione precedente; nuove sulla nuova |
| API esterna non risponde | Tentativi con intervalli crescenti; avviso agli amministratori dopo ripetuti fallimenti; nessuna perdita (coda persistente) |
| Dato modificato su due sistemi | Vince la fonte autorevole; il Hub non scrive dati di cui non è fonte |
| Migrazione interrotta | Ripresa idempotente dal punto di interruzione; rapporto importati/scartati |
| Utente white label sull'assistenza | Richiesta rifiutata; modulo disattivato da configurazione (D-040, D-041) |

Già decisi altrove: dipendente assente (D-075), cliente con abbonamento scaduto (D-076), dipendente che lascia l'azienda (D-077), cambio commercialista (D-017).

### D-079 — Integrazione del Hub con la Piattaforma (lettura e scrittura)
- Stato: **CONFERMATO**
- Data: 2026-12-03
- Contesto: Piattaforma, Gestionale e bot condividono i database; il Hub non deve aumentare l'accoppiamento allo schema interno (217 tabelle) (OI-19).
- Decisione:
  - **Lettura**: viste SQL in sola lettura nel database `Consulens` (schema dedicato, es. `hub`), con contratto documentato (colonne, tipi, significato). Accesso tramite **utente SQL dedicato al Hub** con permesso `SELECT` sulle sole viste; l'utente `admin` non viene usato. Viste iniziali: anagrafica cliente, profilo fiscale, assegnazione commercialista, abbonamenti, ordini.
  - **Scrittura**: solo tramite nuove API della Piattaforma (cambio commercialista D-016, composizione micro team D-022), autenticate e idempotenti.
- Alternative considerate: lettura diretta delle tabelle (più rapida da avviare, fragile ai cambi di schema); API anche per le letture (più pulito, più lavoro sulla Piattaforma).
- Conseguenze: le viste e le API vanno sviluppate nel repo `ConsulensNew` e versionate; un cambio di schema della Piattaforma richiede di aggiornare le viste mantenendo il contratto; contratto in `API_SPECIFICATION.md` / `INTEGRATIONS.md`.
- Riferimenti: OI-19, D-016, D-022, REQ-CLI-001…010.

### D-080 — Approvazione dei requisiti della Fase 1
- Stato: **CONFERMATO**
- Data: 2026-12-03
- Decisione: approvati i requisiti della Fase 1 in `REQUIREMENTS.md`: **REQ-ORG-001…006** (accessi, team, micro team, permessi, audit), **REQ-CLI-001…010** (scheda cliente), **REQ-HUB-001…003** (menu, ricerca globale, centro notifiche). Wireframe approvati in D-030; integrazione Piattaforma in D-079; Tidio escluso dalla Fase 1 (D-028).
- Conseguenze: lo sviluppo della Fase 1 è sbloccato. Prima del codice si completano per la Fase 1: `DATABASE_SCHEMA.md` (modello dati del Hub), `API_SPECIFICATION.md` (viste di lettura e API della Piattaforma), `SECURITY.md`; scaffolding del progetto secondo `ARCHITECTURE.md`. Le modifiche successive ai requisiti approvati richiedono una nuova decisione.
- Fuori dalla Fase 1: SUP, PRA, CRM (requisiti ancora in bozza).

### D-081 — Dati di pagamento per la scheda cliente
- Stato: **CONFERMATO**
- Data: 2026-12-03
- Contesto: la copia locale `EcommerceOrdini` della Piattaforma non contiene stato dell'ordine né metodo di pagamento; per gli abbonamenti è nota solo la data del prossimo tentativo di addebito, non il numero di tentativi.
- Decisione:
  - Estendere la sincronizzazione ordini **nella Piattaforma** (`UserService.UpdateOrders` e webhook ordini) aggiungendo a `EcommerceOrdini` le colonne `Status` e `PaymentMethod` / `PaymentMethodTitle` (con riempimento iniziale degli ordini esistenti). La Piattaforma resta l'unica fonte; il Hub le legge da `hub.Orders`.
  - Nella scheda cliente il riquadro abbonamento mostra **"Prossimo tentativo il …"** (da `payment_retry_date_gmt`) al posto del numero di tentativi.
- Alternative considerate: lettura diretta di WooCommerce dal Hub (seconda integrazione da mantenere).
- Conseguenze: modifica e migrazione nel repo `ConsulensNew` (prerequisito della Fase 1); aggiornati `DATABASE_SCHEMA.md` (A.6) e il wireframe.
- Riferimenti: D-029, D-030, D-079, REQ-CLI-003, REQ-CLI-007.

### D-082 — Approvazione del modello dati della Fase 1
- Stato: **CONFERMATO**
- Data: 2026-12-03
- Decisione: approvato `DATABASE_SCHEMA.md` (Fase 1): viste di contratto `hub.*` nel DB `Consulens` e database dedicato `ConsulensHub` (personale, team, micro team con outbox, note, contatti, notifiche, ricerca, audit e registro accessi in sola aggiunta).
- Conseguenze: le modifiche al modello passano da una nuova decisione; prossimi documenti: `API_SPECIFICATION.md`, `SECURITY.md`.

### D-083 — Approvazione delle specifiche API della Fase 1
- Stato: **CONFERMATO**
- Data: 2026-12-03
- Decisione: approvato `API_SPECIFICATION.md` (Fase 1): API del Hub per il frontend (sessione con cookie protetto dopo login Google, ETag/If-Match, Idempotency-Key, errori RFC 9457, paginazione a cursore), API della Piattaforma per il Hub (commercialista, micro team con versione, revoca, riconciliazione; solo rete interna, credenziali di servizio dedicate), eventi interni.
- Conseguenze: le API della Piattaforma vanno sviluppate in `ConsulensNew` insieme a D-081; prossimo documento: `SECURITY.md`.

### D-084 — Approvazione della sicurezza della Fase 1
- Stato: **CONFERMATO**
- Data: 2026-12-03
- Decisione: approvato `SECURITY.md` (Fase 1), compresi: sessione di **8 ore** con scadenza per inattività di **60 minuti**; obiettivi di backup e ripristino **24 h** di perdita massima e **1 giorno lavorativo** di ripristino (da verificare con le procedure di backup attuali); utenti SQL a privilegi minimi; audit in sola aggiunta; segreti fuori dal codice; separazione test/produzione sul .21.
- Restano prima della produzione della Fase 1: testo della politica di conservazione (D-069), prova di ripristino.
- Conseguenze: documenti di analisi della Fase 1 completi (D-080, D-082, D-083, D-084). Si può passare allo scaffolding del progetto e allo sviluppo della Fase 1.

### D-085 — Repository del Business Hub
- Stato: **CONFERMATO**
- Data: 2026-12-03
- Decisione: codice e documentazione del Hub nel repo `~/Desktop/coding/ConsulensBusinessHub`, pubblicato su GitHub come **`francrusso/ConsulensBusinessHub`** (account personale; lasciato lì per scelta dell'utente, non in `Goodware-Systems`). Il repository deve restare **privato** (contiene indirizzi interni e la descrizione di problemi di sicurezza dei sistemi esistenti).
- Conseguenze: un eventuale trasferimento a `Goodware-Systems` si fa da GitHub (Settings › Transfer ownership) senza cambiare nulla in locale.

### D-086 — Identificare i tax analyst verso la Piattaforma per email
- Stato: **PROPOSTA AI — da decidere**
- Data: 2026-12-03
- Contesto: la specifica approvata (D-083) invia alla Piattaforma `memberUserIds` (id utente della Piattaforma). Ma oggi i tax analyst usano l'account del commercialista e non hanno un account proprio (D-021, OI-26 accettato): non esiste un id da inviare.
- Proposta: il Hub invia la composizione con il commercialista per id Piattaforma (`advisorId`) e i tax analyst per **email aziendale** (`memberEmails`); la Piattaforma li abbina per email quando avranno un account proprio. Implementato così nella coda verso la Piattaforma; il formato finale si fissa quando si sviluppa l'API della Piattaforma (D-079).
- Alternativa: inviare solo il commercialista finché i tax analyst non hanno account propri.

### D-087 — Icone dell'interfaccia
- Stato: **CONFERMATO**
- Data: 2026-12-09
- Decisione: **Remix Icon** (`@remixicon/react`), come il design system Consulens e la Piattaforma; Lucide rimossa. shadcn/ui configurato con `iconLibrary: remixicon`.
- Licenza: dalla versione 4.8 le icone sono sotto "Remix Icon License 1.0" (non più Apache-2.0): uso libero in applicazioni anche commerciali; vietato rivendere le icone come prodotto a sé o usarle come logo. Compatibile con l'uso nel Hub.

### D-088 — Navigazione tra le pagine del frontend
- Stato: **CONFERMATO**
- Data: 2026-12-09
- Decisione: **React Router** (licenza MIT) per gli indirizzi delle pagine (`/clienti`, `/amministrazione/personale`, …).

### D-089 — Stile della struttura del Hub
- Stato: **CONFERMATO** (richiesta dell'utente, 2026-12-09; sostituisce una prima versione dello stesso giorno basata su un altro riferimento)
- Data: 2026-12-09
- Decisione: struttura **identica nel layout** al CRM indicato dall'utente come riferimento (menu + pagina), con i **colori della Piattaforma** (`ConsulensNew` `custom.css`) e il logotipo Consulens (`consulens.online`, `LENTE-BLURisorsa-1.svg`):
  - **menu laterale** su fondo `#f0f7ff`: logotipo e "Business Hub" in alto, campo "Cerca" con tasto `/`, sezioni richiudibili (CRM, Analisi, Prossime fasi chiusa di default, Amministrazione), voce attiva su sfondo bianco con ombra leggera, **utente in basso** (iniziali, nome, email, menu "⋯" con "Esci");
  - **pagina** su fondo bianco: intestazione con titolo e numero di elementi, notifiche e gruppo di avatar del personale; fascia di **indicatori**; **schede di filtro** sottolineate; barra con **ricerca** e azione principale in tinta (es. "+ Abilita persona"); **tabella a tutta larghezza** con intestazioni maiuscole, stati come etichette bordate e menu "⋯" per riga;
  - personale, team e micro team come voci del menu.
- Non riprodotti perché senza funzione nel Hub di oggi: grafici di andamento negli indicatori (non c'è storico), selezione multipla con barra di azioni, selettore di area di lavoro. Si aggiungono quando servono.
- Su schermi stretti il menu si apre dal pulsante accanto al titolo.
- Modifica il wireframe approvato (D-030) solo nello stile; contenuti e moduli restano quelli approvati.
---

## Proposte AI in attesa di decisione

Vedi `OPEN_ISSUES.md` (OI-01 … OI-16).

### D-007 — Lingua della documentazione
- Stato: **CONFERMATO**
- Data: 2026-12-03
- Decisione: documentazione funzionale in italiano; codice, nomi di tabelle/API e commenti tecnici in inglese.

### D-090 — Collegamenti rapidi e consegna verso la Piattaforma
- Stato: **PROPOSTA AI — da confermare** (implementata così, si cambia in configurazione)
- Data: 2026-12-10
- Fatti dal codice della Piattaforma: non esiste una pagina per singolo cliente; il consulente sceglie il cliente da `SelezioneCliente` (scelta salvata in sessione, solo per i propri clienti) e quella pagina accetta una ricerca (`parametroRicerca`, anche per email). Non esiste ancora alcuna API per il Hub (D-079).
- Collegamenti rapidi (REQ-CLI-010), modelli in configurazione `CustomerLinks`:
  - Piattaforma: `https://app2.consulens.online/SelezioneCliente?parametroRicerca={email}` (elenco già filtrato sul cliente; funziona per i consulenti che lo seguono);
  - ordini WooCommerce: `https://consulens.online/wp-admin/edit.php?post_type=shop_order&_customer_user={wordPressId}`;
  - utente WordPress: `https://consulens.online/wp-admin/user-edit.php?user_id={wordPressId}`.
  - Da verificare: se WooCommerce usa l'archiviazione ordini "HPOS", l'indirizzo degli ordini diventa `wp-admin/admin.php?page=wc-orders&_customer_user={wordPressId}`.
- Consegna della coda (API_SPECIFICATION §2): autenticazione con **chiave dedicata** del client "BusinessHub" (l'alternativa già prevista dalla specifica), invio ogni 5 secondi, regole di ripetizione e notifica agli amministratori come in §2. Il formato dei tax analyst resta quello di D-086 (ancora da decidere).

### D-091 — Catalogo dei permessi e loro controllo
- Stato: **PROPOSTA AI — da confermare** (attua D-025 punto 3; oggi tutto aperto, quindi nessun effetto per gli utenti)
- Data: 2026-12-14
- Catalogo iniziale (nel codice, si estende con le fasi successive):
  - Clienti: `customers.read` (elenco, scheda, cronologia, ricerca), `customers.taxProfile` (profilo fiscale e deleghe), `notes.write` (note e contatti);
  - Organizzazione: `organization.manage` (personale, team, micro team), `audit.read` (registro delle modifiche).
- Ruolo predefinito **"Personale"**, valido per tutto il personale attivo, con tutti i permessi. Altri ruoli si potranno assegnare a singole persone; i permessi effettivi sono l'unione dei ruoli. Il Super Amministratore ha sempre tutto.
- Solo il Super Amministratore cambia i permessi (SECURITY §3); ogni modifica va nell'audit.
- Gli elenchi di personale, team e micro team restano leggibili da tutti anche se si toglie `organization.manage` (servono per menzioni e assegnazioni): il permesso protegge solo le modifiche.
- Una modifica ai permessi vale per tutti entro un minuto (i permessi di ogni persona sono riletti al massimo una volta al minuto).
- Fuori da questo intervento: assegnare ruoli alle persone dall'interfaccia e creare nuovi ruoli; si aggiungono quando si deciderà di restringere.

### D-092 — Arrivo delle nuove chat e ticket: coda condivisa
- Stato: CONFERMATO
- Data: 2026-12-14
- Decisione: le nuove chat e i nuovi ticket entrano in una **coda condivisa** visibile a tutto il team Marketing e Supporto; chi risponde per primo (o se la assegna) la prende in carico. Nessuna assegnazione automatica a rotazione.
- Conseguenze (PROPOSTA AI): la coda mostra in evidenza chi l'ha già presa in carico, per evitare risposte doppie (caso limite brief §12); l'assegnazione resta modificabile da chiunque (D-038).

### D-093 — Risposte al cliente non presente: email e storico in Piattaforma
- Stato: CONFERMATO
- Data: 2026-12-14
- Decisione: se il cliente non è collegato quando arriva una risposta, riceve un'**email con la risposta**; rientrando in Piattaforma trova nella chat **tutte le sue conversazioni e i ticket passati**.
- Conseguenze (PROPOSTA AI): l'email parte dalla casella `assistenza@` (D-031) e una risposta del cliente a quell'email continua lo stesso ticket; le note interne non compaiono mai né nello storico né nelle email (D-034).

### D-094 — Allegati in chat e ticket
- Stato: CONFERMATO (tipi di file) · limiti e controlli: PROPOSTA AI
- Data: 2026-12-14
- Decisione: clienti e operatori possono allegare **qualsiasi tipo di file** a chat e ticket.
- Tutele proposte (necessarie perché i file arrivano anche da visitatori anonimi del sito):
  - dimensione massima **25 MB** per file (come Gmail, così un allegato email entra sempre);
  - **controllo antivirus** prima che il file sia disponibile; un file infetto resta bloccato e l'operatore vede l'avviso;
  - i file si **scaricano soltanto**, non si aprono nel browser del Hub (le immagini sì, come anteprima);
  - ogni download va nel registro accessi (D-025);
  - file conservati fuori dal database e fuori dalla cartella del sito, con la politica di conservazione di D-069.

### D-095 — Chat del sito pubblico: dati richiesti prima del primo messaggio
- Stato: CONFERMATO
- Data: 2026-12-14
- Decisione: sul sito pubblico il widget chiede **nome, email e consenso privacy prima del primo messaggio**. Ogni chat diventa un lead (D-035) e si può sempre rispondere anche via email (D-093).
- Conseguenze (PROPOSTA AI): se l'email appartiene a un cliente della Piattaforma, la chat viene collegata alla sua scheda ma l'identità non è considerata verificata (nessun dato del cliente mostrato nel widget); protezione anti-spam con limite di richieste per indirizzo IP e campo nascosto anti-bot, senza CAPTCHA di terze parti.

### D-096 — Stati e chiusura di conversazioni e ticket
- Stato: CONFERMATO
- Data: 2026-12-14
- Decisione:
  - l'operatore segna la conversazione **"Risolta"**;
  - se il cliente non scrive entro **7 giorni**, si **chiude automaticamente**;
  - un messaggio del cliente prima della chiusura la **riapre**;
  - dopo la chiusura un nuovo messaggio apre un **nuovo ticket collegato** al precedente.
- Stati (PROPOSTA AI): **Nuovo** (in coda, D-092) → **In carico** → **In attesa del cliente** (l'ultima risposta è dell'operatore; sospende gli SLA) → **Risolto** → **Chiuso**. La valutazione facoltativa (D-039) si chiede quando diventa "Risolto". I 7 giorni sono configurabili dal Super Amministratore (D-038).

### D-097 — Casella `assistenza@`: utente Workspace con licenza
- Stato: CONFERMATO (fatto) · modalità di accesso: PROPOSTA AI
- Data: 2026-12-14
- Fatto: `assistenza@consulens.online` è un **utente Google Workspace con licenza** (casella Gmail propria).
- Proposta di accesso: il Hub legge e invia tramite Gmail API con **autorizzazione OAuth data una sola volta dall'account `assistenza@`** (permessi: lettura e invio della sola casella), token conservato nei segreti del server. Si evita la "delega a livello di dominio" di un account di servizio, che permetterebbe di agire su qualsiasi casella del dominio.
- Passaggio da Tidio (D-031): inoltro a Tidio attivo in parallelo per un periodo di doppia ricezione, poi disattivato.

### D-098 — Volumi dell'assistenza
- Stato: CONFERMATO (stima dell'utente)
- Data: 2026-12-14
- Fatto: arrivano **300–1.000 conversazioni al mese** in totale (chat, ticket, email ad `assistenza@`), cioè 15–50 per giorno lavorativo. Numero di operatori contemporanei: da fornire.
- Conseguenza (PROPOSTA AI): volumi gestibili dal monolite con SignalR su IIS, senza componenti aggiuntivi (D-060); la coda condivisa (D-092) resta adatta a questi numeri.

### D-099 — Operatori dell'assistenza e avvisi di nuova chat
- Stato: CONFERMATO
- Data: 2026-12-14
- Fatto: lavorano contemporaneamente sull'assistenza **1–2 operatori**.
- Decisione: all'arrivo di una nuova chat, **suono** nella pagina del Hub e **notifica del browser** anche se la scheda non è in primo piano (il browser chiede il permesso una volta).
- Conseguenza (PROPOSTA AI): con 1–2 operatori la coda condivisa (D-092) non richiede regole di bilanciamento; fuori orario o senza operatori collegati vale D-035.

### D-100 — Più caselle email per i ticket
- Stato: CONFERMATO
- Data: 2026-12-14
- Fatto: oltre ad `assistenza@`, Tidio ha un **proprio indirizzo email** per i ticket, usato come canale separato.
- Decisione: il Hub collega **tutte le caselle Workspace che si vogliono usare per i ticket**, configurabili dal Super Amministratore (D-038). Ogni ticket risponde dalla casella da cui è arrivato.
- Conseguenze (PROPOSTA AI): ogni casella si autorizza una volta, come `assistenza@` (D-097). L'indirizzo di Tidio non è una casella Workspace e non si può collegare: prima di spegnere Tidio va sostituito ovunque compaia con una casella Workspace (nuova o esistente) e le email ancora in arrivo a Tidio vanno inoltrate finché il piano è attivo.

### D-101 — Valutazione dell'assistenza: da 1 a 5
- Stato: CONFERMATO
- Data: 2026-12-14
- Decisione: quando la conversazione diventa "Risolta" (D-096) il cliente può dare un voto **da 1 a 5**, facoltativo, con commento facoltativo. Il voto entra nelle statistiche (D-039).

### D-102 — Risposte predefinite
- Stato: CONFERMATO
- Data: 2026-12-14
- Decisione: **tutti gli operatori** creano e modificano le risposte predefinite (coerente con D-038); ogni modifica va nel registro delle modifiche.
- Variabili disponibili: **nome e cognome** del cliente, **abbonamento** (piano e rinnovo, disponibili dopo D-081), **commercialista** del micro team. Se un dato manca, l'operatore vede l'avviso prima di inviare (PROPOSTA AI).

### D-103 — Approvazione dei requisiti della Fase 2 (Customer Care)
- Stato: **CONFERMATO**
- Data: 2026-12-14
- Decisione: approvati i requisiti della Fase 2 in `REQUIREMENTS.md`: **REQ-SUP-001…018**, comprese le proposte di D-092…D-102 (limiti e controlli sugli allegati, anti-spam senza CAPTCHA di terze parti, stati della conversazione, accesso alle caselle autorizzato per singola casella, avviso per variabili mancanti).
- Conseguenze: prima del codice si completano per la Fase 2 `DATABASE_SCHEMA.md`, `API_SPECIFICATION.md` (compreso il modo in cui la Piattaforma presenta al Hub il cliente collegato) e `SECURITY.md`, ciascuno da approvare. Le modifiche successive ai requisiti passano da una nuova decisione.

### D-104 — Approvazione del modello dati della Fase 2
- Stato: **CONFERMATO**
- Data: 2026-12-14
- Decisione: approvato `DATABASE_SCHEMA.md` §B.9 (assistenza): conversazioni, messaggi e note interne, eventi, tag e collegamenti, contatti e sessioni del widget, allegati con esito antivirus, caselle email con coda di invio, configurazione (categorie, risposte predefinite, orari, festività).

### D-105 — Approvazione delle API della Fase 2
- Stato: **CONFERMATO**
- Data: 2026-12-14
- Decisione: approvate le sezioni di `API_SPECIFICATION.md` per l'assistenza: API per gli operatori (§1 Assistenza), API del widget in iframe (§4), token firmato ES256 dalla Piattaforma valido 2 minuti e una sola volta (§5), lettura e invio email via Gmail API (§6).
- Rinvii approvati: "crea attività dal ticket" (REQ-SUP-006) con il modulo attività della Fase 3; collegamenti di REQ-SUP-008 limitati nella Fase 2 ad abbonamento, ordine (dopo D-081) e delega, gli altri con nuove viste `hub.*` da concordare con il DBA o con le Fasi 3–4.
- Conseguenze: nella Piattaforma vanno sviluppati il widget nel layout al posto di Tidio e `GET /SupportWidget/Token` (§5), insieme alle API di D-079 e a D-081.

### D-106 — Approvazione della sicurezza della Fase 2
- Stato: **CONFERMATO**
- Data: 2026-12-14
- Decisione: approvato `SECURITY.md` §11: modulo spento di default, widget isolato in iframe, sessioni del widget (12 ore cliente, 30 giorni visitatore), allegati con Microsoft Defender e solo download, messaggi come testo, note interne mai fuori dal Hub, token delle caselle cifrati, anti-spam senza servizi esterni.
- Conseguenze: documenti di analisi della Fase 2 completi (D-103…D-106): lo sviluppo della Fase 2 è sbloccato. Librerie nuove (es. client Gmail API) da confermare con licenza all'avvio dello sviluppo.

### D-107 — Misura degli SLA, risposte predefinite e configurazione dell'assistenza
- Stato: **CONFERMATO** (i valori si cambiano dalla configurazione, le regole con una nuova decisione)
- Data: 2026-12-14 (confermata dall'utente il 2026-12-14)
- Attua REQ-SUP-003, 007, 009, 010 e D-036, D-038, D-096, D-102.
- **Quando corre il tempo**: dal primo messaggio del cliente rimasto senza risposta, solo in orario di apertura e non nelle festività; si ferma alla risposta dell'operatore, quando la conversazione è "In attesa del cliente", "Risolta" o "Chiusa".
- **Quale obiettivo**:
  - chat (Piattaforma e sito) aperta in orario: **prima risposta**, 5 minuti;
  - ticket (email, e chat aperta fuori orario che diventa ticket, D-035): **prima risposta**, 4 ore lavorative;
  - domanda fiscale (categoria "gestita dal micro team", oggi Domande fiscali e Consigli sull'attività): **ogni risposta** attesa dal cliente, 2 giorni lavorativi; i giorni si convertono con la durata media di una giornata di apertura (9:00–17:30 = 8 h 30 min, quindi 17 ore lavorative).
- **Come si vede**: tempo trascorso in coda e nella conversazione, grigio sotto il 75% dell'obiettivo, arancione dal 75%, rosso oltre l'obiettivo. Mai bloccante.
- **Avvisi al superamento** (controllo ogni minuto, una sola notifica per persona per ogni attesa): chat nessuna notifica (solo evidenza in coda); ticket alle persone dei team di tipo "Marketing e Supporto"; domanda fiscale ai componenti del micro team assegnato alla conversazione, o al Supporto se non è assegnata a un micro team.
- **Configurazione** (pagina Amministrazione › Assistenza): orari, festività, chiusura automatica e obiettivi SLA li cambia solo il Super Amministratore; categorie e tag chi ha `support.configure` (oggi tutti, D-091); le risposte predefinite tutti gli operatori (D-102). Tutto nel registro delle modifiche. Il messaggio automatico fuori orario riporta gli orari configurati.
- **Variabili delle risposte predefinite**: `{nome}`, `{cognome}` dalla Piattaforma se la conversazione è collegata a un cliente, altrimenti dal nome indicato da chi scrive (prima parola = nome, il resto = cognome); `{commercialista}` dall'assegnazione del cliente in Piattaforma; `{abbonamento}` e `{rinnovo}` restano sempre "mancanti" finché il Hub non legge gli abbonamenti (D-081). Una variabile senza dato resta scritta tra graffe nel testo, l'operatore vede l'avviso e, se invia lo stesso, conferma esplicitamente. Variabili diverse da queste cinque sono rifiutate al salvataggio.
- **Eliminazione** di una risposta predefinita: logica (resta nel database e nel registro delle modifiche).

### D-108 — Chat in Piattaforma, soluzione provvisoria
- Stato: **CONFERMATO**
- Data: 2026-12-14
- Decisione (richiesta dell'utente): finché non c'è il token firmato della Piattaforma (D-105, `API_SPECIFICATION.md` §5), la Piattaforma mostra la chat del Hub con **lo stesso script del sito** (`widget/embed.js`), inserito nel layout al posto di Tidio e solo per i clienti collegati (ruolo `NORM_USER`, come oggi Tidio).
- Il layout passa nome, cognome ed email del cliente collegato (`data-name`, `data-email`): il modulo è già compilato e il cliente vede solo il consenso privacy e "Inizia la chat". I dati viaggiano nel frammento dell'indirizzo (`#...`), che il browser non manda a nessun server, e il widget lo cancella subito.
- Se sullo stesso browser entra in Piattaforma un'altra persona (email diversa da quella della sessione della chat), la sessione precedente viene scartata: nessuno vede le conversazioni di un altro.
- Limiti accettati: l'identità **non è verificata** (`IdentityVerified` falso, come per il sito); il collegamento al cliente avviene per email (D-095). Le conversazioni risultano nel canale **"Chat sito"** e nelle statistiche si sommano a quelle del sito.
- Configurazione: `https://app2.consulens.online` va aggiunto a `Modules:Support:WidgetAllowedOrigins`.
- Conseguenze: quando la Piattaforma rilascerà `GET /SupportWidget/Token`, si passa alla chat autenticata di D-105 (canale "Chat Piattaforma", identità verificata) cambiando solo lo script nel layout.

### D-109 — Storico Tidio
- **Superata da D-112** (lo storico si importa nel Hub come conversazioni).
- Stato: **CONFERMATO**
- Data: 2026-12-14
- Decisione (dell'utente): lo storico delle conversazioni Tidio **non si importa** nelle conversazioni del Hub; l'utente crea una pagina apposita da cui leggerlo tutto.
- Sostituisce D-042 per quanto riguarda il Hub; REQ-SUP-013 esce dallo sviluppo della Fase 2. Le colonne `Source`/`ExternalId` di `SupportConversations` restano inutilizzate (sempre `Hub`).

### D-110 — Collegamenti del ticket: deleghe
- Stato: **CONFERMATO** (attua REQ-SUP-008 nel perimetro già approvato da D-105; l'utente ha chiesto di proseguire con la Fase 2)
- Data: 2026-12-14
- Oggi si collegano solo le **deleghe** del cliente collegato alla conversazione (vista `hub.CustomerDelegations`); abbonamento e ordine arrivano con D-081, gli altri tipi con nuove viste o con le Fasi 3–4. Una conversazione non collegata a un cliente non ha nulla da collegare.
- Chi può: per scegliere la delega servono `support.reply` e `customers.taxProfile`, perché l'elenco mostra dati fiscali; ogni apertura dell'elenco è registrata nel registro degli accessi (sezione `Delegations`, REQ-CLI-009). Per scollegare basta `support.reply`.
- Cosa si salva: tipo, identificativo e un'**etichetta copiata al momento del collegamento** (tipo, stato e periodo della delega), visibile a tutti gli operatori dell'assistenza anche se la delega poi cambia. Al massimo 20 collegamenti per conversazione, la stessa delega una volta sola.
- Tracce: ogni collegamento e scollegamento va nella cronologia della conversazione (`LinkAdded`, `LinkRemoved`) e nel registro delle modifiche (`support.link_added`, `support.link_removed`).

### D-111 — Allegati: come funzionano
- Stato: **CONFERMATO** (attua REQ-SUP-015 nel perimetro già approvato da D-094 e D-106; l'utente ha chiesto di proseguire con la Fase 2)
- Data: 2026-12-15
- Il file si carica appena scelto e si invia insieme al messaggio; un messaggio può contenere **solo file**, senza testo. Al massimo **10 file per messaggio**, 25 MB ciascuno.
- Il **controllo antivirus** (Microsoft Defender, `MpCmdRun`) avviene durante il caricamento: chi carica vede subito se il file è pronto o bloccato. Un file infetto viene cancellato dal disco e resta solo l'avviso; se Defender non risponde il file resta bloccato. Un file bloccato non si può inviare né scaricare.
- Si può collegare a un messaggio solo un file caricato dalla **stessa persona o sessione** e non ancora usato. I file caricati e mai inviati si cancellano dopo **24 ore** (Worker).
- Il widget scarica solo i file dei messaggi che il cliente può vedere (mai quelli delle note interne). Limite di 20 caricamenti ogni 10 minuti per indirizzo IP.
- Ogni download del personale va nel **registro accessi** (sezione `Attachment`, con l'identificativo del file); per questo `AccessLog.CustomerId` diventa facoltativo (conversazioni di visitatori non clienti) e si aggiunge `ResourceId`.
- Sviluppo: su un computer senza Defender si può impostare `Modules:Support:Antivirus = None`; l'API si rifiuta di partire con questo valore fuori dall'ambiente di sviluppo.

### D-112 — Storico Tidio importato nel Hub
- Stato: **CONFERMATO** (decisione dell'utente; regole di dettaglio confermate dall'utente il 2026-12-15)
- Data: 2026-12-15
- Decisione (dell'utente): lo storico Tidio entra **nel Hub come conversazioni vere** (`SupportConversations` con `Source = Tidio` e `ExternalId` = identificativo Tidio). Revoca D-109 e riattiva REQ-SUP-013; resta valido il principio di D-042 (tutto lo storico, collegamento ai clienti per email, i non riconosciuti come contatti con `Source = Tidio`).
- Proposta (PROPOSTA AI, confermata dall'utente il 2026-12-15):
  - Import **idempotente** su `Source` + `ExternalId`: ripetibile senza duplicati, con rapporto importati/scartati (D-071, "Migrazione interrotta").
  - Le conversazioni importate arrivano già **Chiuse**, con le date originali; non entrano nella coda, non generano notifiche, email, SLA né richieste di valutazione, e sono **escluse dalle statistiche** di assistenza (che misurano solo il lavoro nel Hub).
  - Visibili nella scheda cliente, nella ricerca e nello storico del cliente nella Piattaforma (REQ-SUP-014) come le altre conversazioni chiuse; note interne Tidio, se presenti nella fonte, restano note interne.
  - Mittente dei messaggi degli operatori: abbinato al personale per email/nome se riconosciuto, altrimenti nome dell'operatore Tidio come testo.
- Fatto (verificato dall'utente, 2026-12-15): dall'interfaccia di Tidio l'esportazione CSV della trascrizione funziona per le conversazioni chat ma **non per i ticket**.
- Fatto (verificato dall'utente su un ticket, 2026-12-15): nella casella `assistenza@` in Gmail c'è l'**intera discussione dei ticket email**, comprese le risposte degli operatori inviate da Tidio. I cambi di stato e le note interne restano solo in Tidio.
- Fatto (2026-12-15): esaminato un CSV di chat esportato dall'interfaccia; contiene l'email del visitatore, gli operatori per nome e gli allegati come link, ma non stato, assegnatario e note interne (formato in `MIGRATION_PLAN.md`).
- ~~Fonte dei dati = OpenAPI con un mese di piano Plus~~ (scelta e poi cambiata lo stesso giorno, vedi sotto).
- Decisione (dell'utente, 2026-12-15): **fonte dei dati = CSV delle chat + Gmail per i ticket**, **senza** il mese di Tidio Plus (supera D-028 su questo punto):
  - **chat**: CSV della trascrizione esportato dall'interfaccia di Tidio, una conversazione alla volta, con uno script Playwright lanciato dall'utente con il proprio account (lento, con pause; Termini di Tidio da verificare prima); mai l'API interna del pannello;
  - **ticket email**: discussioni della casella `assistenza@` lette con la Gmail API già usata dal Hub (D-097), precedenti alla data del passaggio;
  - limiti accettati: niente note interne né assegnatario; persi i ticket arrivati solo all'indirizzo email di Tidio.
- Fatto (verificato dall'utente in Zapier, 2026-12-15): l'integrazione Tidio offre **un solo trigger**, "Contact Sent From Bot" (scatta quando un Flow arriva al blocco che invia il contatto a Zapier): trasmette il contatto, non la conversazione. Zapier quindi non può raccogliere le conversazioni nuove.
- Proposta (PROPOSTA AI, confermata dall'utente il 2026-12-15): **niente Zapier**. Grazie all'import idempotente si lancia un primo import completo, si passa al widget e alle caselle del Hub, poi un secondo import recupera solo le conversazioni arrivate nel frattempo; infine disdetta di Tidio.
- Proposta (PROPOSTA AI, confermata dall'utente il 2026-12-15): un CSV per visitatore viene diviso in più conversazioni quando tra due messaggi passano più di **24 ore**; orari interpretati come Europe/Rome; mittenti `"<Nome> | Consulens"` abbinati al personale per nome, i nomi dei Flow come messaggi di sistema; allegati scaricati dai link di Tidio e passati all'antivirus (D-111) durante l'import.
- Conseguenze: aggiornati `REQUIREMENTS.md` (REQ-SUP-013), `MIGRATION_PLAN.md`, `DATABASE_SCHEMA.md`, `SECURITY.md`.
- Attuazione (2026-12-15): comando del Worker `tidio-import` (`chats` e `email`, con prova `--dry-run`) e script `tools/tidio_export.py` (Playwright). Dettagli tecnici (PROPOSTA AI, nel perimetro confermato):
  - chat importate nel canale **"Chat sito"** (il CSV non dice se venivano dalla Piattaforma o dal sito), identità non verificata;
  - ticket: si importano solo le discussioni Gmail **tutte precedenti** alla data del passaggio; quelle continuate dopo, o con email già lette dal Hub, sono saltate e elencate nel rapporto; il testo è ripulito della cronologia citata come per le email nuove (D-113), senza conservare l'email originale (resta in Gmail);
  - operatore riconosciuto per email, nome completo o nome di battesimo; un nome condiviso da due persone non viene assegnato a nessuno (resta come testo `[Nome]`);
  - file scaricati solo dagli indirizzi in `Modules:Support:TidioImport:FileHosts`; un file non più disponibile lascia nel messaggio l'avviso con il collegamento;
  - ogni esecuzione reale va nel registro delle modifiche (`support.tidio_import`, solo i conteggi).

### D-113 — Canale email: come funziona
- Stato: **CONFERMATO** (attua API §6, D-093, D-097, D-100 nel perimetro approvato da D-104–D-106; l'utente ha chiesto di scriverlo ora)
- Data: 2026-12-15
- **Caselle:** le aggiunge e le autorizza solo un Super Amministratore, accedendo a Google con l'account della casella stessa (permessi `gmail.modify` e `gmail.send`). Se si accede con un altro account l'autorizzazione è rifiutata e revocata subito. L'esito si legge nell'elenco delle caselle, mai nell'indirizzo della pagina. Una casella è la **predefinita**: invia le email delle chat e si propone per i nuovi ticket. Dopo l'autorizzazione il Hub legge solo le email nuove, non lo storico.
- **Client Google:** si usa quello dell'accesso del personale (`Authentication:Google`), salvo uno dedicato in `Modules:Support:Email`; va aggiunto l'indirizzo di ritorno `…/api/v1/support/mailboxes/callback`.
- **Lettura:** ogni 60 secondi, solo la posta in arrivo. Ogni email diventa un ticket o un messaggio del ticket a cui risponde: prima per le intestazioni di risposta, poi per `[#1234]` nell'oggetto, ma in questo caso **solo se il mittente è quello del ticket** (chiunque può scrivere un numero nell'oggetto). Su un ticket chiuso si apre un nuovo ticket collegato (D-096). Il testo è ripulito della cronologia citata; l'email originale (`email-originale.eml`) e gli allegati vanno nel ticket, controllati dall'antivirus (al massimo 10 file). Ignorate: risposte automatiche, rimbalzi, mittenti `noreply` e email delle caselle del Hub.
- **Invio:** solo risposte del personale, mai note interne. Ticket email: subito, dalla casella del ticket, oggetto `[#1234]` e intestazioni di risposta. Chat: via email dalla casella predefinita se il cliente non l'ha letta entro 2 minuti (D-093). "Letta" vale solo mentre la chat è aperta e visibile: la pagina che incorpora il widget gli dice quando si apre. Al massimo 20 email l'ora allo stesso destinatario; tentativi crescenti come §2, poi notifica a chi ha il ticket (o ai Super Amministratori).
- **Nuovo ticket email** scritto dal personale (REQ-SUP-001), dalla pagina Assistenza.
- **Chiavi:** cookie di accesso e token delle caselle sono cifrati con chiavi condivise da API e Worker in `DataProtection:KeysPath`, protette con DPAPI della macchina.
- Libreria: MimeKit.Core (MIT) per leggere e comporre le email.

### D-114 — Fase 3: tipi di pratica e fine del credito d'imposta
- Stato: **CONFERMATO**
- Data: 2026-12-15
- Decisione (dell'utente): nella Fase 3 entrano due tipi di pratica, **Servizio plus** (3 fasi, D-013) e **Dichiarazione dei redditi** (fasi da definire partendo dalla pipeline AC "DICHIARAZIONE DEI REDDITI 2026"). Con loro finiscono tutte le pipeline di erogazione in ActiveCampaign.
- Decisione (dell'utente): la linea **credito d'imposta** ("Investimenti Mezzogiorno", intermediari, CIM, Industria 4.0) **non serve più**. Non entra nel Hub in nessuna fase. Le sue pipeline e automazioni AC si archiviano (esportate) senza ricostruirle. Modifica D-054 (le linee attive passano da sei a cinque) e D-053 punto 3.
- Conseguenze: aggiornati `REQUIREMENTS.md` (PRA) e `AC_AUTOMATIONS_MIGRATION.md` (automazione 52 archiviata). Restano gli altri tipi di pratica come possibilità futura, aggiungibili da configurazione.

### D-115 — Dichiarazione dei redditi: da dove nasce (as-is)
- Stato: CONFERMATO (as-is, parziale)
- Data: 2026-12-15
- Fatto (dell'utente): la dichiarazione dei redditi è **compresa in alcuni abbonamenti** e si può anche **acquistare a parte** su WooCommerce.
- Fatto (dell'utente): per i clienti con abbonamento l'offerta AC si apre **alla firma del questionario** da parte del cliente, non per tutti a inizio campagna.
- Fatto (dal codice, 2026-12-15): nel codice della Piattaforma (`ConsulensNew`) non c'è un questionario della dichiarazione: la firma avviene fuori dalla Piattaforma.
- Da chiarire: dove firma il cliente e come lo viene a sapere AC; quali abbonamenti comprendono la dichiarazione.

### D-116 — Dichiarazione dei redditi ridisegnata nella Piattaforma
- Stato: **CONFERMATO** (decisione dell'utente, ripartizione confermata il 2026-12-15)
- Data: 2026-12-15
- Decisione (dell'utente): il processo della dichiarazione dei redditi **va ridisegnato** e si farà **tutto nella Piattaforma** (`ConsulensNew`): non si ricostruisce nel Hub il flusso attuale (questionario esterno, pipeline e automazioni AC).
- Conseguenze: le automazioni AC "Questionario firmato", "Delega firmata", "Assegnazione dichiarazione 2026", "Dichiarazione in lavorazione/evasa" e "Dichiarazione dei redditi | aggiunta tag" non si migrano così come sono; il loro destino dipende dal nuovo disegno. Le fasi attuali della pipeline AC non sono più il riferimento (D-114).
- Decisione (dell'utente, opzione A): la dichiarazione è una **pratica del Hub** (tipo "Dichiarazione dei redditi"), assegnata al micro team del cliente con fasi, SLA e note come le altre pratiche; la **Piattaforma** gestisce la parte del cliente (questionario, firma, documenti) e **avvisa il Hub**. Alternativa scartata: tutto in Piattaforma con il Hub in sola visualizzazione.
- Proposta (PROPOSTA AI): la Piattaforma è fonte di ciò che fa il cliente (questionario firmato, delega, documenti caricati) e lo comunica al Hub con eventi idempotenti tramite un'API del Hub (stesso schema delle credenziali di servizio di D-083, in senso inverso); il Hub è fonte dello stato di lavorazione interno e lo espone alla Piattaforma, che lo mostra al cliente. Le fasi del tipo di pratica si configurano nel Hub quando il nuovo processo sarà disegnato.
- Decisione (dell'utente): il nuovo processo (Piattaforma + pratica nel Hub) deve essere **pronto per la campagna dichiarativa 2027**; non si resta in ActiveCampaign per il 2027.
- Rischio (PROPOSTA AI): circa quattro mesi per l'analisi e lo sviluppo del nuovo processo in Piattaforma, della pratica nel Hub e degli eventi tra i due, con una sola persona (OI-32). Mitigazione proposta: la pratica di dichiarazione e gli eventi della Piattaforma hanno la priorità nella Fase 3, prima delle attività operative; la data di avvio della campagna 2027 va fissata per pianificare a ritroso.
- Decisione (dell'utente): il nuovo processo è **online entro fine marzo 2027** (come la campagna 2026, partita a fine marzo). Collaudo da completare prima di quella data.
- Decisione (dell'utente, 2026-12-15): la pratica di dichiarazione nel Hub usa **le stesse fasi della pipeline AC attuale**: Questionario firmato → Delega firmata → Precompilata richiesta → Precompilata scaricata → Dichiarazione in lavorazione → Evasa. Il dettaglio del nuovo processo (lato cliente in Piattaforma) si analizza più avanti.

### D-117 — Approvazione dei requisiti della Fase 3 (Pratiche e attività)
- Stato: **CONFERMATO**
- Data: 2026-12-15
- Decisione (dell'utente): approvati i requisiti della Fase 3 in `REQUIREMENTS.md`: **REQ-PRA-001…011** (pratiche Servizio plus e Dichiarazione dei redditi) e **REQ-ATT-001…007** (attività operative), comprese le proposte AI indicate nelle tabelle (fase "in attesa del cliente", creazione manuale, import delle offerte aperte di SERVIZI PLUS, viste e notifiche delle attività, riquadro "Il mio lavoro di oggi").
- Conseguenze: prossimi documenti da approvare insieme: modello dati, API e sicurezza della Fase 3. Il codice della Fase 3 parte dopo quella approvazione, cominciando dalla pratica di dichiarazione (scadenza fine marzo 2027, D-116).
- Prototipo navigabile (non approvato, materiale di discussione): https://claude.ai/artifact/UeyM6KFy3dd6HaYgAGWpSA.

### D-118 — Approvazione di modello dati, API e sicurezza della Fase 3
- Stato: **CONFERMATO**
- Data: 2026-12-15
- Decisione (dell'utente): approvati `DATABASE_SCHEMA.md` B.10–B.12 (pratiche, attività, allegati di lavoro), `API_SPECIFICATION.md` §1 Pratiche e Attività, §2 stato della dichiarazione, §7 eventi dalla Piattaforma, `SECURITY.md` §12.
- Conseguenze: sviluppo della Fase 3 sbloccato. Dipendenze dalla Piattaforma: stato degli ordini in `hub.Orders` (D-081) per la creazione automatica dei servizi plus; eventi della dichiarazione con il nuovo processo (D-116). Fino ad allora le pratiche si creano anche a mano (REQ-PRA-007).

### D-119 — Niente fork open source: tutto nel Hub
- Stato: **CONFERMATO**
- Data: 2026-12-15
- Decisione (dell'utente): ActiveCampaign, Tidio e ClickUp si sostituiscono **ricostruendo le funzioni nel Hub**, non integrando fork di prodotti open source (es. Mautic, Chatwoot, Plane/OpenProject). Riconferma D-045 (opzione C scartata) e il monolite di D-060.
- Precisazione dell'utente: i "fork" sono **moduli interni del Hub** che riprendono le funzioni dei tre strumenti — CRM e automazioni (ActiveCampaign → Fasi 3–4, 6), assistenza (Tidio/Zendesk → Fase 2, fatto), attività e progetti (ClickUp → Fasi 3 e 5) — nello stesso monolite, database e interfaccia.

### D-120 — Versione base di tutti i moduli rimasti
- Stato: **CONFERMATO**
- Data: 2026-12-15
- Decisione (dell'utente): dopo la Fase 3 si "chiude la base" del Hub: una **versione minima di CRM vendita, attivazione cliente, progetti ed email**, così ogni area del menu funziona; le parti avanzate restano nelle Fasi 4–6 complete (D-063 resta l'ordine delle fasi complete).
- Metodo (D-006): requisiti ridotti in `REQUIREMENTS.md` ("Versione base delle Fasi 4–6") da approvare, poi modello dati, API e sicurezza, poi codice.

### D-121 — Migrazione da ActiveCampaign all'avvio, da export dell'utente
- Stato: **CONFERMATO** (metodo) · regole di import: PROPOSTA AI in REQ-CRM-008
- Data: 2026-12-15
- Decisione (dell'utente): contatti e **tutte le offerte** si esportano da ActiveCampaign (CSV, a cura dell'utente: contatti già esportati il 2026-12-15) e si importano nel Hub **una volta online**. Le **note** servono sicuramente.
- Da verificare: se l'export CSV delle offerte contiene le note; se no, le note si scaricano con le API di AC (script di sola lettura, chiave in variabile d'ambiente).
- Dati del contatto da non importare: documento d'identità (tipo, numero, date), ID Stripe, indirizzi IP e user agent.

### D-122 — Approvazione dei requisiti della versione base delle Fasi 4–6
- Stato: **CONFERMATO**
- Data: 2026-12-15
- Decisione (dell'utente): approvati i requisiti di `REQUIREMENTS.md` "Versione base delle Fasi 4–6" (REQ-CRM-001…009, REQ-ATV-001…004, REQ-PRJ-001…005, REQ-EML-001…005), **comprese le proposte AI** in essi.
- Conseguenze: prossimi documenti da approvare insieme: modello dati, API e sicurezza della versione base; poi il codice nell'ordine CRM → attivazione → progetti → email.

### D-123 — Approvazione di modello dati, API e sicurezza della versione base delle Fasi 4–6
- Stato: **CONFERMATO**
- Data: 2026-12-15
- Decisione (dell'utente): approvati `DATABASE_SCHEMA.md` B.13–B.16, `API_SPECIFICATION.md` "CRM / Progetti / Email (base)", `SECURITY.md` §13.
- Conseguenze: sviluppo della versione base sbloccato, nell'ordine CRM → attivazione → progetti → email. Prima del primo invio con Brevo: accordo sul trattamento dei dati e SPF/DKIM/DMARC (§13.5). La conservazione dei lead persi (24 mesi, proposta) va confrontata con la politica esistente (D-069).

### D-124 — Migrazione da ActiveCampaign: contatti da export, il resto tramite API
- Stato: **CONFERMATO** (decisione dell'utente) · dettagli tecnici: PROPOSTA AI
- Data: 2026-12-15
- Contesto: gli export delle offerte dal sito AC (cinque CSV, solo offerte aperte) non contengono le note, né le offerte vinte o perse.
- Decisione (dell'utente):
  - i **contatti** si importano dall'export CSV (`ContattiAC.csv`);
  - **tutto ciò che è collegato** ai contatti si prende dalle **API v3** di ActiveCampaign: offerte di ogni stato con i campi personalizzati, pipeline e fasi, utenti, **note**, iscrizioni alle liste (disiscrizioni). Gli export CSV delle offerte non si usano;
  - nelle pipeline per regime, la fase "✔ Cambio commercialista effettuato" equivale ad attivazione **Operativo**.
- Corrispondenza delle fasi (PROPOSTA AI, presentata all'utente): Lead da contattare → Da contattare; In contatto, Follow up → In contatto; Abbonamento acquistato → vinta + attivazione "Affidamento"; Cambio commercialista in corso → vinta + "Cambio commercialista"; Apertura partita IVA in corso → vinta + "Apertura P.IVA"; Partita IVA aperta [deleghe] → vinta + "Deleghe"; Partita IVA [operativa] e Cambio commercialista effettuato → vinta + attivazione chiusa "Operativo". Servizi plus → pratica nella fase omonima; Dichiarazione dei redditi 2026 → pratica dichiarazione anno 2025. Le aperte ferme da oltre 90 giorni si chiudono "persa – nessuna risposta" (D-066). L'attivazione si crea solo se l'email corrisponde a un cliente della Piattaforma.
- Attuazione: script `tools/ac_export.py` (sola lettura, Python standard, chiave da variabili d'ambiente, massimo 4 richieste al secondo, file JSON Lines fuori dal repository). Esclude già in esportazione documenti d'identità, ID Stripe/PayPal, IP, user agent (D-121).
- Pipeline da importare (confermato dall'utente dopo l'esportazione del 2026-12-15: 28 pipeline, 30.050 offerte, 152.392 note):
  - **opportunità**: Regime forfettario, Regime semplificato, Regime ordinario e le tre pipeline personali "FORFETTARIO | <nome>";
  - **pratiche**: Servizi plus e "TEAM ALFONSO [SERVIZI PLUS]" (servizio plus), Dichiarazione dei redditi 2026 (dichiarazione, anno 2025);
  - **escluse**: credito d'imposta (Mezzogiorno, Intermediari, CIM MIB, CIM Crediciò, Industria 4.0: D-114), Risparmio fiscale e Report risparmio fiscale, "FORFETTARIO TEST IT (2)". Restano nell'archivio esportato.
  - offerte delle pipeline per regime segnate "persa" in una fase **successiva all'acquisto** (circa 620): il cliente **aveva pagato** ma non ha proseguito l'attivazione (risposta dell'utente) → opportunità **vinta**, senza attivazione aperta;
  - **partnership** (Affiliati offline/online, Influencer, Ordini professionali, Crowdfunding Opstart, Revolut: 55 aperte, 82 perse): fuori da questo import, **da gestire a parte** (decisione dell'utente); come e dove resta DA DECIDERE, con i propri requisiti. Le offerte restano intanto nell'archivio esportato. PROPOSTA AI: le note di offerte escluse entrano nella scheda del cliente solo se il contatto è già cliente della Piattaforma.
- Attuazione dell'import (PROPOSTA AI, nel perimetro confermato): comando del Worker `ac-import` con prova `--dry-run`. Regole: pipeline e fasi come sopra; perse prima dell'acquisto → persa "Altro" con nota "Chiusa come persa in ActiveCampaign"; vinte in fase precedente all'acquisto → vinta senza attivazione; pratiche servizio plus e dichiarazione solo per contatti clienti della Piattaforma, le perse non si importano, le vinte vanno nella fase finale; valore AC in centesimi; responsabile e autore delle note abbinati per email agli utenti del Hub (altrimenti vuoti); note delle offerte importate sull'opportunità o sulla pratica, note dei contatti nella scheda cliente se clienti, altrimenti sul contatto; note delle offerte non importate nella scheda cliente solo se clienti; disiscritti da una lista AC → nessuna email di marketing; consenso marketing dal CSV solo dalle colonne indicate in configurazione (nessuna per ora, DA DECIDERE). Le vendite importate senza attivazione non ne aprono una dal Worker: la apre il nuovo lancio dell'import. Prova sui dati reali (2026-12-15, database in memoria, senza clienti della Piattaforma): 28.827 contatti, 30.050 offerte lette, 20.354 opportunità, 117.599 note importate; nessun errore.
- Conseguenze: il comando di import del Worker legge `ContattiAC.csv` e i file dello script; le note di offerte e contatti vanno sull'opportunità, sulla pratica o sul cliente (REQ-CRM-008).

### D-125 — Email delle automazioni: restano in ActiveCampaign
- Stato: **CONFERMATO** (decisione dell'utente, analisi delle automazioni, Fase 4 completa)
- Data: 2026-12-15
- Decisione: le **email automatiche** (sequenze di attivazione, solleciti, rinnovi, call prenotate) restano scritte e inviate in **ActiveCampaign**. Il Hub le comanda tramite le API di AC; i testi non si riportano nel Hub. Conferma D-057 per le email automatiche; Brevo (D-058) resta per gli invii massivi del Hub.
- Conseguenze: ActiveCampaign resta attivo, come motore di invio delle email automatiche, fino alla Fase 6 completa. Le automazioni AC che oggi partono da un cambio di fase di una pipeline AC vanno riagganciate a un segnale mandato dal Hub, perché le pipeline passano al Hub (D-124). Contatti e consensi vanno tenuti allineati tra Hub e AC.
- Proposta AI da confermare nell'analisi: spostare in "Da ridisegnare" PRECOMPILATA RICHIESTA e PRECOMPILATA SCARICATA (sono della dichiarazione, D-116) e archiviare le tre automazioni del risparmio fiscale (pipeline non importate, D-124).

### D-126 — Chi crea le automazioni: anche i colleghi non tecnici
- Stato: **CONFERMATO** (decisione dell'utente, analisi delle automazioni)
- Data: 2026-12-15
- Decisione: le automazioni del Hub le creano e modificano **anche colleghi non tecnici, in autonomia**. Serve quindi l'**editor visuale a blocchi** previsto da D-070 (React Flow, blocchi Consulens, motore Elsa), non solo regole configurate dallo sviluppo.
- Conseguenze: i blocchi devono parlare la lingua del lavoro (pratiche, fasi, opportunità, attività, tag di ActiveCampaign), con controlli che impediscano errori costosi (invii ripetuti, cicli, automazioni attivate per sbaglio su migliaia di contatti).

### D-127 — Attivazione delle automazioni: chi la crea, dopo la simulazione
- Stato: **CONFERMATO** (decisione dell'utente, analisi delle automazioni)
- Data: 2026-12-15
- Decisione: un'automazione la **attiva direttamente chi la crea**, senza approvazione di un'altra persona.
- Protezioni (PROPOSTA AI, da confermare con i requisiti): simulazione obbligatoria prima dell'attivazione (su quante persone avrebbe agito nell'ultimo mese e con quali azioni); ogni attivazione, modifica e disattivazione nel registro delle modifiche; limiti automatici (stessa azione sulla stessa persona una sola volta per evento, blocco dei cicli tra automazioni, pausa automatica e notifica se un'automazione supera una soglia di esecuzioni in un'ora); pulsante per sospendere subito un'automazione.

### D-128 — Prenotazione delle call: Calendly
- Stato: **CONFERMATO (as-is)** (risposta dell'utente, analisi delle automazioni)
- Data: 2026-12-15
- Fatto: clienti e lead prenotano le call (deleghe, pre apertura P.IVA, consulenza gratuita + demo, consulenze) con **Calendly**.
- Proposta AI: il Hub riceve da Calendly gli eventi prenotata, annullata e no-show tramite webhook firmato (endpoint pubblico come il modulo lead), li collega al contatto o al cliente per email e li rende disponibili come **inizio** delle automazioni. Piano in uso: **Teams** (risposta dell'utente), che comprende i webhook.

### D-129 — Abbonamenti letti direttamente da WooCommerce
- Stato: **CONFERMATO** (decisione dell'utente, analisi delle automazioni) · perimetro sugli ordini da chiarire
- Data: 2026-12-15
- Decisione: il Hub legge gli **abbonamenti direttamente da WooCommerce** (WooCommerce Subscriptions), non dalla copia nella Piattaforma (`hub.Subscriptions`, A.5). Modifica D-081, che aveva scelto la Piattaforma come unica fonte e scartato la lettura diretta.
- Proposta AI: API REST di WooCommerce con una chiave in **sola lettura** (nei segreti del server), webhook di WooCommerce per i cambi di stato e controllo periodico di riallineamento; scheda cliente, filtri degli invii e inizi delle automazioni (rinnovo in arrivo, rinnovo fallito, abbonamento scaduto o annullato) usano questi dati.
- 2026-12-15 (utente): la lettura da WooCommerce è **transitoria**: in seguito il Hub leggerà di nuovo dalla Piattaforma, quando avrà i dati completi. Interpretazione AI, da confermare con i requisiti: vale per **abbonamenti e ordini**; la lettura sta dietro un'interfaccia unica, così il passaggio alla Piattaforma non tocca scheda cliente, pratiche, CRM e automazioni; la modifica alla Piattaforma di D-081 non blocca più servizi plus e opportunità vinta in automatico.
- Da chiarire: cosa fanno oggi le automazioni AC dei rinnovi e con quali tempi.

### D-130 — Approvazione dei requisiti delle automazioni
- Stato: **CONFERMATO** (approvazione dell'utente)
- Data: 2026-12-15
- Decisione: approvati i requisiti delle automazioni (REQ-AUT-001…014 in `REQUIREMENTS.md`), **comprese le proposte AI**: blocchi e stati, inizi, condizioni e azioni, allineamento con ActiveCampaign, Calendly, abbonamenti e ordini da WooCommerce (transitorio), protezioni, storico, permesso dedicato, ordine di migrazione, campi dei rinnovi in AC.
- Prossimo passo: modello dati, API e sicurezza delle automazioni da approvare, poi codice.

### D-131 — Approvazione di modello dati, API e sicurezza delle automazioni
- Stato: **CONFERMATO** (approvazione dell'utente)
- Data: 2026-12-15
- Decisione: approvati `DATABASE_SCHEMA.md` B.17, `API_SPECIFICATION.md` "Automazioni (Fase 4 completa)" e `SECURITY.md` §14, comprese le proposte AI (conservazione da allineare a D-069). Lo sviluppo delle automazioni è sbloccato.
- Dipendenze verificate: Elsa Workflows 3.11.3 (MIT, .NET 10), `@xyflow/react` 13.1 (MIT).

### D-132 — Esecuzione delle automazioni con Elsa Workflows (conferma di D-070)
- Stato: **CONFERMATO** (decisione dell'utente, 15/12/2026)
- Contesto: realizzata la gestione delle automazioni (bozze, simulazione, attivazione), l'AI ha proposto di eseguirle direttamente nel Worker del Hub senza Elsa (meno dipendenze, un solo stato da allineare).
- Decisione: si resta su **Elsa Workflows 3** come motore di esecuzione, come deciso in D-070. Elsa gestisce l'avanzamento e le attese (tempo, data, evento); lo storico leggibile resta nelle tabelle del Hub (`AutomationRuns`, `AutomationRunSteps`).
- Conseguenze: Elsa gira solo nel Worker, con persistenza nello schema `elsa` dello stesso database; ogni blocco Consulens è un'attività Elsa; nessuna interfaccia di Elsa esposta (SECURITY §14). Va tenuto allineato lo stato di Elsa con quello delle esecuzioni del Hub.

### D-133 — Ordine dei rilasci dei progetti completi (Fase 5)
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Decisione: la Fase 5 completa (REQ-PRJ-005, D-045) si sviluppa in tre rilasci:
  1. **Lavoro quotidiano**: cartelle negli spazi (comprese quelle dei micro team, D-046), sotto-attività, campi personalizzati, vista Tabella, modelli di attività e di progetto, **migrazione da ClickUp**. Dopo questo rilascio il lavoro quotidiano può passare nel Hub.
  2. **Pianificazione**: Gantt, dipendenze, tracciamento del tempo.
  3. **Il resto**: obiettivi e dashboard, chat interna, ricorrenze (bassa priorità, D-048), automazioni sui progetti (motore unico del Hub).
- Conseguenze: ClickUp resta attivo fino al collaudo del terzo rilascio (D-045); i requisiti si scrivono e si approvano per rilascio.

### D-134 — Migrazione da ClickUp: tutto lo storico
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Decisione: dal Hub si importano **tutti** i dati di ClickUp, aperti e chiusi: spazi, cartelle, liste, attività e sotto-attività, stati, checklist, campi personalizzati, commenti, tempo registrato, obiettivi. ClickUp è in uso da poco, quindi il volume è contenuto.
- Allegati: di solito non usati; si importano quelli presenti solo se pochi, altrimenti restano elencati nel rapporto di import (da verificare quando si leggono i conteggi).
- Metodo (PROPOSTA AI, come D-124): script `tools/clickup_export.py` lanciato dall'utente con il token personale di ClickUp in una variabile d'ambiente; sola lettura; file in una cartella fuori dal repository, da cancellare dopo l'import. L'analisi dei file legge solo struttura e conteggi.
- Collegamento ai clienti: email nel titolo o nella descrizione (D-047), con rapporto dei task non collegati.

### D-135 — Disdette: nuovo tipo di pratica
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Contesto: in ClickUp le disdette sono una lista (spazio Supporto clienti) con 169 attività, quasi tutte con l'email del cliente, e quattro stati: da elaborare, in elaborazione, abbonamento concluso, disdetta rifiutata.
- Decisione: nel Hub le disdette diventano un **tipo di pratica "Disdetta"** (modulo PRA), collegato al cliente, con fasi, scadenze e controllo dei tempi come le altre pratiche. Non sono attività di progetto.
- Proposte (PROPOSTA AI, da confermare nei requisiti del primo rilascio della Fase 5): fasi Da elaborare → In elaborazione → Abbonamento concluso / Disdetta rifiutata; collegamento all'abbonamento WooCommerce (D-129) con evento per le automazioni; la migrazione da ClickUp crea le pratiche nella fase corrispondente, con le date originali.

### D-136 — Sviluppo della Piattaforma: nel Hub
- Stato: **CONFERMATO** (decisione dell'utente) · chiude il punto aperto di D-043
- Data: 2026-12-16
- Contesto: in ClickUp lo spazio IT & Bugs ha 205 attività: bug segnalati, nuove proposte e 11 progetti di sviluppo, con stati da sviluppo software (backlog, in design, in sviluppo, in revisione, testing, pronto per pubblicazione, pubblicato).
- Decisione: bug, proposte e progetti di sviluppo restano **nel Hub**, come spazio e progetti (modulo PRJ), non in GitHub.
- Conseguenze: lo spazio IT si migra con i suoi stati personalizzati; i colleghi non tecnici segnalano e seguono i bug nel Hub. Un eventuale collegamento con GitHub (link a issue o pull request) non è previsto ora.

### D-137 — Funzioni poco usate di ClickUp: restano nel piano
- Stato: **CONFERMATO** (decisione dell'utente) · conferma D-045
- Data: 2026-12-16
- Contesto: l'esportazione di ClickUp (D-134) mostra campi personalizzati senza valori, nessun tempo registrato né stima, nessun obiettivo, checklist vuote; dipendenze in 13 attività, sotto-attività in 51.
- Decisione: campi personalizzati, tracciamento del tempo e obiettivi **restano nel piano** dei rilasci (D-133); ClickUp si spegne quando tutte le funzioni sono ricostruite (D-045).
- Alternativa scartata: rimandarle a funzioni future per spegnere ClickUp prima.

### D-138 — Attività con più persone: responsabile e partecipanti
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Contesto: in ClickUp 201 attività su 726 hanno due o più assegnatari; nel Hub ogni attività ha un solo assegnatario (persona o micro team, REQ-ATT-001).
- Decisione: ogni attività ha **un responsabile** (l'assegnatario attuale) e può avere **partecipanti**. I partecipanti seguono l'attività: ricevono le notifiche di commenti e cambi di stato e la vedono in "Attività che seguo"; non compare tra le loro scadenze.
- Vale per tutte le attività del Hub, non solo per quelle di progetto.
- Migrazione da ClickUp: il primo assegnatario diventa responsabile, gli altri partecipanti.

### D-139 — Approvazione dei requisiti del primo rilascio dei progetti completi
- Stato: **CONFERMATO** (approvazione dell'utente)
- Data: 2026-12-16
- Decisione: approvati REQ-PRJ-101…112 (Fase 5, primo rilascio "Lavoro quotidiano"), comprese le proposte: un livello di sotto-attività, priorità, tipi di campo personalizzato, fasi della pratica Disdetta, regole della migrazione da ClickUp.
- Prossimo passo: modello dati, API e sicurezza da approvare prima del codice.

### D-140 — Approvazione di modello dati, API e sicurezza del primo rilascio dei progetti completi
- Stato: **CONFERMATO** (approvazione dell'utente)
- Data: 2026-12-16
- Decisione: approvati DATABASE_SCHEMA B.18, API_SPECIFICATION "Progetti completi, primo rilascio" e SECURITY §15. Sviluppo del primo rilascio della Fase 5 sbloccato.

### D-141 — Dipendenze: spostamento automatico delle attività successive
- Stato: **CONFERMATO** (decisione dell'utente, 2026-12-16).
- Fatto (dall'esportazione ClickUp): 726 attività, 144 con scadenza, solo 5 con data di inizio; 13 attività con dipendenze, tutte del tipo "attende".
- Decisione: quando un'attività slitta, il Hub **sposta da solo** le date delle attività che dipendono da lei, mantenendone la durata, e a catena quelle successive. Le persone interessate (responsabili e partecipanti delle attività spostate) ricevono una notifica.
- Alternativa scartata: segnalare il conflitto senza spostare nulla.
- Proposte (PROPOSTA AI, da confermare con i requisiti del secondo rilascio): data di inizio facoltativa sulle attività; un solo tipo di dipendenza ("B inizia quando A è finita"); si sposta solo in avanti (se A si anticipa le successive restano dove sono); niente cicli di dipendenze; le attività fatte non si spostano.

### D-142 — Tracciamento del tempo: anche per cliente
- Stato: **CONFERMATO** (decisione dell'utente, 2026-12-16).
- Decisione: il tempo si registra sulle attività (timer e inserimento manuale, stima facoltativa) e serve sia all'organizzazione interna (totali per attività e progetto, stima rispetto al reale) sia a capire **quanto tempo richiede ogni cliente**: totale per cliente ricavato dalle attività collegate alla scheda cliente e **rapporto mensile per persona e per cliente**.
- Escluso: tempo fatturabile ed esportazione per la fatturazione (non ci sono servizi a ore).
- Visibilità: vedi D-143.

### D-143 — Chi vede il tempo delle singole persone
- Stato: **CONFERMATO** (decisione dell'utente, 2026-12-16).
- Decisione: ognuno vede il **proprio** tempo; i totali per attività, progetto e cliente sono visibili a chi vede quelle schede, senza dettaglio per persona. Il **rapporto per persona** lo vede solo chi ha un **permesso dedicato**, non assegnato a nessun ruolo di default; ogni consultazione è registrata nel registro degli accessi.
- Alternative scartate: solo la persona stessa; tutti vedono tutto.
- Nota: il rapporto per persona è un dato sull'attività dei dipendenti (Statuto dei lavoratori art. 4, informativa privacy ai dipendenti): da verificare con il consulente del lavoro prima della produzione. Aggiunto a OPEN_ISSUES.

### D-144 — Approvazione dei requisiti del secondo rilascio dei progetti completi
- Stato: **CONFERMATO** (approvazione dell'utente)
- Data: 2026-12-16
- Decisione: approvati REQ-PRJ-201…211 ("Pianificazione": data di inizio, Gantt, dipendenze con spostamento automatico, tracciamento del tempo, totali per cliente, rapporto per persona con permesso dedicato), comprese le proposte. Prossimo passo: modello dati, API e sicurezza.

### D-145 — Approvazione di modello dati, API e sicurezza del secondo rilascio dei progetti completi
- Stato: **CONFERMATO** (approvazione dell'utente)
- Data: 2026-12-16
- Decisione: approvati DATABASE_SCHEMA B.19, API_SPECIFICATION "Progetti completi, secondo rilascio" e SECURITY §16. Sviluppo del secondo rilascio della Fase 5 sbloccato.

### D-146 — Chat interna: completa nel Hub
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Decisione: il terzo rilascio dei progetti (D-133) comprende una **chat interna completa nel Hub**: canali per spazio e per progetto, messaggi diretti tra colleghi, in tempo reale, con menzioni, notifiche e allegati; un messaggio si può trasformare in attività.
- Alternative scartate: discussione solo per progetto (con Google Chat per il resto); nessuna chat nel Hub, con gli avvisi del Hub mandati in Google Chat.
- Da decidere con i requisiti: canali liberi oltre a quelli di spazio e progetto, gruppi nei messaggi diretti, conservazione dei messaggi.

### D-147 — Messaggi diretti: privati, con accesso eccezionale motivato
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Decisione: i messaggi diretti della chat (D-146) li leggono solo i partecipanti alla conversazione. Una persona con un **permesso dedicato**, non dato a nessun ruolo di default e non compreso nel Super Amministratore, può aprire una conversazione solo **scrivendo il motivo**; ogni apertura finisce nel registro degli accessi.
- Alternative scartate: nessun accesso oltre ai partecipanti; lettura libera per gli amministratori.
- Nota: l'accesso alle comunicazioni dei dipendenti va verificato con il consulente del lavoro prima della produzione (aggiunto a OI-37).

### D-148 — Dashboard dei progetti: già pronte
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Decisione: nel terzo rilascio (D-133) le dashboard sono **già pronte**, una per spazio e una per progetto, con riquadri fissi: attività per stato, in ritardo, in scadenza questa settimana, carico per responsabile (numero di attività aperte, non il tempo), tempo rispetto alla stima, avanzamento degli obiettivi. Filtri per periodo e per persona; non si compongono.
- Alternativa scartata: dashboard componibili da ogni persona con riquadri a scelta (possibile evoluzione futura).
- Nota: il tempo per persona resta solo nel rapporto con permesso dedicato (D-143).

### D-149 — Obiettivi: come in ClickUp
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Decisione: un obiettivo ha responsabile, scadenza e più **traguardi** di tipo numero (aggiornato a mano), sì/no, completamento di attività o progetti scelti (calcolato); l'avanzamento è la media dei traguardi. Gli obiettivi si raggruppano in cartelle di obiettivi.
- Alternativa scartata: obiettivi collegati solo a progetti e attività, senza traguardi numerici.

### D-150 — Attività ricorrenti: alla chiusura o a calendario, scelto per attività
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Decisione: per ogni attività ricorrente si sceglie se la copia successiva nasce **alla chiusura** della precedente (predefinito, come in ClickUp: niente copie accumulate) o **a calendario** (creata dal Worker alla data, anche se la precedente è aperta). Intervalli: giorni, settimane, mesi, anni, giorno preciso del mese. La copia porta descrizione, checklist, sotto-attività, responsabile, partecipanti e campi.
- Nota: oggi non ci sono attività ricorrenti (D-048).

### D-151 — Automazioni sui progetti: solo con il permesso delle automazioni
- Stato: **CONFERMATO** (decisione dell'utente)
- Data: 2026-12-16
- Decisione: le automazioni sui progetti usano lo stesso motore ed editor delle altre automazioni (D-070, D-133) e le crea solo chi ha `automations.manage` (D-126). Si aggiungono inizi (attività creata, cambio di stato, cambio di responsabile, scadenza vicina o passata, commento aggiunto, priorità cambiata) e azioni (cambia stato, assegna, aggiungi partecipante, cambia priorità o scadenza, crea sotto-attività, commenta, applica un modello).
- Alternativa scartata: automazioni create da chi gestisce il progetto, limitate a quel progetto.

### D-152 — Approvazione dei requisiti del terzo rilascio dei progetti
- Stato: **CONFERMATO** (approvazione dell'utente)
- Data: 2026-12-16
- Decisione: approvati REQ-PRJ-301…312 (chat interna, accesso eccezionale ai messaggi diretti, dashboard, obiettivi, attività ricorrenti, automazioni sui progetti, migrazione), comprese le proposte: canali liberi pubblici o privati, gruppi di messaggi diretti fino a 9 persone, funzioni dei messaggi, aggiornamento dei traguardi da parte del responsabile, copie a calendario create prima della scadenza.
- Conseguenze: si scrivono modello dati, API e sicurezza del terzo rilascio da approvare insieme.

### D-153 — Approvazione di modello dati, API e sicurezza del terzo rilascio dei progetti
- Stato: **CONFERMATO** (approvazione dell'utente)
- Data: 2026-12-16
- Decisione: approvati DATABASE_SCHEMA B.20, la sezione API "Progetti completi, terzo rilascio" e SECURITY §17. Lo sviluppo del terzo rilascio è sbloccato.

### D-154 — Chat: canale generale di tutta Consulens
- Stato: **CONFERMATO** (richiesta dell'utente, 16/12/2026)
- Decisione: la chat interna ha tre livelli: (1) il **canale dello spazio**, accessibile a tutto il team dello spazio (a tutti per gli spazi condivisi); (2) i **messaggi privati** tra colleghi, visibili solo ai partecipanti (D-147); (3) un **canale generale "Consulens"** per tutti i team e tutto il personale.
- Conseguenze: il canale generale è uno solo, si crea da solo e ci entra ogni collega attivo che usa la chat; non si lascia e nessuno ne toglie i membri (si può silenziare); i Super Amministratori ne sono amministratori, quindi solo loro scrivono @canale a tutti (regola dei canali con più di 20 membri, SECURITY §17). Integra REQ-PRJ-301.

### D-155 — (sul .21 modificata da D-158) Lettura dei dati della Piattaforma tramite API
- Stato: **CONFERMATO** (decisione dell'utente, 16/12/2026) · sostituisce la parte "Lettura" di D-079
- Decisione: il Hub legge i dati della Piattaforma (anagrafica, profilo fiscale, deleghe, commercialisti, ricerca dei clienti) **solo tramite API della Piattaforma**, come già per la scrittura. Il Hub non accede al database `Consulens`: le viste `hub.*` (`db/platform/hub-views.sql`) e l'utente SQL in sola lettura non si usano.
- Conseguenze:
  - nel repository `ConsulensNew` vanno costruite le API di lettura, autenticate come quelle di scrittura; contratto da scrivere in API_SPECIFICATION.md e da approvare;
  - nel Hub la lettura tramite `PlatformDbContext` va sostituita da un client delle API; la ricerca globale e il collegamento dei lead ai clienti vanno adattati;
  - finché le API non ci sono, il Hub funziona senza `ConnectionStrings:Platform`: scheda cliente, ricerca dei clienti e collegamento automatico dei lead rispondono "dati dei clienti non ancora collegati";
  - sul .21 lo script delle viste **non** si esegue (DEPLOYMENT.md).
- Contratto in bozza: API_SPECIFICATION §2bis (copia locale nel Hub aggiornata dalle API, proposta AI), da approvare.


### D-156 — Indirizzo del Hub di test: hub.consulens.online
- Stato: **CONFERMATO** (decisione dell'utente, 16/12/2026)
- Decisione: il Hub installato sul .21 risponde su **`https://hub.consulens.online`**, sottodominio del DNS gestito su SiteGround.
- Conseguenze: record DNS su SiteGround verso l'indirizzo pubblico che porta al .21; certificato HTTPS per `hub.consulens.online` sul sito IIS; indirizzi di ritorno di Google su questo dominio (`/signin-google`, `/api/v1/me/gmail/callback`). Da decidere con chi gestisce la rete: se il Hub è raggiungibile da tutta Internet (protetto dall'accesso Google del dominio aziendale) o solo dalla rete aziendale/VPN, lasciando pubblici solo widget, modulo lead e webhook.

### D-157 — Approvazione del contratto delle API di lettura della Piattaforma
- Stato: **CONFERMATO** (approvazione dell'utente, 16/12/2026)
- Decisione: approvato API_SPECIFICATION §2bis: tre API di lettura nella Piattaforma (elenco clienti a pagine con impronta, dettaglio del cliente con profilo fiscale e deleghe, commercialisti) e **copia locale in sola lettura** nel database del Hub (schema `platform`), aggiornata dal Worker ogni 15 minuti, all'apertura della scheda cliente e dopo le scritture del Hub.
- Conseguenze: i dati anagrafici e fiscali dei clienti sono copiati nel Hub (solo i campi del contratto): la copia va citata nel registro dei trattamenti, si cancella con la cancellazione GDPR del cliente e quando il cliente non compare più nella Piattaforma. Sviluppo sbloccato nel Hub e nella Piattaforma (insieme alle API di scrittura di §2, D-090).

### D-158 — Hub di test: clienti dalle viste del database Consulens di test
- Stato: **CONFERMATO** (decisione dell'utente, 17/12/2026) · modifica D-155 per il .21
- Decisione: per ora il Hub del .21 legge i clienti dalle viste in sola lettura `hub.*` del database `Consulens` **di test** dello
  stesso server, come previsto da D-079 (`db/platform/hub-views.sql`, ruolo `hub_reader`, identità Windows del sito e del Worker,
  nessuna password). Nessun accesso alla Piattaforma di produzione e nessun dato reale dei clienti nel Hub di test.
- Motivo: la Piattaforma non ha API per i clienti (verificato 17/12/2026: solo login, fatture, licenze, VIES e ordini WooCommerce
  per amministratori) e le API di lettura di D-157 non vengono pubblicate: restano nel branch locale `feature/hub-api` di ConsulensNew.
- Conseguenze: il Hub sceglie la fonte dalla configurazione: con `ConnectionStrings:Platform` legge le viste, senza legge la copia
  locale di D-157 (che resta nel codice, ferma). Le scritture verso la Piattaforma (commercialista, micro team, D-090) restano in coda.
- Da decidere prima della produzione: fonte dei clienti reali (viste sul database di produzione, come D-079, o API).

### D-159 — ActiveCampaign e ClickUp: allineamento periodico nel Hub tramite API
- Stato: **CONFERMATO** (decisione dell'utente, 17/12/2026) · modifica D-124 e D-134 (import una tantum dai file esportati).
- Decisione: fino allo spegnimento di ActiveCampaign e ClickUp, il Worker legge periodicamente le loro API e aggiorna i dati nel
  database del Hub (contatti, offerte, note, pratiche nate dalle offerte; spazi, progetti, attività, commenti, disdette): nuovi elementi
  e modifiche, in modo progressivo. ActiveCampaign e ClickUp restano la fonte: finché l'allineamento è attivo, nel Hub quei dati si
  consultano ma non si modificano.
- Conseguenze: l'import dai file esportati resta solo per il primo caricamento; le chiavi API stanno solo sul server (variabili
  d'ambiente); le letture sono incrementali (solo ciò che è cambiato dall'ultima lettura), nel rispetto dei limiti delle API.
- Pratiche nate da un'offerta AC (attivazione, servizio plus, dichiarazione): **seguono ActiveCampaign** (decisione dell'utente,
  17/12/2026). Quando l'offerta cambia fase, l'allineamento aggiorna anche la fase della pratica; finché l'allineamento è attivo la fase
  di queste pratiche non si cambia nel Hub (attività e note del Hub restano). Alternativa scartata: pratica indipendente da AC dopo la
  creazione.
- Disdette di ClickUp: seguono lo stato della loro attività in ClickUp, con la stessa regola delle pratiche nate da AC.
- Frequenza: **ogni 15 minuti** (decisione dell'utente, 17/12/2026, dopo la stima del carico: 10–50 richieste per giro, circa l'1%
  dei limiti di AC e ClickUp), configurabile; ogni lettura prende solo ciò che è cambiato.
- Da decidere: come si spegne (per sistema) al passaggio definitivo al Hub.

### D-160 — Approvazione dei requisiti dell'allineamento con ActiveCampaign e ClickUp
- Stato: **CONFERMATO** (approvazione dell'utente, 17/12/2026).
- Decisione: approvati i requisiti REQ-SYN-001…009 (`REQUIREMENTS.md`, sezione SYN), comprese le proposte su persone, stato
  dell'allineamento, spegnimento per sistema e sicurezza. Prossimo passo: modello dati, API e sicurezza da approvare prima del codice.

### D-161 — Approvazione di modello dati, API e sicurezza dell'allineamento con ActiveCampaign e ClickUp
- Stato: **CONFERMATO** (approvazione dell'utente, 17/12/2026).
- Decisione: approvati `DATABASE_SCHEMA.md` B.21, la sezione "Allineamento" di `API_SPECIFICATION.md` e `SECURITY.md` §18: giro
  incrementale ogni 15 minuti più giro completo notturno; tabelle `SyncStates` e `SyncRuns`; elementi cancellati all'origine marcati e
  non cancellati (attività nel cestino); sola lettura nel Hub con 409 `source_managed`; invio di comandi ad AC separato dalla lettura
  (`Modules:ActiveCampaign:SendCommands`, spento per default). Sviluppo sbloccato.
- Nota di sviluppo (17/12/2026): i giri sono registrati nella tabella esistente `IntegrationRuns` invece di una nuova `SyncRuns`; nei DTO il
  campo si chiama `managedBy` (pieno solo se l'allineamento del sistema è acceso) invece di `source`. L'invio dei comandi ad ActiveCampaign è
  separato dalla lettura (`Modules:ActiveCampaign:SendCommands`, spento in mancanza di indicazione) e resta spento sul .21.

### D-162 — Attivazioni separate per regime: tre tipi di pratica
- Stato: **CONFERMATO** (decisione dell'utente, 17/12/2026) · modifica REQ-ATV e DATABASE_SCHEMA B.14
- Decisione: al posto del solo tipo "Attivazione cliente" ci sono tre tipi di pratica: **Attivazione forfettario**, **Attivazione
  semplificato**, **Attivazione ordinario**. Ognuno ha la sua bacheca e le sue fasi: all'inizio le stesse di oggi (Affidamento, Cambio
  commercialista, Apertura P.IVA, Deleghe, Operativo), poi modificabili separatamente.
- Il tipo si sceglie dal **regime dell'opportunità vinta** (import, allineamento con ActiveCampaign, vendita vinta nel Hub). Le attivazioni
  già importate sul .21 vengono spostate nel tipo del regime della loro opportunità.
- Motivo: un'unica bacheca con tutti i regimi diventa confusionaria.
- Vendita senza regime (decisione dell'utente, 17/12/2026): **il regime è obbligatorio per vincere**. Nel Hub una vendita si segna vinta
  solo con forfettario, semplificato o ordinario ("Altro" non basta). Se è vinta in automatico da un acquisto (REQ-CRM-006) senza regime,
  l'attivazione si apre appena il commerciale lo indica. Le attivazioni da ActiveCampaign hanno sempre il regime (dalla pipeline).
  Alternative scartate: attivazione nel forfettario per difetto; quarta bacheca "da smistare".

### D-163 — Nuova grafica del Hub secondo il Figma "Schermate attuali"
- Stato: **CONFERMATO** (decisione dell'utente, 17/12/2026) · aggiorna D-089 (struttura) e `UI_UX_GUIDELINES.md`
- Decisione: tutte le schermate del Hub si ridisegnano secondo il file Figma `LcRigo7He0z4DFF9Ui22tV` (pagina "Schermate attuali",
  con la sezione "Componenti" come riferimento per menu, schede, pulsanti, filtri ed etichette). Struttura: menu laterale **richiudibile**
  (72px solo icone, 300px aperto, scelta ricordata nel browser) su `#f0f7ff`; area di lavoro `#f2f5fa` con le pagine in **card bianche**
  (bordo `#dbe7fa`, raggio 16px, margine 12px); intestazione con titolo, sottotitolo o percorso, campanella e **persone online**; schede di
  filtro a pillola con pallino colorato; filtri a tendina arrotondati.
- Perimetro (decisione dell'utente, 17/12/2026): **restyling più le funzioni nuove** mostrate nel Figma, cioè la pagina **Lead**
  (REQ-CRM-010), le **persone online** nell'intestazione (REQ-HUB-004) e le schermate marcate "(proposta)": Impostazioni assistenza con
  menu a sinistra (Risposte predefinite, Categorie e tag, Orari e tempi di risposta, Caselle email), Email come elenco di invii e
  dettaglio dell'invio con andamento ed esclusioni. Le proposte usano dati e API già esistenti.
- Nomi nel menu: "Vendite" diventa **Pipeline contatti** (stesso indirizzo `/vendite`), "Assistenza" nel CRM diventa **Chat Assistenza**.
- Alternative scartate: solo restyling con le funzioni nuove rinviate; nuove schermate solo lato frontend.

### D-164 — Allineamento immediato con ActiveCampaign e ClickUp (webhook): prossima implementazione
- Stato: **CONFERMATO come funzionalità futura** (richiesta dell'utente, 18/12/2026) · estende D-159. Requisiti, modello dati, API e
  sicurezza da scrivere e approvare prima del codice (REQ-SYN-010, oggi FUTURA).
- Decisione: oltre al giro ogni 15 minuti (D-159), il Hub deve aggiornarsi **subito** quando qualcosa cambia in ActiveCampaign o in
  ClickUp, ricevendo le loro notifiche (webhook) invece di aspettare il giro successivo.
- Proposta AI (da confermare con i requisiti):
  - ActiveCampaign: webhook su contatto aggiunto/modificato, offerta aggiunta/modificata o cambio di fase, nota aggiunta; ClickUp: webhook
    registrato via API sugli eventi delle attività (create, aggiornate, cambio stato, commenti), con verifica della firma (`X-Signature`).
  - La notifica entra in coda e il Worker rilegge dall'API solo l'elemento indicato, con le stesse regole del giro periodico (sola lettura,
    persone per email, pratiche e disdette che seguono la fonte). Nessun dato preso alla cieca dal corpo della notifica.
  - Il giro ogni 15 minuti e quello notturno restano come rete di sicurezza per le notifiche perse.
  - Endpoint pubblici con segreto nell'indirizzo o firma, come i webhook già previsti (Brevo, WooCommerce, AC disiscrizioni).
- Dipende da: Hub raggiungibile da Internet per i webhook (D-061 reverse proxy, D-156 esposizione ancora da decidere) e chiavi API
  configurate sul server.

