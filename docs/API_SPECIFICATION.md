# API_SPECIFICATION

> Stato: **Fase 1 APPROVATA (D-083)** · **Fase 2 (§1 Assistenza, §4, §5, §6) APPROVATA (D-105)** · **Fase 3 (§1 Pratiche e Attività, §2 stato dichiarazione, §7) APPROVATA (D-118)**. Deriva da D-079 (viste + API), D-080 (requisiti), D-082 (modello dati).
> Identificatori in inglese (D-007).

Tre interfacce:

1. **API del Hub** (`/api/v1/...`) — usata solo dal frontend React del Hub.
2. **API della Piattaforma per il Hub** (`/api/hub/v1/...` su `ConsulensNew`) — scritture verso la Piattaforma (D-079).
3. **Viste di contratto** `hub.*` — lettura, definite in `DATABASE_SCHEMA.md` §A.

---

## Regole comuni

| Aspetto | Regola |
|---|---|
| Formato | JSON, UTF-8, date ISO 8601 in UTC, importi come stringa decimale (`"89.00"`) + `currency` |
| Versione | nel percorso (`/v1`); un cambio incompatibile crea `/v2` |
| Errori | [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) `application/problem+json` con `type`, `title`, `status`, `detail`, `traceId` |
| Paginazione | a cursore: `?cursor=…&limit=…` (max 100); risposta `{ "items": [...], "nextCursor": "…" \| null }` |
| Concorrenza | le risorse modificabili espongono `ETag` (da `Version`, es. `"3"`) e il campo `version`; le modifiche richiedono `If-Match`, altrimenti `428`; conflitto `412` |
| Idempotenza | ogni `POST` che crea o invia accetta `Idempotency-Key` (UUID); la stessa chiave restituisce la stessa risposta per 24 h |
| Tracciamento | `traceparent` (W3C) propagato fino alle chiamate verso la Piattaforma |
| Audit | ogni scrittura produce una voce in `AuditLog`; ogni lettura di scheda/profilo fiscale una voce in `AccessLog` (D-025) |

---

## 1. API del Hub (frontend → backend)

### Autenticazione
- Login con Google Workspace (OIDC, D-023), solo dominio aziendale e solo `StaffUsers.IsActive`.
- Sessione con **cookie** `HttpOnly`, `Secure`, `SameSite=Strict` (backend-for-frontend: nessun token nel browser) + protezione anti-CSRF sulle richieste che modificano dati.

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/auth/login` | Avvia il login Google | REQ-ORG-001 |
| `POST /api/v1/auth/logout` | Termina la sessione | |
| `GET /api/v1/me` | Utente corrente e permessi effettivi (`permissions`) | REQ-ORG-004 |

### Clienti e scheda
| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/customers?q=&filter=all\|active\|disabled\|unassigned&cursor=&limit=` | Elenco clienti, più recenti prima; ricerca su nome, denominazione, email, telefono, CF, P.IVA; con il commercialista assegnato | REQ-CLI |
| `GET /api/v1/customers/summary` | Totali per gli indicatori dell'elenco (tutti, attivi, disattivati, senza commercialista) | REQ-CLI |
| `GET /api/v1/customers/{customerId}` | **Intestazione**: anagrafica, stato, tag, micro team, abbonamento principale e avviso rinnovo fallito. Registra l'accesso | REQ-CLI-001, 008, 009 |
| `GET /api/v1/customers/{customerId}/tax-profile` | Profilo fiscale e deleghe. Registra l'accesso (sezione `TaxProfile`) | REQ-CLI-002, 009 |
| `GET /api/v1/customers/{customerId}/subscriptions` | Abbonamenti (piano, stato, rinnovo, metodo, prossimo tentativo, ticket videocall) | REQ-CLI-007 |
| `GET /api/v1/customers/{customerId}/orders?cursor=` | Acquisti e pagamenti | REQ-CLI-003 |
| `GET /api/v1/customers/{customerId}/timeline?types=note,contact&cursor=&limit=&includeDeleted=` | Cronologia composta in lettura, più recente prima; il cursore è l'istante dell'ultima voce vista. Oggi: note e contatti; pagamenti, pratiche ed eventi di sistema si aggiungono con D-081 e la Fase 3. `includeDeleted` vale solo per il Super Amministratore | REQ-CLI-004 |
| `GET /api/v1/customers/{customerId}/links` | Collegamenti a Piattaforma e ordini WooCommerce: elenco `{ kind, label, url }` dai modelli di indirizzo in configurazione (`CustomerLinks`, D-090); solo `https`, un modello vuoto nasconde il collegamento | REQ-CLI-010 |

Esempio (intestazione, abbreviato):
```json
{
  "customerId": 1234,
  "firstName": "Laura", "lastName": "Bianchi", "businessName": null,
  "email": "laura.bianchi@esempio.it", "phone": "+39…",
  "vatNumber": "…", "acquiredAt": "2023-03-15T00:00:00Z",
  "status": "operational",
  "microTeam": { "id": "…", "advisor": { "staffUserId": "…", "name": "Marco Conti" }, "taxAnalysts": [ { "staffUserId": "…", "name": "Sara Ricci" } ] },
  "subscription": { "status": "on-hold", "planName": "Forfettario Annuale", "nextPaymentDate": "…", "paymentRetryDate": "…" },
  "alerts": [ { "kind": "failedRenewal", "since": "2026-11-28", "lastContactAt": null } ]
}
```

### Note e contatti
| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `POST /api/v1/customers/{customerId}/notes` | Nuova nota: `{ "body": "…", "mentionedStaffUserIds": [...] }` (testo semplice, max 10.000 caratteri; solo personale attivo, max 20; notifica ai menzionati) | REQ-CLI, D-034 |
| `PATCH /api/v1/notes/{noteId}` | Modifica nota (solo autore o Super Amministratore; `If-Match`); i nuovi menzionati ricevono la notifica | |
| `DELETE /api/v1/notes/{noteId}` | Cancellazione logica (`If-Match`), solo autore o Super Amministratore | D-078 |
| `POST /api/v1/notes/{noteId}/restore` | Recupero di una nota cancellata (solo Super Amministratore, `If-Match`) | D-078 |
| `POST /api/v1/customers/{customerId}/contact-logs` | "Registra contatto": `reason` (`FailedRenewal`, `Other`), `channel` (`Phone`, `Email`, `WhatsApp`, `Other`), `outcome` (`Reached`, `NoAnswer`, `LeftMessage`, `Other`), `notes` facoltative; non modificabile | REQ-CLI-008 |

### Cambio commercialista
| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `POST /api/v1/customers/{customerId}/advisor-change` | Richiede il cambio: corpo `{ "microTeamId": "…", "reason": "…" }`. Risponde `202 Accepted` con l'id dell'operazione; scrive nell'outbox e chiama la Piattaforma (§2) | REQ-CLI-006, D-016 |
| `GET /api/v1/operations/{operationId}` | Stato dell'operazione (`pending`, `completed`, `failed` con motivo) | |

