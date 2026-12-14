# API_SPECIFICATION

> Stato: **Fase 1 APPROVATA (D-083)**. Deriva da D-079 (viste + API), D-080 (requisiti), D-082 (modello dati).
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
| `GET /api/v1/search?q=&types=customer,order,practice,ticket&limit=` | Ricerca globale, risultati raggruppati per tipo (`groups[]` con `items[]`: titolo, sottotitolo, `url`) e `indexUpdatedAt`. Ogni parola deve comparire; maiuscole e accenti non contano; almeno 2 caratteri; max 20 per tipo. Oggi solo `customer` | REQ-HUB-002 |
| `GET /api/v1/notifications?filter=all\|unread\|mentions&cursor=` | Centro notifiche | REQ-HUB-003 |
| `GET /api/v1/notifications/unread-count` | Numero di non lette per la campanella (interrogato ogni 30 s finché non c'è SignalR) | REQ-HUB-003 |
| `POST /api/v1/notifications/{id}/read`, `POST /api/v1/notifications/read-all` | Segna come lette; la notifica di un'altra persona risponde 404 | REQ-HUB-003 |
| `GET/PUT /api/v1/me/notification-preferences` | Canali per tipo (Hub, email) | D-072 |
| SignalR `/hubs/notifications` | Notifiche in tempo reale (`notificationCreated`, `unreadCountChanged`) | |

---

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

Errori: `404` cliente o consulente inesistente, `409` versione superata, `422` dati non validi. Gli errori temporanei (`5xx`, timeout) vengono ripetuti dall'outbox con attese crescenti; dopo i tentativi massimi notifica agli amministratori (D-078).

---

## 3. Eventi interni (Fase 1)

Pubblicati nel backend del Hub; base per notifiche oggi e per l'Automation Engine (Fase 4).

| Evento | Generato da |
|---|---|
| `CustomerNoteCreated` | nuova nota |
| `StaffMentioned` | menzione in nota |
| `CustomerContactLogged` | "Registra contatto" |
| `SubscriptionRenewalFailed` | controllo periodico su `hub.Subscriptions` (passaggio a `on-hold` o data di tentativo presente) |
| `AdvisorChanged` | conferma della Piattaforma al cambio commercialista |
| `MicroTeamSyncFailed` | outbox dopo i tentativi massimi |