### Organizzazione (Super Amministratore e chi ha il permesso)
| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET/POST /api/v1/staff`, `PATCH /api/v1/staff/{id}` | Personale (abilita, disabilita, segna "uscito") | REQ-ORG-001, D-077 |
| `GET/POST /api/v1/teams`, `PATCH /api/v1/teams/{id}`, `PUT /api/v1/teams/{id}/members` | Team e componenti | REQ-ORG-002 |
| `GET/POST /api/v1/micro-teams`, `PATCH /api/v1/micro-teams/{id}`, `PUT /api/v1/micro-teams/{id}/members` | Micro team; ogni modifica va in outbox verso la Piattaforma | REQ-ORG-003, D-022 |

Regole implementate (Fase 1):
- `PATCH /staff/{id}`: `displayName`, `isActive`, `isSuperAdmin` (solo un Super Amministratore; resta sempre almeno un Super Amministratore attivo); `hasLeft: true` registra l'uscita (D-077), da sola e senza ritorno. Disattivazione o uscita: fine delle appartenenze a team e micro team e revoca prioritaria verso la Piattaforma; rifiutata (`409`) per il commercialista di un micro team attivo finché i suoi clienti non sono riassegnati.
- `PATCH /micro-teams/{id}`: `name`, oppure `isActive: false` (disattivazione, non reversibile). `PUT .../members`: `{ "taxAnalystStaffUserIds": [...] }`; il commercialista non può essere anche tax analyst; un commercialista guida un solo micro team attivo.
- `PUT /teams/{id}/members`: `{ "staffUserIds": [...] }`, solo persone attive; lo storico resta (`FromDate`/`ToDate`).
- Errori: `404`, `409` (regola), `412` (versione superata), `422` (dati non validi), `428` (`If-Match` mancante), con `detail` in italiano da mostrare all'utente.
| `GET /api/v1/permissions` | Catalogo dei permessi (codice, gruppo, descrizione) | REQ-ORG-004 |
| `GET /api/v1/roles`, `PUT /api/v1/roles/{id}/permissions` (If-Match) | Ruoli e permessi; la modifica solo da Super Amministratore, registrata nell'audit; `422` per codici sconosciuti | REQ-ORG-004, 005 |
| `GET /api/v1/audit?entityType=&entityId=&cursor=` | Consultazione audit (sola lettura); permesso `audit.read` | REQ-ORG-006 |
| `GET /api/v1/integrations/status` | Stato di outbox, sincronizzazioni, ultimi errori | D-078 |

### Ricerca e notifiche
| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/search?q=&types=customer,order,practice,ticket&limit=` | Ricerca globale, risultati raggruppati per tipo (`groups[]` con `items[]`: titolo, sottotitolo, `url`) e `indexUpdatedAt`. Ogni parola deve comparire; maiuscole e accenti non contano; almeno 2 caratteri; max 20 per tipo. Oggi `customer` e `practice` (pratiche per numero `PR-123`, servizio e dati del cliente, aperte per prime; solo con `cases.read`) | REQ-HUB-002 |
| `GET /api/v1/notifications?filter=all\|unread\|mentions&cursor=` | Centro notifiche | REQ-HUB-003 |
| `GET /api/v1/notifications/unread-count` | Numero di non lette per la campanella (interrogato ogni 30 s finché non c'è SignalR) | REQ-HUB-003 |
| `POST /api/v1/notifications/{id}/read`, `POST /api/v1/notifications/read-all` | Segna come lette; la notifica di un'altra persona risponde 404 | REQ-HUB-003 |
| `GET/PUT /api/v1/me/notification-preferences` | Canali per tipo (Hub, email) | D-072 |
| SignalR `/hubs/notifications` | Notifiche in tempo reale (`notificationCreated`, `unreadCountChanged`) | |

### Assistenza (Fase 2, solo con `Modules:Support:Enabled`)
Con il modulo spento tutti questi percorsi rispondono `404` (D-040). Permessi nuovi: `support.read`, `support.reply`, `support.configure` (aperti per tutti come D-091, `support.configure` per le caselle email solo Super Amministratore).

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/support/conversations?view=queue\|mine\|all&status=&channel=&categoryId=&tagId=&q=&cursor=` | Coda condivisa (`queue` = Nuove), le mie, tutte; ogni conversazione ha `sla: { kind: Chat\|Ticket\|Fiscal, targetMinutes, elapsedMinutes, state: Ok\|Warning\|Breached }` o `null` se nessun obiettivo è in corso (D-107) | REQ-SUP-004, 010, D-092 |
| `GET /api/v1/support/conversations/{id}` | Dettaglio con cliente (scheda sintetica se collegato), stato, assegnazione, categoria, tag, collegamenti (`links`: `{ id, targetType, targetId, label, createdAt, createdBy }`), `ETag` | REQ-SUP-002 |
| `GET /api/v1/support/conversations/{id}/messages?before=` | Messaggi e note interne in ordine, con allegati | REQ-SUP-005 |
| `POST /api/v1/support/conversations/{id}/take` | Presa in carico: `409` con il nome di chi l'ha già presa (si può forzare con `?force=true`, registrato) | D-092, brief §12 |
| `POST /api/v1/support/conversations/{id}/messages` | Risposta al cliente o nota interna: `{ kind: "reply"\|"note", body, attachmentIds[], mentions[] }` (`Idempotency-Key`). Una risposta porta lo stato a "In attesa del cliente"; se il cliente non è collegato parte l'email (D-093) | REQ-SUP-005, 014 |
| `PATCH /api/v1/support/conversations/{id}` | Stato (`Resolved`, riapertura), assegnatario, micro team, categoria, tag, oggetto (`If-Match`) | REQ-SUP-004, 007, 017 |
| `POST /api/v1/support/conversations` | Nuovo ticket scritto dall'operatore a un cliente o contatto, inviato da una casella scelta | REQ-SUP-001 |
| `GET /api/v1/support/conversations/{id}/link-options?type=Delegation` | Deleghe del cliente collegato `{ targetType, targetId, label, isActive, linked }`; vuoto se la conversazione non ha un cliente. Richiede anche `customers.taxProfile` e registra l'accesso (sezione `Delegations`) | REQ-SUP-008, D-110 |
| `POST /api/v1/support/conversations/{id}/links` | `{ targetType, targetId }`: oggi solo `Delegation` (D-110); abbonamento e ordine dopo D-081; fattura, F24, dichiarazione richiedono nuove viste `hub.*` (da definire con il DBA); pratica, opportunità e attività con le fasi 3–4. Altri tipi `422`, delega già collegata `409`, delega di un altro cliente `422`. Richiede anche `customers.taxProfile`; accetta `Idempotency-Key` | REQ-SUP-008 |
| `DELETE /api/v1/support/conversations/{id}/links/{linkId}` | Scollega (`204`) | REQ-SUP-008 |
| SignalR `/hubs/support` | `conversationCreated`, `messageAdded`, `conversationUpdated`, `agentTyping` ("sta rispondendo", D-092) | REQ-SUP-018 |
| `POST /api/v1/support/attachments` (multipart, campo `file`), `GET /api/v1/support/attachments/{id}[?preview=true]` | Caricamento (max 25 MB, `422` se vuoto o troppo grande) con controllo antivirus immediato: la risposta dice `scanStatus`; poi l'`id` va in `attachmentIds` del messaggio (max 10). Download sempre come file; `preview=true` mostra solo immagini verificate. Ogni download è registrato nel registro accessi; `409` se il controllo è ancora in corso, `410` se bloccato (D-111) | REQ-SUP-015 |
| `GET/POST/PATCH/DELETE /api/v1/support/canned-responses` | Risposte predefinite (tutti, D-102), con audit; `PATCH` e `DELETE` con `If-Match`; variabili non previste → `422` | REQ-SUP-009 |
| `POST /api/v1/support/canned-responses/{id}/render?conversationId=` | Testo con le variabili sostituite e `missing[]` per le variabili senza dato | D-102 |
| `GET/POST/PATCH /api/v1/support/categories`, `.../tags` | Configurazione (`support.configure`; un tag si crea anche lavorando, con `support.reply`); `GET .../tags?includeInactive=true` per la configurazione | REQ-SUP-007 |
| `GET/PUT /api/v1/support/settings` | Orari, festività, chiusura automatica, SLA come un unico documento: `{ autoCloseDays, sla: { chatFirstResponseMinutes, ticketFirstResponseHours, fiscalResponseDays }, hours: [{ dayOfWeek, opensAt, closesAt }], holidays: [{ date, name }] }`; `GET` per tutti (con `hoursDescription` e `revision` = `ETag`), `PUT` solo Super Amministratore con `If-Match` | REQ-SUP-003, 010 |
| `GET/POST/PATCH /api/v1/support/mailboxes`, `POST …/{id}/authorize` (restituisce l'indirizzo di Google), `POST …/{id}/disconnect`, `GET …/mailboxes/callback` (ritorno da Google, poi alla pagina delle caselle) | Caselle collegate e autorizzazione Google della singola casella: tutti le vedono, solo il Super Amministratore le cambia (§6, D-113) | D-097, D-100 |
| `POST /api/support/v1/widget/conversations/{id}/read` | La chat aperta e visibile mostra i messaggi fino a `messageId`: quelle risposte non vanno per email (D-093) | REQ-SUP-014 |
| `GET /api/v1/support/stats?from=&to=` | Giorni d'ufficio (Europe/Rome), predefinito gli ultimi 30, massimo 366: conversazioni nate nel periodo, risolte, aperte adesso, nuove al giorno, per canale e categoria; mediana e media in minuti lavorativi di prima risposta e risoluzione; prime risposte entro l'obiettivo per tipo (D-107); voti (media e distribuzione 1–5). `422` per periodi non validi | REQ-SUP-011 |
| `GET /api/v1/customers/{id}/conversations` | Conversazioni del cliente nella scheda e nella cronologia | REQ-SUP-002 |

Fuori dalla Fase 2: "crea attività dal ticket" (REQ-SUP-006) arriva con il modulo attività (Fase 3): `POST /api/v1/tasks` con `conversationId`.

### Pratiche (Fase 3)
Permessi nuovi (catalogo D-091, aperti nel ruolo "Personale"): `cases.read`, `cases.write`, `cases.configure` (tipi, fasi e prodotti: solo Super Amministratore, REQ-PRA-002).

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/cases/board?typeId=&microTeamId=&responsibleId=&mine=&service=&late=` | Bacheca: fasi del tipo con le pratiche aperte e le evase degli ultimi 30 giorni; ogni pratica con `sla: { kind: Start\|Stuck, elapsedDays, targetDays, state: Ok\|Warning\|Breached }` o `null` | REQ-PRA-005, 009 |
| `GET /api/v1/cases?typeId=&stageId=&status=open\|closed\|all&microTeamId=&responsibleId=&mine=&customerId=&q=&sort=&cursor=` | Elenco ordinabile e filtrabile | REQ-PRA-009 |
| `GET /api/v1/cases/{id}` | Dettaglio con fasi del tipo, cliente (sintesi), micro team, ordine, collegamenti, `ETag`. Registra l'accesso (sezione `Case`) | REQ-PRA-008 |
| `GET /api/v1/cases/{id}/events?cursor=` | Storico | REQ-PRA-008 |
| `POST /api/v1/cases` | Creazione manuale `{ customerId, caseTypeId, serviceName, taxYear? }` (`Idempotency-Key`); `409` se esiste già la dichiarazione di quel cliente e anno | REQ-PRA-007 |
| `PATCH /api/v1/cases/{id}` | Servizio (`If-Match`) | REQ-PRA-008 |
| `POST /api/v1/cases/{id}/stage` | `{ stageId, note? }` con `If-Match`: avanti o indietro; la fase finale chiude, uscire dalla finale riapre | REQ-PRA-009 |
| `POST /api/v1/cases/{id}/reassign` | `{ microTeamId }` con `If-Match`, registrato nello storico e nell'audit | REQ-PRA-003 |
| `GET/POST /api/v1/cases/{id}/notes`, `PATCH/DELETE /api/v1/cases/{id}/notes/{noteId}` | Note interne con `mentions[]` (come le note del cliente) | REQ-PRA-008 |
| `GET/POST /api/v1/cases/{id}/attachments`, `GET/POST /api/v1/tasks/{id}/attachments` (multipart, campo `file`), `GET /api/v1/work-attachments/{id}[?preview=true]`, `DELETE /api/v1/work-attachments/{id}` | Allegati di pratiche e attività: stesse regole di `support/attachments` (25 MB, antivirus, solo download, ogni download nel registro accessi). Il file si carica direttamente sulla pratica o sull'attività; permessi del proprietario (`cases.read/write`, `tasks.read/write`); aggiunta ed eliminazione nello storico della pratica. Allegati dentro note e commenti: non ancora | REQ-PRA-008, REQ-ATT-005 |
| `GET /api/v1/customers/{id}/cases?status=` | Pratiche nella scheda cliente; la cronologia (`/timeline`) aggiunge il tipo `case` | REQ-PRA-008, REQ-CLI-004/005 |
| `GET/POST/PATCH /api/v1/case-types`, `…/{id}/stages` (`PUT` dell'elenco ordinato, `If-Match`) | Tipi e fasi (`cases.configure`); una fase con pratiche non si elimina, si disattiva | REQ-PRA-002 |
| `GET/POST/PATCH/DELETE /api/v1/case-products` | Abbinamento prodotto → tipo e servizio (`cases.configure`); `GET /api/v1/case-products/candidates` elenca i prodotti venduti di recente non ancora abbinati | REQ-PRA-001 |

Il collegamento ticket ↔ pratica usa l'API dei collegamenti dell'assistenza con `targetType = Case` (REQ-PRA-010); `GET …/link-options?type=Case` elenca le pratiche del cliente.

Creazione automatica (Worker, non API): ogni 5 minuti legge da `hub.Orders`/`hub.OrderLines` gli ordini pagati (`Status` `processing` o `completed`, D-081) dopo l'ultimo punto letto e crea una pratica per ogni riga con prodotto abbinato; riga senza cliente → nel rapporto `IntegrationRuns` e notifica ai Super Amministratori una volta al giorno; prodotto non abbinato → nessuna notifica (sono quasi tutti prodotti che non aprono pratiche), compare nell'elenco `case-products/candidates` della configurazione.

### Attività (Fase 3)
Permessi nuovi: `tasks.read`, `tasks.write` (aperti).

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/tasks?assignee=me\|myMicroTeams\|{staffUserId}&microTeamId=&customerId=&caseId=&conversationId=&status=&dueFrom=&dueTo=&cursor=` | Elenco per tutte le viste (elenco raggruppato, bacheca, calendario: il raggruppamento lo fa l'interfaccia); predefinito "me e i miei micro team", non fatte | REQ-ATT-004 |
| `GET /api/v1/tasks/{id}` | Dettaglio con checklist, commenti, allegati, `ETag` | REQ-ATT-001 |
| `POST /api/v1/tasks` | `{ title, description, dueDate, dueTime, assigneeStaffUserId, assigneeMicroTeamId, customerId, caseId, conversationId, checklist[] }` (`Idempotency-Key`). Con `caseId` o `conversationId` il cliente si eredita sul server; un cliente diverso da quello della pratica o del ticket → `422` | REQ-ATT-001, 003, REQ-SUP-006 |
| `PATCH /api/v1/tasks/{id}` | Campi e stato (`If-Match`); `Done` registra chi e quando | REQ-ATT-002 |
| `DELETE /api/v1/tasks/{id}` | Cancellazione logica (autore, assegnatario o Super Amministratore) | REQ-ATT-001 |
| `POST/PATCH/DELETE /api/v1/tasks/{id}/checklist[/{itemId}]` | Voci della checklist | REQ-ATT-002 |
| `GET/POST /api/v1/tasks/{id}/comments`, `PATCH/DELETE …/{commentId}` | Commenti con `mentions[]` e `attachmentIds[]` | REQ-ATT-005 |
| `GET /api/v1/me/work-today` | Riquadro della dashboard: attività in scadenza oggi o in ritardo, pratiche in ritardo dei miei micro team, conversazioni assegnate a me (se il modulo assistenza è attivo) | REQ-ATT-007 |

### Persone online (REQ-HUB-004) · APPROVATO (D-163)
Solo personale autenticato, nessun permesso in più. Nessuna tabella: la presenza vive in memoria nel processo dell'API.

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `POST /api/v1/presence/heartbeat` | La pagina aperta segnala la persona ogni 60 secondi (solo con la scheda visibile); 204 | REQ-HUB-004 |
| `GET /api/v1/presence` | `{ items: [{ staffUserId, displayName }] }`: persone attive con un segnale negli ultimi 2 minuti, in ordine di nome | REQ-HUB-004 |

### CRM (base Fase 4) · APPROVATO (D-123)
Permessi nuovi: `crm.read`, `crm.write` (ruolo "Personale"), `crm.configure` (Super Amministratore).

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/opportunities/board?owner=me\|{staffUserId}&regime=&source=` | Bacheca: colonne Da contattare, In contatto, Vinte e Perse degli ultimi 30 giorni | REQ-CRM-002 |
| `GET /api/v1/opportunities?stage=&owner=&regime=&source=&q=&from=&to=&cursor=` | Elenco con filtri | REQ-CRM-002 |
| `GET /api/v1/opportunities/{id}` | Dettaglio: contatto, cliente collegato, fase, fonte, valore, `ETag` | REQ-CRM-001, 007 |
| `POST /api/v1/opportunities` | `{ email, firstName, lastName, phone, taxRegime, source…, value, ownerStaffUserId? }` (`Idempotency-Key`); contatto riusato se l'email esiste; senza `ownerStaffUserId` assegnazione a turno | REQ-CRM-001, 004 |
| `PATCH /api/v1/opportunities/{id}` | Campi, fase, commerciale (`If-Match`); `Lost` richiede `lostReason`; `Won` accetta `customerId` e apre l'attivazione | REQ-CRM-001, 006, REQ-ATV-002 |
| `GET /api/v1/opportunities/{id}/events` | Cronologia | REQ-CRM-002 |
| `GET/POST /api/v1/crm-contacts/{id}/notes`, `PATCH/DELETE /api/v1/crm-notes/{noteId}` | Note con `opportunityId?` e `mentions[]` | REQ-CRM-002 |
| `PATCH /api/v1/crm-contacts/{id}` | Dati del contatto e consenso marketing (con fonte) | REQ-EML-003 |
| `GET/PUT /api/v1/crm/sales-reps` | Commerciali, assenze e ordine del turno (`crm.configure`) | REQ-CRM-004 |
| `GET /api/v1/crm/stats?from=&to=` | Nuovi lead per fonte e commerciale, vinte e perse per commerciale | REQ-CRM-009 |
| `POST /api/v1/crm/import` (Worker, comando) | Import da export AC (contatti, offerte, note): idempotente su `AcContactId`, `AcDealId`, `AcNoteId`, con rapporto | REQ-CRM-008 |

Attività: `GET /api/v1/tasks?opportunityId=` e `POST /api/v1/tasks` con `opportunityId`. Ricerca globale: tipo `opportunity` (`crm.read`).

**Modulo del sito (pubblico)**: `POST /api/public/v1/leads` `{ formKey, email, firstName, lastName, phone, taxRegime?, message?, marketingConsent, consentText, utm… }`. Solo da origini ammesse (sito), 16 KB, limite per IP, campo esca e tempo minimo di compilazione contro lo spam; risponde sempre `202` senza dire se l'email esiste. Stessa email entro 30 giorni → nuova nota sull'opportunità aperta invece di un doppione.

*Come realizzato (versione base)*: l'intestazione `Origin` è obbligatoria e deve essere tra `Modules:Crm:LeadFormAllowedOrigins` (altrimenti `403`, senza altri dettagli); il modulo è spento finché non è configurato `Modules:Crm:IpHashSalt`. Limiti: 5 invii al minuto e 50 al giorno per IP; tempo minimo `fillMs` ≥ 3 secondi; campo esca `website`. `utmSource` facebook/instagram → canale Meta, altrimenti "Modulo del sito"; `formKey` diventa il modulo di provenienza. Con l'opportunità di vendita le attività si collegano con `opportunityId` (`GET/POST /api/v1/tasks`): completarne una conta come attività sul lead (D-066).

### Progetti (base Fase 5) · APPROVATO (D-123)
Permessi nuovi: `projects.read`, `projects.write` (ruolo "Personale"); spazi creati e archiviati con `projects.manage` (Super Amministratore).

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET/POST /api/v1/spaces`, `PATCH /api/v1/spaces/{id}`, `PUT /api/v1/spaces/{id}/members` | Spazi e membri | REQ-PRJ-001 |
| `GET /api/v1/projects?spaceId=&status=` | Elenco con avanzamento (fatte/totali) | REQ-PRJ-004 |
| `GET/POST /api/v1/projects`, `GET/PATCH /api/v1/projects/{id}` | Progetto (`If-Match` sulle modifiche) | REQ-PRJ-001 |
| `PUT /api/v1/projects/{id}/statuses` | Stati personalizzati in ordine (`If-Match`); uno stato in uso si elimina solo indicando dove spostare le attività | REQ-PRJ-003 |
| `GET /api/v1/tasks?projectId=` | Attività del progetto per elenco, bacheca e calendario | REQ-PRJ-002, 003 |
| `POST/PATCH /api/v1/tasks` con `projectId`, `projectStatusId` | Attività di progetto: lo stato del progetto aggiorna `status` secondo la categoria | REQ-PRJ-002 |

### Email (base Fase 6) · APPROVATO (D-123)
Permessi nuovi: `email.send` (1:1, ruolo "Personale"), `campaigns.manage` (invii massivi: ruolo dedicato o Super Amministratore).

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/me/gmail`, `GET /auth/gmail/connect`, `POST /api/v1/me/gmail/disconnect` | Stato e consenso Gmail dell'operatore (OAuth incrementale) | REQ-EML-001 |
| `POST /api/v1/direct-emails` | `{ customerId? \| contactId?, opportunityId?, to, subject, body }` (`Idempotency-Key`): invio con l'account dell'operatore | REQ-EML-001 |
| `GET /api/v1/direct-emails?customerId=\|contactId=` | Email e risposte, anche nella cronologia | REQ-EML-001 |
| `GET/POST /api/v1/campaigns`, `GET/PATCH /api/v1/campaigns/{id}` | Bozza: tipo, pubblico, filtri, oggetto, testo | REQ-EML-002 |
| `POST /api/v1/campaigns/{id}/preview-recipients` | Numero e primi 50 destinatari, con esclusi e motivo | REQ-EML-002, 003 |
| `POST /api/v1/campaigns/{id}/test` | Invio di prova a indirizzi interni del dominio | REQ-EML-002 |
| `POST /api/v1/campaigns/{id}/send` | `{ confirmRecipientCount }` (`If-Match`, `Idempotency-Key`): rifiutato se senza prova o se il numero non coincide; invio a lotti dal Worker | REQ-EML-002 |
| `GET /api/v1/campaigns/{id}/stats` | Consegnate, aperte, click, rimbalzi, reclami, disiscrizioni | REQ-EML-004 |
| `GET/POST/DELETE /api/v1/email-suppressions` | Esclusioni manuali e consultazione | REQ-EML-004 |

**Pubbliche**: `GET/POST /u/{token}` pagina di disiscrizione (token firmato; conferma con un clic, nessun login); `POST /api/public/v1/brevo/webhook` esiti di Brevo (segreto nel percorso o nell'intestazione, IP di Brevo, idempotente su id evento).

**Verso Brevo**: API transazionale (`POST /v3/smtp/email`) per destinatario, con intestazioni `List-Unsubscribe` e `List-Unsubscribe-Post` sulle email marketing; chiave API in configurazione protetta, mai nel codice. Il servizio di invio sta dietro un'interfaccia (`IBulkEmailSender`) sostituibile (D-058).

*Come realizzato*: il consenso Gmail parte da `POST /api/v1/me/gmail/connect` (restituisce l'indirizzo di Google; ritorno su `GET /api/v1/me/gmail/callback`), non da `GET /auth/gmail/connect`; il segreto del webhook è nel percorso (`/api/public/v1/brevo/webhook/{segreto}`); in più `GET /api/v1/campaigns/options` (regimi, mittenti, domini di prova) e `POST /api/v1/campaigns/{id}/cancel` (ferma un invio in corso). La conferma dell'invio rifiuta con `409` se il numero non coincide. La disiscrizione è `/u/{token}`: GET chiede conferma, POST (anche quello di `List-Unsubscribe-Post`) disiscrive. Un'esclusione per disiscrizione non si toglie a mano: serve un nuovo consenso.

---

### Automazioni (Fase 4 completa) · APPROVATO (D-131)
Permessi: `automations.read` per leggere, `automations.manage` per tutto il resto (REQ-AUT-012).

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/v1/automations?state=&q=` | Elenco con stato, inizio, esecuzioni degli ultimi 7 giorni, errori | REQ-AUT-002 |
| `POST /api/v1/automations` | Nuova bozza `{ name, description }` (idempotente) | REQ-AUT-001 |
| `GET /api/v1/automations/{id}` | Dettaglio: bozza, versione attiva, ultima simulazione, `ETag` | REQ-AUT-001 |
| `PATCH /api/v1/automations/{id}` | Nome, descrizione, grafo della bozza `{ graph }`, soglia oraria (`If-Match`); il grafo viene **validato** (un solo inizio, nessun blocco scollegato, campi obbligatori, valori esistenti): `422` con l'elenco degli errori per blocco | REQ-AUT-001 |
| `GET /api/v1/automations/catalog` | Blocchi disponibili e valori da scegliere: fasi e tipi di pratica, fasi delle opportunità, prodotti, regimi, micro team, persone, tipi di evento Calendly, tag, liste, campi e automazioni di AC | REQ-AUT-003…006 |
| `POST /api/v1/automations/catalog/refresh` | Riaggiorna subito gli elenchi di AC e Calendly | REQ-AUT-006 |
| `POST /api/v1/automations/{id}/simulate` | `{ days: 30 }` (max 90): riapplica la bozza agli eventi del periodo **senza eseguire azioni**; restituisce quante persone, azioni per tipo, prime 50 persone, avvisi (es. "manderebbe 1.200 contatti in un'automazione AC") | REQ-AUT-010 |
| `POST /api/v1/automations/{id}/activate` | `{ simulationId }` (`If-Match`): pubblica la bozza come nuova versione; `409` se la simulazione non è della bozza attuale o ha più di 24 ore | REQ-AUT-002, 010 |
| `POST /api/v1/automations/{id}/pause`, `.../resume`, `.../archive` | Sospendi subito (le esecuzioni in attesa restano ferme), riprendi, archivia (annulla le esecuzioni in attesa) | REQ-AUT-010 |
| `GET /api/v1/automations/{id}/versions` | Versioni pubblicate, chi e quando | REQ-AUT-002 |
| `GET /api/v1/automations/{id}/runs?state=&cursor=` | Esecuzioni con passo attuale ed errori | REQ-AUT-011 |
| `GET /api/v1/automation-runs/{runId}` | Passi di un'esecuzione | REQ-AUT-011 |
| `POST /api/v1/automation-runs/{runId}/cancel` | Ferma un'esecuzione in attesa | REQ-AUT-011 |
| `GET /api/v1/automation-runs?customerId=` (o `contactId=`, `opportunityId=`) | Automazioni che hanno agito su una persona (schede) | REQ-AUT-011 |
| `POST /api/v1/automations/{id}/start` | Avvio manuale `{ customerId }` o `{ contactId }`, solo se l'inizio è "Avvio manuale" (idempotente) | REQ-AUT-003 |
| `GET /api/v1/calendly-bookings?customerId=` (o `contactId=`) | Call prenotate della persona | REQ-AUT-008 |

Endpoint pubblici (esposti come il widget e il modulo lead):

| Metodo e percorso | Scopo | Protezione |
|---|---|---|
| `POST /api/public/v1/calendly/webhook` | `invitee.created`, `invitee.canceled`, `invitee_no_show.created`, `invitee_no_show.deleted` | firma `Calendly-Webhook-Signature` (HMAC-SHA256 con la chiave del webhook, tolleranza 5 minuti); 64 KB |
| `POST /api/public/v1/woocommerce/webhook` | `order.created`, `order.updated`, `subscription.created`, `subscription.updated` | firma `X-WC-Webhook-Signature` (HMAC-SHA256); 256 KB; il Hub rilegge comunque l'oggetto dall'API prima di usarlo |
| `POST /api/public/v1/activecampaign/webhook/{segreto}` | Disiscrizione e rimbalzo dei contatti AC (REQ-AUT-007) | segreto nel percorso (AC non firma), facoltativo elenco IP; 64 KB |

Tutti rispondono `200` anche a eventi ripetuti (idempotenti per identificativo dell'oggetto e data di modifica) e `401` a firma errata, senza dettagli.

**Verso i servizi esterni** (dal Worker): AC API v3 (`contact/sync`, `contactTags`, `fieldValues`, `contactLists`, `contactAutomations`), al massimo 4 richieste al secondo, coda `AcCommands` con tentativi; WooCommerce REST `wc/v3` (`orders`, `subscriptions`) in sola lettura, riallineamento ogni 15 minuti sugli oggetti modificati; Calendly API v2 (tipi di evento, registrazione del webhook).

### Progetti completi, primo rilascio (Fase 5) · APPROVATO (D-140)
Permessi: come la base (`projects.read`, `projects.write`); campi di spazio e modelli validi per tutti gli spazi con `projects.manage`. Modifiche con `If-Match`, creazioni con `Idempotency-Key`.

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET/POST /api/v1/spaces/{id}/folders`, `PATCH /api/v1/project-folders/{id}` | Cartelle: crea, rinomina, ordina, archivia (le cartelle dei micro team sono in sola lettura) | REQ-PRJ-101 |
| `PATCH /api/v1/projects/{id}` con `folderId` | Sposta un progetto in una cartella o fuori | REQ-PRJ-101 |
| `POST /api/v1/tasks` con `parentTaskId`; `GET /api/v1/tasks/{id}` con `subtasks` | Sotto-attività (un livello) e avanzamento | REQ-PRJ-102 |
| `PUT /api/v1/tasks/{id}/participants`, `POST/DELETE /api/v1/tasks/{id}/follow` | Partecipanti; seguire o smettere di seguire un'attività | REQ-PRJ-103 |
| `GET /api/v1/tasks?followedBy=me` | "Attività che seguo" | REQ-PRJ-103 |
| `POST/PATCH /api/v1/tasks` con `priority`; filtro `priority=` | Priorità | REQ-PRJ-104 |
| `GET /api/v1/custom-fields?projectId=` (campi del progetto e del suo spazio), `POST /api/v1/custom-fields`, `PATCH /api/v1/custom-fields/{id}` | Definizione dei campi; cambiare il tipo non è ammesso, togliere un'opzione in uso chiede conferma e svuota i valori | REQ-PRJ-105 |
| `PUT /api/v1/tasks/{id}/fields/{fieldId}` | Valore di un campo, validato secondo il tipo (`If-Match` dell'attività) | REQ-PRJ-105 |
| `GET /api/v1/projects/{id}/table?sort=&filter=&groupBy=&cursor=` | Righe della vista Tabella con i valori dei campi, a pagine | REQ-PRJ-106 |
| `GET/PUT /api/v1/projects/{id}/table-view` | Colonne, filtri e ordinamento della persona | REQ-PRJ-106 |
| `GET/POST /api/v1/task-templates`, `PATCH /api/v1/task-templates/{id}`, `POST /api/v1/task-templates/{id}/instantiate` | Modelli di attività e creazione da modello (in un progetto, in una pratica o per un cliente) | REQ-PRJ-107 |
| `GET/POST /api/v1/project-templates`, `PATCH /api/v1/project-templates/{id}`, `POST /api/v1/project-templates/{id}/instantiate`, `POST /api/v1/projects/{id}/save-as-template` | Modelli di progetto | REQ-PRJ-107 |
| `PATCH /api/v1/cases/{id}` con `commerceSubscriptionId`; `GET /api/v1/cases/{id}` con l'abbonamento | Disdetta collegata all'abbonamento; abbonamento annullato o scaduto mostrato nella pratica, evento `SubscriptionCancelled`/`SubscriptionExpired` già esistente per le automazioni | REQ-PRJ-108 |
| Comando del Worker `clickup-import <cartella di clickup_export.py> [--dry-run]` | Migrazione con rapporto; rilanciabile (aggiunge solo ciò che manca, per `ClickUpId`) | REQ-PRJ-109…112 |

### Progetti completi, secondo rilascio "Pianificazione" (Fase 5) · APPROVATO (D-145)
Permessi: date e dipendenze con `projects.write` (stesse regole di modifica delle attività); tempo con `projects.read` sulle proprie registrazioni; rapporto per persona con `time.report`. Modifiche con `If-Match`, creazioni con `Idempotency-Key`.

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `POST/PATCH /api/v1/tasks` con `startDate`, `estimateMinutes` | Data di inizio e stima | REQ-PRJ-201, 207 |
| `PATCH /api/v1/tasks/{id}` con `startDate`/`dueDate` | Cambio date con spostamento automatico; la risposta elenca le attività spostate | REQ-PRJ-205 |
| `POST /api/v1/tasks/{id}/reschedule-preview` `{ startDate, dueDate }` | Anteprima: quali attività verrebbero spostate e di quanto, senza salvare | REQ-PRJ-205 |
| `GET /api/v1/projects/{id}/gantt` | Attività con date, sotto-attività, stato, responsabile e dipendenze (anche verso altri progetti, con nome del progetto); conteggio delle attività senza date | REQ-PRJ-202 |
| `POST /api/v1/tasks/{id}/dependencies` `{ dependsOnTaskId }`, `DELETE /api/v1/tasks/{id}/dependencies/{dependsOnTaskId}` | Aggiunge o toglie una dipendenza; 409 se crea un ciclo; aggiungendola può scattare lo spostamento automatico | REQ-PRJ-204 |
| `GET /api/v1/tasks/{id}` con `waitingOn` e `blocking` | Dipendenze nella pagina dell'attività | REQ-PRJ-204 |
| `POST /api/v1/tasks/{id}/timer/start`, `POST /api/v1/timer/stop`, `GET /api/v1/timer` | Timer della persona (avviarne uno nuovo ferma e salva il precedente) | REQ-PRJ-206 |
| `GET/POST /api/v1/tasks/{id}/time-entries`, `PATCH/DELETE /api/v1/time-entries/{id}` | Registrazioni: l'elenco mostra solo le proprie più il totale dell'attività; si modificano solo le proprie | REQ-PRJ-206, 207 |
| `GET /api/v1/me/time?from=&to=` | "Il mio tempo" | REQ-PRJ-209 |
| `GET /api/v1/customers/{id}/time` | Totale del cliente (mese, ultimi 12 mesi, per progetto), senza persone | REQ-PRJ-208 |
| `GET /api/v1/reports/time?month=&staffUserId=&customerId=`, `GET /api/v1/reports/time.csv?month=` | Rapporto mensile per persona e per cliente (`time.report`, registrato negli accessi) | REQ-PRJ-210 |

### Progetti completi, terzo rilascio "Il resto" (Fase 5) · APPROVATO (D-153)
Stessa convenzione delle altre API (`/api/v1`, If-Match sulle modifiche, Idempotency-Key sulle creazioni, errori problem+json).

**Chat** (permesso `projects.read` per leggere e scrivere nei canali di cui si è membri; `projects.write` per creare canali liberi)
| Metodo | Percorso | Note |
|---|---|---|
| GET | `/chat/channels` | i propri canali e diretti, con non letti, ultimo messaggio, silenziato |
| GET | `/chat/channels/browse` | canali pubblici in cui entrare |
| POST | `/chat/channels` | canale libero `{ name, isPrivate, memberIds }` |
| POST | `/chat/direct` | `{ staffUserIds }` (1–8 altre persone): restituisce la conversazione esistente con le stesse persone o ne crea una |
| PATCH | `/chat/channels/{id}` | nome, privato, archiviazione (amministratori del canale) |
| POST / DELETE | `/chat/channels/{id}/members[/{staffUserId}]` | invitare, uscire, togliere (solo canali liberi e diretti di gruppo) |
| PUT | `/chat/channels/{id}/read` | `{ messageId }`: segna letto fino a lì |
| PUT | `/chat/channels/{id}/mute` | `{ muted }` |
| GET | `/chat/channels/{id}/messages?before=&after=&limit=` | a pagine per Id; `?thread={messageId}` per un filo |
| POST | `/chat/channels/{id}/messages` | `{ body, parentMessageId?, attachmentIds? }`; menzioni ricavate dal testo |
| PATCH / DELETE | `/chat/messages/{id}` | solo l'autore |
| PUT / DELETE | `/chat/messages/{id}/reactions/{emoji}` | |
| PUT / DELETE | `/chat/channels/{id}/pins/{messageId}` | |
| POST | `/chat/messages/{id}/task` | "Trasforma in attività": `{ title?, projectId?, assignee? }`; richiede `tasks.write` |
| GET | `/chat/search?q=` | solo nei canali di cui si è membri |
| POST | `/chat/attachments` | come gli allegati delle attività |
| POST | `/chat/audit/{channelId}` | accesso eccezionale a un diretto: `{ reason }` (min 20 caratteri); permesso `chat.audit`; 503 se spento |
| GET | `/chat/audit/{channelId}/messages` | lettura durante i 60 minuti concessi |

Tempo reale: hub SignalR `/hubs/chat` (autenticato); eventi `message`, `messageUpdated`, `messageDeleted`, `reaction`, `typing`, `read`, `channelUpdated`. Il client si iscrive ai propri canali alla connessione; il server verifica l'iscrizione.

**Dashboard** (`projects.read`)
| GET | `/spaces/{id}/dashboard?from=&to=&assignee=` · `/projects/{id}/dashboard?…` | attività per stato, in ritardo, in scadenza nella settimana, carico per responsabile (attività aperte), tempo registrato e stimato (totali), obiettivi collegati |

**Obiettivi** (`projects.read` per leggere; `projects.write` per creare e modificare)
| Metodo | Percorso | Note |
|---|---|---|
| GET / POST | `/goal-folders` · PATCH `/goal-folders/{id}` | |
| GET | `/goals?folderId=&owner=&includeArchived=` | con avanzamento calcolato |
| POST / GET / PATCH | `/goals` · `/goals/{id}` | |
| POST / PATCH / DELETE | `/goals/{id}/targets[/{targetId}]` | |
| POST | `/goals/{id}/targets/{targetId}/value` | `{ value | done, note? }`: responsabile dell'obiettivo o un Super Amministratore; scrive lo storico |
| GET | `/goals/{id}/targets/{targetId}/history` | |

**Attività ricorrenti** (`tasks.write`)
| PUT / DELETE | `/tasks/{id}/recurrence` | `{ unit, interval, dayOfMonth?, mode, leadDays?, endsOn? }`; richiede una scadenza |

**Automazioni**: il catalogo (`/automations/catalog`) espone i nuovi inizi e azioni dei progetti; nessun nuovo percorso.

## 2. API della Piattaforma per il Hub (`ConsulensNew`)

Da sviluppare nella Piattaforma (D-079). Usate **solo** dal backend del Hub.

| Aspetto | Regola |
|---|---|
| Autenticazione | client credentials: token firmato emesso per il solo client "BusinessHub" (in alternativa chiave dedicata conservata nei segreti del server); mai le credenziali di un utente |
| Rete | raggiungibili solo dalla rete interna (server .21) |
| Idempotenza | `Idempotency-Key` obbligatoria; ripetere la stessa richiesta non produce effetti doppi |
| Risposta | lo stato risultante, così il Hub può riconciliare |

| Metodo e percorso | Scopo | Effetti nella Piattaforma |
|---|---|---|
| `PUT /api/hub/v1/customers/{customerId}/advisor` | Imposta il commercialista: `{ "advisorId": 567, "requestedBy": "email@…" }` | aggiorna `AssegnazioniConsulente`; aggiorna il campo commercialista in ActiveCampaign (D-016, fino alla dismissione di AC) |
| `PUT /api/hub/v1/micro-teams/{microTeamId}` | Composizione del micro team: `{ "advisorId": 567, "memberEmails": [ … ], "isActive": true, "version": 12 }` (tax analyst per email: proposta D-086) | visibilità dei clienti estesa ai componenti (D-022); `version` crescente: una versione vecchia viene ignorata |
| `DELETE /api/hub/v1/micro-teams/{microTeamId}/members/{email}` | Revoca immediata di un componente (priorità, D-022) | |
| `GET /api/hub/v1/micro-teams` | Stato attuale, per la riconciliazione periodica | |

Consegna dal Hub (implementata, D-090): il Worker invia la coda ogni 5 secondi, revoche per prime, con `Authorization: Bearer <chiave del client BusinessHub>` (sezione `PlatformApi`, solo segreti del server) e `Idempotency-Key`. `2xx` = inviato; `409` = inviato (la Piattaforma ha già una versione più recente); altri `4xx` = errore definitivo e notifica ai Super Amministratori; `5xx`, `408`, `429`, rete o tempo scaduto (15 s) = nuovo tentativo dopo 30 s, 1, 2, 4… minuti (massimo 1 ora), fino a 10 tentativi.

Fase 3 (da sviluppare con il nuovo processo della dichiarazione, D-116):

| Metodo e percorso | Scopo | Effetti nella Piattaforma |
|---|---|---|
| `PUT /api/hub/v1/tax-returns/{customerId}/{taxYear}` | Stato di lavorazione della dichiarazione: `{ "caseId": 1042, "stage": "PrecompiledRequested", "stageName": "Precompilata richiesta", "closed": false, "version": 7, "updatedAt": "…" }` | la Piattaforma mostra lo stato al cliente; `version` crescente, una versione vecchia viene ignorata |

Inviato dalla stessa coda (`PlatformSyncOutbox`, `Kind = CaseStatusChanged`) a ogni cambio di fase di una pratica di dichiarazione.

Errori: `404` cliente o consulente inesistente, `409` versione superata, `422` dati non validi. Gli errori temporanei (`5xx`, timeout) vengono ripetuti dall'outbox con attese crescenti; dopo i tentativi massimi notifica agli amministratori (D-078).

### 2bis. API di lettura per il Hub (D-155) — APPROVATO (D-157)

Sostituiscono le viste `hub.*` (D-079, lettura): il Hub non accede al database della Piattaforma. Stessa autenticazione e stesse
regole di rete delle API di scrittura (sopra). Tutte `GET`, senza effetti nella Piattaforma.

**Proposta AI — copia locale nel Hub.** Più di 20 servizi del Hub leggono i clienti (scheda, ricerca, collegamento per email di
lead, ticket, attività, automazioni, invii). Invece di chiamare la Piattaforma a ogni lettura, il Worker tiene nel database del Hub
una **copia in sola lettura** (schema `platform`, stesse colonne delle viste di DATABASE_SCHEMA §A), aggiornata dalle API. I servizi
continuano a leggere come oggi; se la Piattaforma non risponde, il Hub mostra l'ultima copia con la data di aggiornamento.

| Metodo e percorso | Restituisce | Note |
|---|---|---|
| `GET /api/hub/v1/customers?page=1&pageSize=500` | pagina di clienti (`NORM_USER`): `customerId, wordPressId, firstName, lastName, businessName, email, phone, vatNumber, taxCode, isDisabled, acquiredAt, lastLoginAt, advisorId, advisorAssignedAt, fingerprint` | ordinati per `customerId`; `pageSize` massimo 1000; `fingerprint` = impronta dei dati del cliente (profilo fiscale e deleghe compresi), per sapere se va riletto il dettaglio |
| `GET /api/hub/v1/customers/{customerId}` | il cliente come sopra, più `taxProfile { taxRegimeCode, accountingRegime, legalForm, activityStartDate, pensionFund, vatRegime, primaryAtecoCode, primaryAtecoDescription }` e `delegations [ { delegationId, delegationType, status, statusDescription, startDate, endDate, isActive } ]` | `404` se non esiste o non è un cliente |
| `GET /api/hub/v1/advisors` | commercialisti (`CONS_USER`): `advisorId, firstName, lastName, email, isMainAdvisor` | elenco completo, poche righe |

Gli elenchi rispondono `{ "items": [ … ] }`; l'elenco clienti finisce quando una pagina ha meno di `pageSize` righe. Gli ordini non sono previsti: il Hub li legge da WooCommerce (D-129).

Realizzato (16/12/2026): Piattaforma `Controllers/Api/HubApiController.cs` (branch `feature/hub-api` di ConsulensNew), chiave `HubApi__Key`, indirizzi ammessi `HubApi__AllowedIps__0`, limite `hub-api`; Hub `PlatformCopySync` (Worker `PlatformCopyWorker`, scheda cliente `PlatformCopyRefresher`), migrazione `AddPlatformCustomerCopy`. Le API di scrittura di §2 restano da realizzare nella Piattaforma.

**Aggiornamento della copia (Worker)**

| Quando | Cosa |
|---|---|
| ogni 15 minuti | legge tutte le pagine dei clienti e i commercialisti; rilegge il dettaglio solo dei clienti nuovi o con `fingerprint` cambiato; toglie dalla copia i clienti che non compaiono più |
| apertura della scheda cliente | rilegge subito il dettaglio di quel cliente (al massimo una volta al minuto per cliente) |
| dopo una scrittura del Hub (commercialista, micro team) | rilegge il cliente interessato |

La Piattaforma oggi non registra la data di modifica dei clienti: per questo la lettura completa a pagine con l'impronta. Se in
futuro la Piattaforma la registra, si aggiunge `changedSince` e si leggono solo le modifiche.

**Regole**

| Aspetto | Regola |
|---|---|
| Dati | solo i campi elencati (minimizzazione); niente documenti, password, dati di pagamento |
| Copia nel Hub | in sola lettura per i servizi; scritta solo dal Worker; cancellata per il singolo cliente con la cancellazione GDPR e quando non compare più nella Piattaforma |
| Limiti | la Piattaforma risponde `429` oltre 10 richieste al secondo; il Hub rispetta `Retry-After` |
| Errori | `401` chiave non valida (notifica ai Super Amministratori); `5xx` e tempo scaduto (15 s): nuovo tentativo al giro successivo, la copia resta com'è |
| Registro | la Piattaforma registra ogni chiamata del client BusinessHub (percorso, ora, esito) senza i dati restituiti |

---

## 3. Eventi interni

Pubblicati nel backend del Hub; base per notifiche oggi e per l'Automation Engine (Fase 4).

| Evento | Generato da |
|---|---|
| `CustomerNoteCreated` | nuova nota |
| `StaffMentioned` | menzione in nota |
| `CustomerContactLogged` | "Registra contatto" |
| `SubscriptionRenewalFailed` | controllo periodico su `hub.Subscriptions` (passaggio a `on-hold` o data di tentativo presente) |
| `AdvisorChanged` | conferma della Piattaforma al cambio commercialista |
| `MicroTeamSyncFailed` | outbox dopo i tentativi massimi |
| `SupportConversationCreated`, `SupportMessageReceived`, `SupportConversationResolved`, `SupportSlaBreached` | Fase 2: assistenza (avvisi SLA come notifiche, D-036) |

---

## 4. API del widget di assistenza (Fase 2)

Usate dal widget (pagina del Hub caricata in un **iframe** nella Piattaforma e nel sito). Le richieste partono dall'origine del Hub: niente CORS e niente cookie di terze parti. Autenticazione con `Authorization: Bearer <sessione del widget>`. Tutti i percorsi `404` con il modulo spento.

| Metodo e percorso | Scopo | Requisito |
|---|---|---|
| `GET /api/support/v1/widget/status` | Aperto o chiuso (orari e festività), testo fuori orario | REQ-SUP-003 |
| `POST /api/support/v1/widget/sessions/platform` | `{ token }` emesso dalla Piattaforma (§5) → sessione del widget per quel cliente (12 ore) | REQ-SUP-001 |
| `POST /api/support/v1/widget/sessions/visitor` | `{ name, email, consent: true, consentTextVersion, website }` (`website` è il campo nascosto anti-bot) → sessione da visitatore (30 giorni, per ritrovare la chat) | REQ-SUP-016 |
| `GET /api/support/v1/widget/conversations` | Le proprie conversazioni, anche chiuse (storico, D-093); mai note interne | REQ-SUP-014 |
| `GET /api/support/v1/widget/conversations/{id}/messages?before=` | Messaggi visibili al cliente | REQ-SUP-014 |
| `POST /api/support/v1/widget/conversations` | Nuova conversazione: `{ body, attachmentIds[], clientMessageId }`; fuori orario diventa ticket con risposta automatica (D-035) | REQ-SUP-003 |
| `POST /api/support/v1/widget/conversations/{id}/messages` | `{ body, attachmentIds[], clientMessageId }`; su una conversazione chiusa crea un nuovo ticket collegato (D-096) | REQ-SUP-017 |
| `POST /api/support/v1/widget/attachments`, `GET .../attachments/{id}[?preview=true]` | Allegati del cliente (max 25 MB, 20 caricamenti ogni 10 minuti per IP) e download dei file dei messaggi che può vedere, mai delle note interne (D-111) | REQ-SUP-015 |
| `POST /api/support/v1/widget/conversations/{id}/rating` | `{ score: 1..5, comment }`, una volta sola, solo se "Risolta" | REQ-SUP-011 |
| SignalR `/hubs/widget` | `messageAdded`, `agentTyping`, `conversationUpdated` | REQ-SUP-002 |

Limiti per indirizzo IP e per sessione (sessioni visitatore, messaggi, allegati); un errore `429` indica di riprovare più tardi.

## 5. Piattaforma: presentazione del cliente collegato al widget (`ConsulensNew`)

Da sviluppare nella Piattaforma insieme alle API di §2.

1. `_Layout.cshtml` include il widget solo se `Modules:Support:Enabled` è attivo nel deploy **e** l'utente è `NORM_USER` (al posto dello script Tidio). Nell'istanza UNSIC il modulo resta spento (D-040).
2. `GET /SupportWidget/Token` (stessa origine della Piattaforma, cookie di accesso del cliente, protetto da anti-CSRF tramite intestazione) restituisce `{ token, expiresAt }`.
3. Il token è un **JWT firmato con chiave privata ES256** della Piattaforma: `iss = consulens-platform`, `aud = consulens-hub-support`, `sub = CodiceUtente`, `email`, `name`, `jti`, scadenza **2 minuti**. Il Hub conosce solo la chiave pubblica: non può creare token, e un'istanza white label senza quella chiave viene rifiutata.
4. La pagina della Piattaforma passa il token all'iframe del Hub con `postMessage` verso l'origine esatta del Hub; l'iframe lo scambia con una sessione del widget (§4). Il Hub rifiuta token scaduti, già usati (`jti`, tabella `UsedPlatformTokens` in DATABASE_SCHEMA B.9), con emittente o destinatario diversi, o di clienti non presenti in `hub.Customers`.

## 6. Email in ingresso e in uscita (Gmail API, D-097, D-100)

| Aspetto | Regola |
|---|---|
| Autorizzazione | Per ogni casella, il Super Amministratore avvia l'autorizzazione Google e accede con l'account della casella; permessi `gmail.modify` e `gmail.send` di quella casella sola. Token cifrato (B.9) |
| Lettura | Il Worker interroga ogni casella ogni **60 secondi** con l'elenco delle modifiche dall'ultimo `historyId`; ogni email letta una volta sola (`SupportInboundEmails`) |
| Abbinamento | Risposta a un ticket esistente se le intestazioni `In-Reply-To`/`References` o il numero `[#1234]` nell'oggetto lo indicano; altrimenti nuovo ticket. Mittente abbinato a cliente o contatto per email, **non verificato** (l'indirizzo mittente si può falsificare) |
| Contenuto | Il Hub conserva il testo dell'email (versione testo, o testo ricavato dall'HTML); l'originale completo è conservato come allegato scaricabile, controllato dall'antivirus come gli altri |
| Esclusioni | Ignorate risposte automatiche (`Auto-Submitted`, "fuori sede", `mailer-daemon`) e email provenienti dalle caselle collegate stesse, per evitare cicli |
| Invio | Dalla casella da cui è arrivato il ticket (o scelta dall'operatore), con oggetto `[#1234]` e intestazioni di risposta; coda `SupportOutboundEmails` con tentativi crescenti come §2; mai note interne |
| Stato per il personale | Ogni risposta mostra lo stato della sua email (`email`: in coda, inviata, non inviata, non necessaria perché letta in chat) |
| Cliente non collegato (D-093) | Se il messaggio non risulta letto nel widget entro **2 minuti**, parte l'email con la risposta e il collegamento alla Piattaforma (o alla chat del sito per i visitatori) |

## 7. API del Hub per la Piattaforma: eventi della dichiarazione (Fase 3, D-116)

La Piattaforma comunica al Hub ciò che il cliente fa nel nuovo processo della dichiarazione. Percorsi separati da quelli del frontend (`/api/platform/v1/…`), mai usati dal browser.

| Aspetto | Regola |
|---|---|
| Autenticazione | `Authorization: Bearer <chiave del client Platform>`: chiave casuale di 256 bit generata per la Piattaforma, nel Hub conservata solo come impronta (SHA-256) nei segreti del server (`PlatformInbound:KeyHashes`, più chiavi per la rotazione) |
| Rete | raggiungibile solo dalla rete interna (IIS: restrizione per indirizzo IP del server della Piattaforma) |
| Idempotenza | `eventId` (UUID) obbligatorio: lo stesso evento ripetuto restituisce lo stesso esito senza effetti doppi (`PlatformInboundEvents`) |
| Ordine | un evento porta la pratica nella fase con quel `PlatformStep` solo se è **più avanti** della fase attuale; un evento più vecchio viene registrato e ignorato (`Ignored`) |

| Metodo e percorso | Scopo |
|---|---|
| `POST /api/platform/v1/events` | `{ "eventId": "…", "kind": "TaxReturnQuestionnaireSigned" \| "TaxReturnDelegationSigned" \| "TaxReturnDocumentsUploaded", "customerId": 1234, "taxYear": 2026, "occurredAt": "…", "data": { } }` → `202 { "outcome": "Applied" \| "Ignored", "caseId": 1042 }`. `TaxReturnQuestionnaireSigned` crea la pratica se non esiste (REQ-PRA-006); gli altri la creano se manca e la fanno avanzare. `422` cliente non presente in `hub.Customers` o `kind` sconosciuto, `401` chiave non valida, `413` oltre 16 KB |

I `kind` e le fasi corrispondenti si fissano con il disegno del nuovo processo in Piattaforma; aggiungere un `kind` non cambia l'API.

## Allineamento con ActiveCampaign e ClickUp (REQ-SYN-001…009) · APPROVATO (D-161)

| Endpoint | Chi | Cosa |
|---|---|---|
| `GET /api/v1/admin/sync` | Super Amministratore | Per sistema: `system`, `enabled`, `configured`, `lastSuccessAt`, `lastIncrementalAt`, `lastFullAt`, `consecutiveFailures`, `lastError`, `stale` (nessun giro riuscito da più di 2 ore), `requestedKind`, `nextFullAt`, `runs` (ultimi 20: `kind`, `startedAt`, `endedAt`, `read`, `created`, `updated`, `removed`, `detail`, `error`) |
| `POST /api/v1/admin/sync/{system}/run` | Super Amministratore | `{ "kind": "incremental" \| "full" }` → 202; il Worker lo esegue al prossimo controllo (entro 1 minuto). 409 se un giro di quel sistema è già in attesa; 422 se l'allineamento del sistema è spento o non configurato |

**Dati di origine esterna.** I DTO di contatti, opportunità, note, pratiche, spazi, cartelle, progetti, attività e commenti hanno due campi
in più: `managedBy` (`"ActiveCampaign"` o `"ClickUp"` se il dato viene da quel sistema **e** il suo allineamento è acceso, altrimenti `null`)
e `readOnly` (vero quando `managedBy` non è nullo). L'interfaccia
disattiva campi e pulsanti e mostra "Aggiornato da ActiveCampaign/ClickUp". Il server rifiuta comunque la modifica con
**409 `source_managed`** ("Questo dato arriva da ActiveCampaign: si modifica lì"). Restano permessi: aggiungere note, attività e allegati
del Hub a opportunità e pratiche; commentare un'attività di ClickUp (il commento resta nel Hub, marcato "solo nel Hub").
