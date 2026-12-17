# DATABASE_SCHEMA

> Stato: **Fase 1 APPROVATA (D-082)** · **Fase 2 (B.9) APPROVATA (D-104)**, con le colonne SLA e `AppSettings` di D-107 · **Fase 3 (B.10–B.12) APPROVATA (D-118)**. Deriva da D-079 (viste + API), D-080 (requisiti Fase 1).
> Identificatori in inglese (D-007). Fonte delle tabelle della Piattaforma: `ConsulensNew/Consulens/docs/db-schema/Consulens.md`.

Il modello ha due parti:

- **A. Viste di contratto nel DB `Consulens`** (schema `hub`, sola lettura, utente SQL dedicato) — dati di cui la Piattaforma è fonte.
- **B. Database del Hub** (`ConsulensHub`, dedicato) — dati di cui il Hub è fonte: personale, organizzazione, note, notifiche, audit.

Il Hub **non copia** i dati della Piattaforma nel proprio DB (niente sincronizzazione da mantenere): li legge dalle viste a ogni richiesta, con cache breve in memoria. Eccezione: la ricerca globale (vedi A.7).

---

## A. Viste di contratto `hub.*` (DB `Consulens`)

Regole comuni:
- Solo clienti: `Utenti.Ruolo = 'NORM_USER'` (consulenti e admin esclusi; vista separata per i commercialisti).
- Chiave cliente nel Hub: `CustomerId = Utenti.CodiceUtente`.
- Nessuna colonna di credenziali (`Password`, `ConfirmationID`, token).
- Ogni vista ha versione nel nome solo se cambia in modo incompatibile (`hub.Customers_v2`).

Script: `db/platform/hub-views.sql` (idempotente, eseguito dal DBA; ruolo `hub_reader` con `SELECT` sul solo schema `hub`). Prima parte: A.1–A.4; A.5–A.6 dopo D-081.

### A.1 `hub.Customers`
| Colonna | Origine | Note |
|---|---|---|
| CustomerId | `Utenti.CodiceUtente` | |
| WordPressId | `Utenti.Id_Wordpress` | collegamento a WooCommerce |
| FirstName, LastName | `Utenti.Nome`, `Utenti.Cognome` | |
| BusinessName | `ContabilitaSemplificate.Denominazione` | |
| Email | `Utenti.email` | |
| Phone | `Utenti.cellulare` | |
| VatNumber, TaxCode | `Utenti.PartitaIva`, `Utenti.CodiceFiscale` | |
| IsDisabled | `Utenti.accountDisabled` | |
| AcquiredAt | `Utenti.DataAcquisizione` | "Cliente dal" |
| LastLoginAt | `Utenti.LastLogin` | |

### A.2 `hub.CustomerTaxProfiles`
| Colonna | Origine | Note |
|---|---|---|
| CustomerId | `ContabilitaSemplificate.CodiceUtente` | PK condivisa |
| TaxRegimeCode | `ContabilitaSemplificate.CodiceRegimeFiscale` | |
| AccountingRegime | `ContabilitaSemplificate.RegimeContabile` | `FF` forfettario, `OR` ordinario, `SP` semplificato (`Code/Constants.cs`) |
| LegalForm | `ContabilitaSemplificate.FormaGiuridica` | `DI` ditta individuale, `SP` società di persone, `SC` società di capitali, `AA` altro (`Code/Constants.cs`) |
| ActivityStartDate | `ContabilitaSemplificate.DataInizioAttivita` | |
| PensionFund | `ContabilitaSemplificate.CassaPrevidenziale` | |
| VatRegime | `ContabilitaSemplificate.RegimeIVA` | |
| PrimaryAtecoCode, PrimaryAtecoDescription | `CodiciAteco_ContabilitaSemplificata` con `AtecoPrincipale = 1` e `DataDismissioneATECO IS NULL` | join su `ID_ContabilitaSemplificata = ContabilitaSemplificate.CodiceUtente` (come la chiave esterna e il codice della Piattaforma: la colonna contiene il codice utente, non l'Id) |

### A.3 `hub.CustomerDelegations`
| Colonna | Origine | Note |
|---|---|---|
| CustomerId, DelegationId | `Utenti.CodiceUtente`, `NuovaDelega.Id` | join per **codice fiscale** (persona e azienda): `NuovaDelega.CfDelegante` confrontato, senza distinzione maiuscole, con `Utenti.CodiceFiscale`, `Utenti.PartitaIva` e i CF/P.IVA di `ContabilitaSemplificate` |
| DelegationType, Status, StatusDescription, StartDate, EndDate | `NuovaDelega.*` | |
| IsActive | calcolato | stessa regola di `StatoIntegrazioniService`: oggi tra inizio e fine e stato che non contiene "revoc", "scad", "annull", "rifiut", "non attiv" |

`NuovaDelega` è l'unica tabella delle deleghe usata dal codice attuale; `DelegaCassettoFiscale` e `DelegaFatturazioneElettronica` compaiono solo nelle migrazioni (legacy).

### A.4 `hub.CustomerAdvisors` e `hub.Advisors`
| Vista | Colonne | Origine |
|---|---|---|
| `hub.CustomerAdvisors` | CustomerId, AdvisorId, AssignedAt | `AssegnazioniConsulente` (`CodiceUtente`, `Consulente`, `DataAssegnazione`) |
| `hub.Advisors` | AdvisorId, FirstName, LastName, Email, IsMainAdvisor | `Utenti` con `Ruolo = 'CONS_USER'` |

Il micro team si ricava nel Hub: `AdvisorId` → `MicroTeams.AdvisorPlatformUserId` (B.2).

### A.5 `hub.Subscriptions`
| Colonna | Origine | Note |
|---|---|---|
| SubscriptionId | `EcommerceSubscriptions.Id` | |
| WooSubscriptionId | `EcommerceSubscriptions.EcommerceId` | |
| CustomerId | `EcommerceSubscriptions.CodiceUtente` | |
| Status | `status` | valori WooCommerce: active, on-hold, cancelled, expired, pending-cancel… |
| PlanName | riga d'ordine del parent order (`EcommerceProdotti.Name`) | da verificare sul codice di `SubscriptionController` |
| BillingPeriod, BillingInterval | `billing_period`, `billing_interval` | |
| Total | `total` | testo nella sorgente: conversione nella vista |
| PaymentMethod, PaymentMethodTitle | `payment_method`, `payment_method_title` | |
| StartDate, NextPaymentDate, LastPaymentDate | `start_date_gmt`, `next_payment_date_gmt`, `last_payment_date_gmt` | |
| PaymentRetryDate, EndDate | `payment_retry_date_gmt`, `end_date_gmt` | testo nella sorgente |

Escluse le subscription delle caselle PEC (stessa regola di `SubscriptionController`).

### A.6 `hub.Orders` e `hub.OrderLines`
| Vista | Colonne | Origine |
|---|---|---|
| `hub.Orders` | OrderId, WooOrderId, Number, CustomerId, CreatedAt, PaidAt, Total, SubscriptionId, Status, PaymentMethod, PaymentMethodTitle | `EcommerceOrdini` (Status e metodo: nuove colonne, D-081) |
| `hub.OrderLines` | OrderLineId, OrderId, ProductId, VariationId, Name, Quantity, Total | `EcommerceProdotti` |

La copia locale `EcommerceOrdini` oggi non contiene stato e metodo di pagamento: la Piattaforma li aggiunge alla propria sincronizzazione (D-081, prerequisito della Fase 1).

### A.7 `hub.CustomerSearch`
Vista ridotta per la ricerca globale: CustomerId, nome, cognome, denominazione, email, telefono, CF, P.IVA. Il Hub la legge ogni 5 minuti in un indice locale (`SearchIndex`, B.6) per avere ricerca istantanea senza interrogare la Piattaforma a ogni tasto.

---

## B. Database del Hub (`ConsulensHub`)

Convenzioni: chiavi `uniqueidentifier` (sequenziali), `CreatedAt`/`UpdatedAt` UTC, `Version` (intero che cresce a ogni modifica) per la concorrenza ottimistica, cancellazione **logica** (`DeletedAt`) dove serve recuperabilità, nessuna cancellazione fisica di dati di persone uscite (D-077).

### B.1 Personale e accessi
| Tabella | Colonne principali | Note |
|---|---|---|
| `StaffUsers` | Id, GoogleSubject (unique), Email (unique), DisplayName, IsActive, IsSuperAdmin, LeftAt | Login Google Workspace (D-023); `LeftAt` = "uscito", mai cancellato (D-077) |
| `Teams` | Id, Name (unique), Kind (`Operational`, `MarketingSupport`, `Administrative`, `Sales`, `Custom`), IsActive | D-018, configurabili |
| `TeamMemberships` | TeamId, StaffUserId, FromDate, ToDate | storico dei cambi team (D-078) |
| `Roles` | Id, Name (unique), Description, IsDefault, Version | il ruolo predefinito "Personale" vale per tutto il personale attivo; creato dalla migrazione con tutti i permessi (D-024, D-025, D-091) |
| `RolePermissions` | RoleId, Permission | codici dal catalogo nel codice (D-091); nessuna tabella `Permissions`: il catalogo cambia solo con lo sviluppo |
| `StaffUserRoles` | StaffUserId, RoleId | assegnazione di ruoli non predefiniti, per quando si vorrà restringere |

### B.2 Micro team (fonte: Hub, D-020)
| Tabella | Colonne principali | Note |
|---|---|---|
| `MicroTeams` | Id, Name, AdvisorStaffUserId, AdvisorPlatformUserId, IsActive | il commercialista è sia utente del Hub sia `CONS_USER` della Piattaforma |
| `MicroTeamMembers` | MicroTeamId, StaffUserId, Role (`Advisor`, `TaxAnalyst`), FromDate, ToDate | storico |
| `PlatformSyncOutbox` | Id, Kind (`MicroTeamChanged`, `MicroTeamMemberRevoked`, `AdvisorChanged`), PayloadJson, IdempotencyKey (unique), Priority, Status, Attempts, NextAttemptAt, LastError | invio alla Piattaforma via API con tentativi crescenti (D-022, D-078); revoche con priorità; scritto nella stessa transazione della modifica |
| `IdempotencyRecords` | StaffUserId + Key (chiave), Request, StatusCode, ResponseJson, CreatedAt | risposte memorizzate per `Idempotency-Key` (24 h, API_SPECIFICATION) |

### B.3 Note e contatti sul cliente
| Tabella | Colonne principali | Note |
|---|---|---|
| `CustomerNotes` | Id, CustomerId, AuthorStaffUserId, Body (testo semplice, max 10.000), Source (`Hub`, `ActiveCampaign`), ExternalId, CreatedAt, EditedAt, DeletedAt, DeletedByStaffUserId, Version | note AC importate una tantum (Source = ActiveCampaign, ExternalId unique) |
| `NoteMentions` | NoteId, StaffUserId | genera notifica |
| `CustomerContactLogs` | Id, CustomerId, StaffUserId, Reason (`FailedRenewal`, `Other`), Channel, Outcome, Notes, CreatedAt | "Registra contatto" (REQ-CLI-008) |

### B.4 Cronologia
La cronologia della scheda è **composta in lettura** (nessuna tabella dedicata): note e contatti (B.3) + ordini e abbonamenti (A.5, A.6) + cambi commercialista (`AuditLog`) + pratiche ed eventi delle pratiche (Fase 3, B.10) + conversazioni di assistenza (Fase 2, B.9). Ordinamento per data, filtri per tipo.

### B.5 Notifiche (D-072)
| Tabella | Colonne principali | Note |
|---|---|---|
| `Notifications` | Id (bigint), RecipientStaffUserId, Kind, Title, Body, LinkUrl, CustomerId, ActorStaffUserId, CreatedAt, ReadAt, EmailSentAt, DedupKey | `DedupKey` unique per non duplicare (es. stesso rinnovo fallito) |
| `NotificationPreferences` | StaffUserId, Kind, InApp, Email | |

Generatori Fase 2: tempo di risposta superato per ticket e domande fiscali (`SupportSlaBreached`, D-107).
Generatori Fase 1: rinnovo fallito (controllo periodico su `hub.Subscriptions`), menzione in nota, errore di sincronizzazione micro team (agli amministratori), cambio commercialista.

### B.6 Ricerca
| Tabella | Colonne principali | Note |
|---|---|---|
| `SearchIndex` | EntityType + EntityId (chiave), Title, Subtitle, SearchText (normalizzato: minuscole, senza accenti, più le sole cifre di telefoni e codici), UpdatedAt | aggiornato dal Worker all'avvio e ogni 5 minuti da A.7 (aggiunte, modifiche, rimozioni). Ricerca per parole contenute (`LIKE`): con circa 2.000 clienti basta; l'indice full-text di SQL Server si aggiunge se i volumi crescono |

### B.7 Audit e registro accessi (D-025, non disattivabili)
| Tabella | Colonne principali | Note |
|---|---|---|
| `AuditLog` | Id (bigint), At, StaffUserId, Action, EntityType, EntityId, BeforeJson, AfterJson, CorrelationId, IpAddress | solo inserimento: l'utente applicativo ha `INSERT`/`SELECT`, **non** `UPDATE`/`DELETE` |
| `AccessLog` | Id (bigint), At, StaffUserId, CustomerId (null), Section (`Header`, `TaxProfile`, `Delegations`, `Attachment`…), ResourceId (null), CorrelationId | apertura scheda e dati fiscali (REQ-CLI-009); download degli allegati con l'identificativo del file in `ResourceId` (D-111) |

### B.8 Infrastruttura
| Tabella | Note |
|---|---|
| `IntegrationRuns` | esecuzioni di import/sincronizzazioni: inizio, fine, letti, scritti, scartati, errore (ripresa idempotente, D-078) |
| `AppSettings` | Key (chiave), Value, UpdatedAt, UpdatedByStaffUserId: impostazioni modificabili dal Super Amministratore; una chiave assente vale il default scritto nel codice. Gli interruttori del deploy (es. `Modules:Support:Enabled`) restano nella configurazione del deploy |

### B.9 Assistenza (Fase 2, REQ-SUP-001…018)
Le tabelle sono create dalle migrazioni in ogni deploy, ma vengono lette e scritte solo se il modulo è attivo (`Modules:Support:Enabled`, D-040).

**Conversazioni e messaggi**
| Tabella | Colonne principali | Note |
|---|---|---|
| `SupportConversations` | Id (bigint, identità da 1000: è anche il numero mostrato come `#1234`, nessuna colonna Number separata), RequesterName, RequesterEmail, OwnerSessionId (null: sessione widget del visitatore che l'ha aperta), Channel (`PlatformChat`, `WebsiteChat`, `Email`), Status (`New`, `Assigned`, `WaitingOnCustomer`, `Resolved`, `Closed`), CustomerId (null), ContactId (null), IdentityVerified, MailboxId (null), CustomerReadMessageId (null: ultimo messaggio visto nel widget aperto, D-093), Subject, CategoryId, AssigneeStaffUserId, AssigneeMicroTeamId, PreviousConversationId, CreatedAt, FirstResponseAt, LastCustomerMessageAt, LastAgentMessageAt, ResolvedAt, AutoCloseAt, ClosedAt, AwaitingReplySince, OpenedOutOfHours, Rating (1–5), RatingComment, RatedAt, Source (`Hub`, `Tidio`), ExternalId, Version | stati di D-096; `IdentityVerified` vero solo per la chat in Piattaforma (D-095); `PreviousConversationId` per il ticket aperto dopo la chiusura; `Source/ExternalId` per l'import Tidio, unici insieme quando `Source = Tidio` (D-042, D-112); `AwaitingReplySince` = primo messaggio del cliente ancora senza risposta (orologio degli SLA, D-107), `OpenedOutOfHours` = chat aperta fuori orario, misurata come ticket |
| `SupportMessages` | Id (bigint), ConversationId, Kind (`Customer`, `Agent`, `InternalNote`, `System`), AuthorStaffUserId (null), Body (testo semplice, max 20.000), ClientMessageId, EmailMessageId, CreatedAt, EditedAt, DeletedAt, Source, ExternalId | `ClientMessageId` unique per conversazione: lo stesso invio ripetuto dal widget non crea doppioni; le note interne (`InternalNote`) non escono mai verso widget ed email (D-034) |
| `SupportMessageMentions` | MessageId, StaffUserId | menzioni nelle note interne → notifica (come B.3) |
| `SupportConversationEvents` | Id (bigint), ConversationId, At, Kind (`StatusChanged`, `Assigned`, `CategoryChanged`, `Linked`, `Merged`), FromValue, ToValue, StaffUserId | storia della conversazione; serve anche a calcolare gli SLA escludendo l'attesa del cliente (D-036, D-096) |
| `SupportConversationTags` | ConversationId, TagId | |
| `SupportConversationLinks` | Id, ConversationId, TargetType (`Subscription`, `Order`, `Delegation`, `Invoice`, `F24`, `TaxReturn`, `Case`, `Opportunity`, `Task`), TargetId, Label, CreatedAt, CreatedByStaffUserId | collegamenti di REQ-SUP-008; si possono scegliere solo i tipi per cui esiste una fonte (oggi `Delegation`, D-110); `Label` è copiata al collegamento; unico (ConversationId, TargetType, TargetId) |

**Contatti e sessioni del widget**
| Tabella | Colonne principali | Note |
|---|---|---|
| `SupportContacts` | Id, Email (normalizzata, unique), Name, CustomerId (null, collegamento non verificato), ConsentAt, ConsentTextVersion, Source (`Website`, `Email`, `Tidio`), CreatedAt | visitatori del sito e mittenti email; sono i lead di D-095, poi ripresi dal CRM (Fase 4) |
| `SupportWidgetSessions` | Id, TokenHash (unique, SHA-256), Kind (`Customer`, `Visitor`), CustomerId, ContactId, CreatedAt, ExpiresAt, LastSeenAt, RevokedAt | sessione del widget: nel DB solo l'impronta del token, mai il token |
| `UsedPlatformTokens` | Jti (chiave), ExpiresAt | ogni token della Piattaforma vale una sola volta; righe scadute eliminate dal Worker |

**Allegati (D-094)**
| Tabella | Colonne principali | Note |
|---|---|---|
| `SupportAttachments` | Id (uuid), ConversationId (null finché non inviato), MessageId (null finché non inviato), UploadedByKind (`Customer`, `Visitor`, `Staff`), UploadedBy, FileName, DeclaredContentType, SizeBytes, Sha256, StoragePath, ScanStatus (`Pending`, `Clean`, `Infected`, `Failed`), ScannedAt, ImageType (null: PNG, JPEG, GIF o WebP riconosciuti dai primi byte), UploadedAt | file su disco fuori dal sito e dal DB, nome interno casuale; scaricabile solo con `ScanStatus = Clean`; anteprima solo con `ImageType`; non inviati cancellati dopo 24 ore (D-111) |

**Email (D-097, D-100)**
| Tabella | Colonne principali | Note |
|---|---|---|
| `SupportMailboxes` | Id, Address (unique), DisplayName, IsActive, IsDefault, RefreshTokenProtected, AuthorizedAt, AuthorizedByStaffUserId, LastHistoryId, LastSyncAt, LastError | il token è cifrato con ASP.NET Data Protection (chiavi protette da DPAPI sul server), mai in chiaro |
| `SupportInboundEmails` | MailboxId + GmailMessageId (chiave), RfcMessageId, ConversationId, MessageId, FromAddress, ReceivedAt, Outcome (`Attached`, `NewConversation`, `IgnoredAutoReply`, `IgnoredLoop`, `Failed`) | ogni email letta una sola volta (ripresa idempotente); `RfcMessageId` serve ad abbinare le risposte (D-113) |
| `SupportOutboundEmails` | Id, ConversationId, MessageId (unique), MailboxId, ToAddress, Reason (`Reply`, `UnreadChat`), Status (`Pending`, `Sent`, `Failed`, `Cancelled`), Attempts, CreatedAt, NextAttemptAt, SentAt, GmailMessageId, RfcMessageId, LastError | coda di invio scritta nello stesso salvataggio del messaggio; una sola email per messaggio (indice unico al posto di `IdempotencyKey`, D-113) |

**Configurazione (D-038)**
| Tabella | Colonne principali | Note |
|---|---|---|
| `SupportCategories` | Id, Name (unique), DefaultTeamId, RouteToCustomerMicroTeam, SortOrder, IsActive, Version | 5 categorie iniziali di D-037; il default non è un vincolo |
| `SupportTags` | Id, Name (unique), IsActive | |
| `CannedResponses` | Id, Title (max 100), Body (max 5.000), CreatedByStaffUserId, CreatedAt, UpdatedByStaffUserId, UpdatedAt, IsActive (falso = eliminata), Version | variabili `{nome}`, `{cognome}`, `{abbonamento}`, `{rinnovo}`, `{commercialista}` (D-102) |
| `BusinessHours` | DayOfWeek, OpensAt, ClosesAt | lun–ven 9:00–17:30 (D-035) |
| `Holidays` | Date (chiave), Name | |
| `AppSettings` (B.8) | `Support:AutoCloseDays` = 7, `Support:Sla:ChatFirstResponseMinutes` = 5, `Support:Sla:TicketFirstResponseHours` = 4, `Support:Sla:FiscalResponseDays` = 2 (D-036), `Support:Revision` (versione dell'insieme di orari, festività e SLA, usata come ETag) | la versione del testo privacy resta nella configurazione del deploy (`Modules:Support:ConsentTextVersion`) |

Le statistiche (D-039, REQ-SUP-011) si calcolano in lettura da conversazioni ed eventi (tempi in orario di apertura, prima risposta confrontata con l'obiettivo del suo tipo, D-107): nessuna tabella di riepilogo finché i volumi lo permettono (D-098).

### B.10 Pratiche (Fase 3, REQ-PRA-001…011)

**Configurazione**
| Tabella | Colonne principali | Note |
|---|---|---|
| `CaseTypes` | Id, Code (unique: `ServicePlus`, `TaxReturn`), Name, IsActive, Version | i due tipi di D-114 creati dalla migrazione; altri tipi si aggiungono da configurazione (Super Amministratore) |
| `CaseStages` | Id, CaseTypeId, Name, SortOrder, IsFinal, WaitingOnCustomer, PlatformStep (null), IsActive | fasi ordinate (D-013, D-116); `IsFinal` = "Evasa" (chiude la pratica); `WaitingOnCustomer` sospende l'avviso di pratica ferma (REQ-PRA-002); `PlatformStep` = evento della Piattaforma che porta in questa fase (`QuestionnaireSigned`, `DelegationSigned`, …) |
| `CaseProducts` | Id, WooProductId, WooVariationId (null), CaseTypeId, ServiceName, IsActive | abbinamento prodotto WooCommerce → tipo e servizio (REQ-PRA-001); unico (WooProductId, WooVariationId). Anche il prodotto "dichiarazione acquistata a parte" punta a `TaxReturn` |

**Pratiche**
| Tabella | Colonne principali | Note |
|---|---|---|
| `Cases` | Id (bigint, identità da 1000: mostrato come `PR-1000`), CaseTypeId, StageId, ServiceName, CustomerId, MicroTeamId (null se il cliente non ha commercialista), ResponsibleStaffUserId (null), TaxYear (null), Source (`Order`, `Platform`, `Manual`, `ActiveCampaign`), SourceKey (null), OrderId (null), OrderLineId (null), OpenedAt, StageEnteredAt, StartedAt (null: uscita dalla prima fase), ClosedAt (null: ingresso nella fase finale), CreatedByStaffUserId (null), Version | `SourceKey` unico se presente: `order-line:{OrderLineId}`, `ac-deal:{id}`; per la dichiarazione unico (CustomerId, CaseTypeId, TaxYear): una pratica per cliente e anno, qualunque evento arrivi per primo (idempotenza, criteri di accettazione di D-117) |
| `CaseEvents` | Id (bigint), CaseId, At, Kind (`Created`, `StageChanged`, `Reassigned`, `PlatformEvent`, `Linked`, `Unlinked`), FromValue, ToValue, StaffUserId (null = sistema o Piattaforma), Detail | storico della pratica (REQ-PRA-008) e base del calcolo degli SLA |
| `CaseNotes` | Id, CaseId, AuthorStaffUserId, Body (testo semplice, max 10.000), Source (`Hub`, `ActiveCampaign`), AcNoteId (null, unico: import idempotente, D-124, migrazione `AddAcImport`), CreatedAt, EditedAt, DeletedAt, Version | come le note del cliente (B.3); le note delle offerte AC importate con `Source = ActiveCampaign` |
| `CaseNoteMentions` | NoteId, StaffUserId | genera notifica |
| `PlatformInboundEvents` | EventId (uuid, chiave, dato dalla Piattaforma), Kind, CustomerId, TaxYear, OccurredAt, PayloadJson (max 16 KB), ReceivedAt, Outcome (`Applied`, `Ignored`, `Rejected`), CaseId (null), Detail | ogni evento applicato una volta sola; la stessa `EventId` restituisce lo stesso esito (API §7) |

Collegamento ticket ↔ pratica: riga di `SupportConversationLinks` con `TargetType = Case` (REQ-PRA-010), già previsto in B.9.
Stato verso la Piattaforma: `PlatformSyncOutbox` con il nuovo `Kind = CaseStatusChanged` (solo dichiarazione), stessa consegna di API §2.
SLA: nessuna tabella; il Worker calcola ogni 15 minuti da `StartedAt`, `StageEnteredAt` e dalle fasi `WaitingOnCustomer`, in orario lavorativo (`BusinessHours`, `Holidays` di B.9, usati anche con il modulo assistenza spento). Avvisi con `Notifications.DedupKey` = `case-start:{id}` e `case-stuck:{id}:{StageEnteredAt}`: un solo avviso per attesa. Soglie in `AppSettings`: `Cases:Sla:StartDays` = 2, `Cases:Sla:StuckDays` = 10 (D-036).
Ricerca: le pratiche entrano in `SearchIndex` (`EntityType = Case`, titolo = servizio, sottotitolo = cliente e fase).

### B.11 Attività (Fase 3, REQ-ATT-001…007)
| Tabella | Colonne principali | Note |
|---|---|---|
| `WorkTasks` | Id (bigint), Title (max 300), Description (max 10.000), Status (`Todo`, `InProgress`, `Done`), DueDate (null), DueTime (null), AssigneeStaffUserId (null), AssigneeMicroTeamId (null), CustomerId (null), CaseId (null), ConversationId (null), CreatedByStaffUserId, CreatedAt, CompletedAt, CompletedByStaffUserId, DeletedAt, Version | "Task" è un nome riservato in .NET, da qui `WorkTask`; almeno un assegnatario (persona o micro team); creata da pratica o ticket eredita `CustomerId` (D-047) |
| `WorkTaskChecklistItems` | Id, TaskId, Text (max 500), IsDone, SortOrder, DoneAt, DoneByStaffUserId | |
| `WorkTaskComments` | Id, TaskId, AuthorStaffUserId, Body (max 10.000), CreatedAt, EditedAt, DeletedAt | |
| `WorkTaskCommentMentions` | CommentId, StaffUserId | |

Notifiche nuove (D-072): `TaskAssigned`, `TaskDueToday` (alle 8:30 del giorno di scadenza), `TaskOverdue` (il giorno lavorativo dopo), `CaseStartLate`, `CaseStuck`, `CasesReassigned` (D-017, una notifica con l'elenco); `DedupKey` per non ripeterle.

### B.12 Allegati di pratiche e attività
| Tabella | Colonne principali | Note |
|---|---|---|
| `WorkAttachments` | Id (uuid), OwnerType (`Case`, `WorkTask`), OwnerId (null finché non collegato), UploadedByStaffUserId, FileName, DeclaredContentType, SizeBytes, Sha256, StoragePath, ScanStatus, ScannedAt, ImageType, UploadedAt, DeletedAt | stesse regole e stesso servizio antivirus degli allegati dell'assistenza (D-094, D-111): 25 MB, Defender, solo download, cartella separata; non collegati cancellati dopo 24 ore. Oggi il file si carica già collegato (`OwnerId` valorizzato), in una sottocartella `work` della cartella allegati; `DeletedByStaffUserId` registra chi lo elimina |

### B.13 CRM: contatti e opportunità (base Fase 4, REQ-CRM-001…009) · APPROVATO (D-123)
| Tabella | Colonne principali | Note |
|---|---|---|
| `CrmContacts` | Id (bigint), Email (unica, minuscola), FirstName, LastName, Phone, CustomerId (null: cliente della Piattaforma con la stessa email), MarketingConsent (bool), MarketingConsentAt, MarketingConsentSource (testo: modulo, campagna, import AC), UnsubscribedAt, AcContactId (null, unico), CreatedAt, UpdatedAt, Version | la persona del lead; `CustomerId` aggiornato dal Worker confrontando le email con `hub.Customers` (REQ-CRM-007). Dati dell'export AC **esclusi**: documento d'identità, ID Stripe, IP, user agent (D-121) |
| `Opportunities` | Id (bigint, identità da 1000: `OP-1000`), ContactId, Stage (`ToContact`, `InContact`, `Won`, `Lost`), LostReason (`NoAnswer`, `NotInterested`, `Price`, `Competitor`, `Duplicate`, `Other`), LostNote, TaxRegime (null: `Forfettario`, `Semplificato`, `Ordinario`, `Other`), SourceChannel (`MetaAds`, `WebsiteForm`, `Manual`, `Partner`, `ActiveCampaign`, `Other`), SourceCampaign, SourceAdSet, SourceAd, SourceForm, OwnerStaffUserId (null), Value (decimal, null), OpenedAt, StageEnteredAt, LastActivityAt, InactivityWarnedAt, ClosedAt, WonCustomerId, WonOrderId, ActivationCaseId, AcDealId (null, unico), CreatedByStaffUserId, Version | fasi fisse di REQ-CRM-001; `LastActivityAt` = ultima nota, email, cambio fase o attività completata (D-066); `AcDealId` rende l'import idempotente |
| `OpportunityEvents` | Id (bigint), OpportunityId, At, Kind (`Created`, `StageChanged`, `Assigned`, `Won`, `Lost`, `Reopened`, `InactivityWarning`, `AutoClosed`, `EmailSent`), FromValue, ToValue, StaffUserId (null = sistema), Detail | cronologia |
| `CrmNotes` | Id, ContactId, OpportunityId (null), AuthorStaffUserId (null per le importate), Body (max 10.000), Source (`Hub`, `ActiveCampaign`), AcNoteId (null, unico), CreatedAt, EditedAt, DeletedAt, Version | nota del contatto (visibile in tutte le sue opportunità) o di una opportunità; note AC dei **clienti** vanno invece in `CustomerNotes` (B.3) con `Source = ActiveCampaign` |
| `CrmNoteMentions` | NoteId, StaffUserId | notifica |
| `CrmSalesReps` | StaffUserId (chiave), IsActive, AwayFrom (null), AwayTo (null), SortOrder | commerciali per l'assegnazione a turno (D-064): disponibile = attivo, non uscito (D-077), non in assenza oggi; configurati dal Super Amministratore |
| `CrmFormSubmissions` | Id (uuid), ReceivedAt, FormKey, IpHash (SHA-256 con sale), PayloadJson (max 16 KB), Outcome (`Created`, `Merged`, `Spam`, `Rejected`), OpportunityId (null) | registro degli invii del modulo del sito; conservato 90 giorni |

- `WorkTasks` (B.11) + `OpportunityId` (null): attività collegate all'opportunità; creata da lì eredita il contatto, non un cliente.
- Assegnazione a turno: `AppSettings` `Crm:RoundRobin:LastStaffUserId`; soglie `Crm:Inactivity:WarnDays` = 30, `Crm:Inactivity:CloseDays` = 90.
- Vinta automatica (REQ-CRM-006): il Worker legge gli ordini pagati di `hub.Orders` (D-081) e, se l'email del cliente corrisponde a un contatto con opportunità aperta, la chiude vinta (`WonOrderId`). Fino a D-081 solo a mano.
- Ricerca: `SearchIndex` con `EntityType = opportunity` (titolo = nome del contatto, sottotitolo = email, regime, fase).
- Notifiche nuove: `LeadAssigned`, `LeadInactive`, `CrmNoteMention`.

### B.14 Attivazione cliente (base Fase 4, REQ-ATV-001…004) · APPROVATO (D-123)
- Nessuna tabella nuova: nuovo tipo in `CaseTypes` con `Code = Activation` e fasi in `CaseStages` creati dalla migrazione: Affidamento, Cambio commercialista, Apertura P.IVA, Deleghe, Operativo (`IsFinal`). Cambio commercialista e Apertura P.IVA sono fasi alternative: si salta quella che non serve (lo spostamento di fase è libero, REQ-PRA-009).
- `Cases.Source` + `Opportunity`; `Cases.SourceKey = opportunity:{Id}` (una attivazione per opportunità vinta); import AC con `SourceKey = ac-deal:{id}`.
- Stato in scheda cliente: l'ultima pratica di attivazione del cliente (fase attuale, oppure "Operativo").
- *Tre tipi per regime (D-162, migrazione `AddActivationTypes`)*: `Activation` (rinominato "Attivazione forfettario", stesso id di prima),
  `ActivationSemplificato` e `ActivationOrdinario`, ciascuno con le cinque fasi copiate. La migrazione sposta le attivazioni esistenti nel
  tipo del regime della loro opportunità (`Opportunities.ActivationCaseId`, `TaxRegime`), nella fase con lo stesso ordine; le altre restano
  nel forfettario. Il nome del servizio diventa il nome del tipo. Un'attivazione già aperta resta nel suo tipo anche se il regime cambia dopo.
- *Come realizzato*: le fasi "Cambio commercialista" e "Deleghe" sono segnate "in attesa del cliente" (non contano come ferme). Un'opportunità vinta il cui contatto non è ancora cliente apre l'attivazione quando il Worker collega l'email al cliente (REQ-CRM-007); l'id della pratica è in `Opportunities.ActivationCaseId`. Migrazione `AddActivation`.

### B.15 Progetti (base Fase 5, REQ-PRJ-001…004) · APPROVATO (D-123)
| Tabella | Colonne principali | Note |
|---|---|---|
| `Spaces` | Id (uuid), Name, TeamId (null: spazio di un team), Color, IsArchived, CreatedAt, Version | uno per team più spazi condivisi (D-046) |
| `SpaceMembers` | SpaceId, StaffUserId | per "i miei spazi" e le notifiche; la visibilità resta aperta a tutti (D-024) |
| `Projects` | Id (bigint, `PJ-1000`), SpaceId, Name, Description, OwnerStaffUserId, StartDate, DueDate, Status (`Active`, `OnHold`, `Completed`, `Archived`), CreatedAt, Version | |
| `ProjectStatuses` | Id (uuid), ProjectId, Name, Color, SortOrder, Category (`Todo`, `InProgress`, `Done`) | stati personalizzati; il progetto nasce con Da fare / In corso / Fatto; la categoria tiene allineato `WorkTasks.Status` (dashboard, scadenze, completamento) |

- `WorkTasks` (B.11) + `ProjectId` (null), `ProjectStatusId` (null, obbligatorio se `ProjectId`); un'attività sta in al massimo un progetto.
- *Come realizzato*: un'attività di progetto non può essere anche un'attività di vendita. Se dalla dashboard o dall'elenco attività se ne cambia lo stato generico, va nel primo stato del progetto di quella categoria. Togliere uno stato usato richiede di indicare dove vanno le sue attività (anche quelle eliminate seguono); cambiare la categoria di uno stato aggiorna `Status` delle sue attività. Un progetto archiviato non accetta attività nuove. Permessi `projects.read`, `projects.write` (ruolo Personale) e `projects.manage`; gli spazi li configura solo il Super Amministratore. Migrazione `AddProjects`.

### B.16 Email (base Fase 6, REQ-EML-001…005) · APPROVATO (D-123)
**Email 1:1 (Gmail, account dell'operatore, D-071)**
| Tabella | Colonne principali | Note |
|---|---|---|
| `StaffGmailGrants` | StaffUserId (chiave), GoogleEmail, RefreshTokenProtected, Scopes, GrantedAt, RevokedAt | consenso incrementale dell'operatore (`gmail.send`, `gmail.readonly`); token cifrato con Data Protection (come la casella `assistenza@`, D-097) |
| `DirectEmails` | Id (bigint), StaffUserId, CustomerId (null), ContactId (null), OpportunityId (null), Direction (`Out`, `In`), FromEmail, ToEmail, Subject, BodyText (max 50.000), GmailMessageId (unico), GmailThreadId, At, Status (`Sent`, `Failed`, `Received`) | compaiono nella cronologia del cliente o dell'opportunità; il Worker legge **solo i thread avviati dal Hub** per raccogliere le risposte (nessuna sincronizzazione della casella, D-071) |

**Invii massivi (Brevo, D-058)**
| Tabella | Colonne principali | Note |
|---|---|---|
| `EmailCampaigns` | Id (bigint), Name, Kind (`Service`: avviso ai clienti; `Marketing`: offerta ai lead), Audience (`Customers`, `Leads`), FilterJson, Subject, BodyHtml (max 200 KB, ripulito sul server), FromName, FromEmail (mittenti ammessi in configurazione), Status (`Draft`, `Tested`, `Sending`, `Sent`, `Failed`, `Cancelled`), TestSentAt, TestSentTo, RecipientCount, SentAt, CreatedByStaffUserId, SentByStaffUserId, Version | invio solo dopo una prova (`Tested`) e una conferma con il numero dei destinatari |
| `EmailCampaignRecipients` | CampaignId, Email, CustomerId (null), ContactId (null), Status (`Pending`, `Sent`, `Delivered`, `Opened`, `Clicked`, `SoftBounce`, `HardBounce`, `Complaint`, `Unsubscribed`, `Failed`, `Skipped`), BrevoMessageId, SentAt, LastEventAt | chiave (CampaignId, Email): un destinatario una volta sola; `Skipped` = escluso da `EmailSuppressions` o senza consenso |
| `EmailSuppressions` | Email (chiave), Reason (`Unsubscribed`, `HardBounce`, `Complaint`, `Manual`), Scope (`Marketing`, `All`), At, Source | escluse dagli invii successivi; la disiscrizione blocca solo il marketing, rimbalzo e reclamo tutto |
| `BrevoWebhookEvents` | Id (chiave dell'evento Brevo), ReceivedAt, Kind, Email, BrevoMessageId, PayloadJson (max 16 KB), Processed | ogni evento applicato una volta |

- Destinatari `Customers`: da `hub.Customers` con filtri su regime (`hub.CustomerTaxProfiles`) e stato abbonamento (`hub.Subscriptions`); `Leads`: `CrmContacts` con `MarketingConsent` e senza disiscrizione.
- Collegamento di disiscrizione: token firmato (Data Protection, nessun dato in chiaro) per destinatario.
- *Come realizzato*: la campagna conserva il testo scritto dall'operatore (`BodyText`, al posto di `BodyHtml`): l'HTML viene generato dal server a ogni invio con tutto il testo codificato, più solo paragrafi, **grassetto**, link https e `{{nome}}`, quindi non c'è HTML esterno da ripulire. `EmailCampaignRecipients` ha anche FirstName, SkipReason (motivo dell'esclusione) e Attempts; `EmailCampaigns` anche StartedAt e LastError; `StaffGmailGrants` anche RevokeRequestedAt (disattivazione o uscita della persona: il Worker revoca il token a Google e lo cancella) e LastError. Un'offerta (Marketing) parte solo a indirizzi con un contatto con consenso registrato, qualunque sia il pubblico. Il filtro per stato dell'abbonamento non c'è ancora: la vista `hub.Subscriptions` non è letta dal Hub. Migrazione `AddEmail`.

---

### B.17 Automazioni (Fase 4 completa, REQ-AUT-001…014) · APPROVATO (D-131)
**Definizioni** (schema `dbo`, tabelle del Hub):

| Tabella | Colonne principali | Note |
|---|---|---|
| `Automations` | Id (identity da 1000, mostrato `AU-…`), Name, Description, State (`Draft`, `Active`, `Paused`, `Archived`), PausedReason (`Manual`, `RateLimit`, `Errors`), DraftGraph (JSON dell'editor), DraftHash, ActiveVersionNumber, HourlyLimit (predefinito 200), CreatedBy/At, UpdatedBy/At, Version | una sola bozza per automazione; il grafo descrive blocchi e collegamenti dell'editor |
| `AutomationVersions` | AutomationId + Number (chiave), Graph (JSON, immutabile), TriggerKind, TriggerFilter (JSON), GraphHash, SimulationId, PublishedBy/At | creata all'attivazione; le esecuzioni restano legate al proprio numero di versione |
| `AutomationSimulations` | Id, AutomationId, GraphHash, RunBy/At, PeriodFrom/To, Matches, ActionCounts (JSON), Sample (JSON, prime 50 persone con le azioni previste), Warnings (JSON) | l'attivazione richiede una simulazione dello **stesso** `GraphHash` fatta da meno di 24 ore |

**Esecuzione**:

| Tabella | Colonne principali | Note |
|---|---|---|
| `AutomationEvents` | Id (bigint), Kind, SubjectType (`Customer`, `Contact`, `Opportunity`, `Case`, `Task`, `Order`, `Subscription`, `CalendlyBooking`), SubjectId, CustomerId, ContactId, Payload (JSON, solo identificativi e valori del filtro), OccurredAt, CausedByRunId, Depth, ProcessedAt | scritti dai moduli nella **stessa transazione** del cambiamento (outbox); il Worker li consuma in ordine |
| `AutomationRuns` | Id (bigint), AutomationId, VersionNumber, EventId, SubjectType, SubjectId, CustomerId, ContactId, State (`Running`, `Waiting`, `Completed`, `Failed`, `Cancelled`), CurrentStepKey, WaitingUntil, WaitingForEvent, ElsaInstanceId, Depth, StartedAt, FinishedAt, Error | indice unico (AutomationId, EventId): **una sola esecuzione per evento**; avvio manuale con un evento `ManualStart` dedicato |
| `AutomationRunSteps` | Id (bigint), RunId, StepKey, BlockKind, At, Outcome (`Done`, `Skipped`, `Failed`, `Retrying`), Detail (max 1.000) | storico leggibile da persona e automazione |

- Blocco dei cicli: un evento generato da un'azione di automazione porta `CausedByRunId` e `Depth + 1`; oltre **profondità 3** l'evento non avvia altre automazioni (passo `Skipped`, avviso a chi l'ha creata).
- Soglia oraria: più di `HourlyLimit` esecuzioni avviate in un'ora → `Paused` con `RateLimit` e notifica; 5 errori consecutivi → `Paused` con `Errors`.
- **Elsa** (D-070): tabelle proprie nello schema `elsa` dello stesso database (pacchetto `Elsa.Persistence.EFCore.SqlServer`, migrazioni di Elsa). Il Hub traduce ogni versione in una definizione Elsa con attività Consulens; Elsa tiene attese e ripresa delle esecuzioni, il Hub tiene lo storico leggibile (`AutomationRuns`, `AutomationRunSteps`).
  - *Come realizzato (D-132):* le tabelle di Elsa stanno nello schema predefinito di Elsa nello stesso database e si creano con le migrazioni di Elsa all'avvio del Worker. Invece di una definizione Elsa per ogni versione c'è **un solo flusso Elsa fisso** (`consulens-automation-run`, un'istanza per esecuzione, correlata dall'id dell'esecuzione) con un'unica attività Consulens: chiede al Hub di eseguire i blocchi della versione fino alla prossima attesa e poi attende con Elsa (timer, data, oppure un evento indirizzato a quell'istanza). Così il disegno resta nel Hub e una nuova versione non richiede definizioni nuove in Elsa. Il passo corrente dell'esecuzione (`CurrentStepKey`) è la fonte di verità: se il Worker si ferma a metà, la ripresa non ripete le azioni già fatte, e una seconda istanza Elsa per la stessa esecuzione si chiude subito.
  - *Come realizzato:* il **tempo massimo** di un'attesa di evento lo controlla il Hub (ogni 5 secondi), che riprende l'esecuzione sul ramo "tempo scaduto"; Elsa attende solo l'evento.
  - *Come realizzato:* una **bozza incompleta si salva** comunque, con l'elenco dei problemi blocco per blocco; simulazione e attivazione la rifiutano finché i problemi restano.

**ActiveCampaign** (D-125, REQ-AUT-006, 007):

| Tabella | Colonne principali | Note |
|---|---|---|
| `AcContacts` | Email (chiave, minuscolo), AcContactId, LastPushedHash, LastPushedAt, LastError | collegamento Hub ↔ contatto AC |
| `AcCommands` | Id (bigint), Email, Kind (`UpsertContact`, `AddTag`, `RemoveTag`, `SetField`, `AddToList`, `RemoveFromList`, `AddToAutomation`), Target (id AC), Value, RunId, CreatedAt, Attempts, NextAttemptAt, DoneAt, Error | coda verso AC (al massimo 4 richieste al secondo); un `UpsertContact` precede sempre le altre azioni sulla stessa email |
| `AcCatalog` | Kind (`Tag`, `List`, `Field`, `Automation`) + AcId (chiave), Name, RefreshedAt | elenchi per l'editor, aggiornati ogni ora e a richiesta |

**Calendly** (D-128, REQ-AUT-008):

| Tabella | Colonne principali | Note |
|---|---|---|
| `CalendlyBookings` | Id (bigint), InviteeUri (unico), EventTypeUri, EventTypeName, InviteeEmail, InviteeName, StartAt, EndAt, State (`Scheduled`, `Canceled`, `NoShow`), CanceledAt, CustomerId, ContactId, ReceivedAt, UpdatedAt | le risposte alle domande del modulo Calendly **non** si salvano |

**WooCommerce** (D-129, REQ-AUT-009; transitorio, poi Piattaforma):

| Tabella | Colonne principali | Note |
|---|---|---|
| `WooSubscriptions` | Id (id Woo), WooCustomerId, CustomerId, Email, Status, PlanName, ProductId, BillingPeriod, BillingInterval, Total, PaymentMethodTitle, StartDate, NextPaymentDate, LastPaymentDate, PaymentRetryDate, EndDate, ModifiedAt (Woo), SyncedAt | `CustomerId` da `hub.Customers.WordPressId = WooCustomerId`, altrimenti per email |
| `WooOrders` | Id (id Woo), WooCustomerId, CustomerId, Email, Status, Total, PaymentMethodTitle, CreatedAt, PaidAt, SubscriptionId, ModifiedAt (Woo), SyncedAt | |
| `WooOrderItems` | OrderId + LineId (chiave), ProductId, VariationId, Name, Quantity, Total | |

- Letti tramite l'interfaccia `ICommerceSource` (oggi WooCommerce, poi Piattaforma): scheda cliente, servizi plus automatici (B.10, sostituisce `hub.Orders`), opportunità vinta all'acquisto (B.13), filtri degli invii (B.16) e inizi delle automazioni.
- Eventi di automazione generati dal confronto con lo stato precedente: `OrderPaid`, `SubscriptionRenewalDue` (N giorni prima di `NextPaymentDate`, calcolato ogni ora), `SubscriptionRenewalFailed`, `SubscriptionOnHold`, `SubscriptionExpired`, `SubscriptionCancelled`.
- Rinnovi verso AC (REQ-AUT-014): a ogni cambio di `NextPaymentDate` o `Status` il Hub accoda `SetField` sui campi AC "Prossimo Rinnovo" e stato abbonamento (campi configurabili).

**Note di realizzazione (ActiveCampaign e Calendly)**
- `AcCommands`: un `UpsertContact` porta nome, cognome e telefono nel valore (JSON); se i dati sono uguali all'ultimo invio (`AcContacts.LastPushedHash`) non si richiama AC. I comandi di una stessa email partono in ordine: uno in attesa di nuovo tentativo trattiene i successivi. I comandi di marketing si ricontrollano al momento dell'invio (consenso del contatto vendite, nessuna esclusione): se manca, il comando si chiude con l'errore "consenso".
- `SetField` usa `contact/sync` con il campo, così non serve conoscere prima l'id del valore. Le rimozioni (tag, lista) non creano il contatto in AC se non esiste.
- Rinnovi verso AC: solo per i cambi visti dal Hub; la prima lettura di WooCommerce (storico) non accoda nulla.
- `CalendlyBookings`: un annullamento fatto per spostare la call (`rescheduled`) non genera "Call annullata"; la nuova prenotazione arriva come "Call prenotata". Un no-show annullato riporta la prenotazione a "prenotata" senza evento.
- `ExternalCatalog`: sostituito tipo per tipo; un tipo che non si riesce a leggere tiene i nomi precedenti.

### B.18 Progetti completi, primo rilascio (Fase 5, REQ-PRJ-101…112) · APPROVATO (D-140)
| Tabella | Colonne principali | Note |
|---|---|---|
| `ProjectFolders` | Id (uuid), SpaceId, Name, MicroTeamId (null, univoco se valorizzato), SortOrder, IsArchived, ClickUpId (null, univoco), CreatedAt, Version | cartelle dei micro team: create, rinominate e archiviate dal Worker in base ai micro team (non modificabili a mano) |
| `WorkTaskParticipants` | TaskId, StaffUserId, AddedAt, AddedByStaffUserId | chiave (TaskId, StaffUserId); il responsabile non può essere anche partecipante |
| `CustomFields` | Id (uuid), SpaceId (null), ProjectId (null), Name, Type (`Text`, `LongText`, `Number`, `Currency`, `Date`, `Checkbox`, `Dropdown`, `MultiSelect`, `Person`, `Email`, `Phone`, `Url`), Options (JSON `[{id, label, color}]`, solo menu), SortOrder, IsArchived, ClickUpId, CreatedAt, Version | esattamente uno tra SpaceId e ProjectId; un campo di spazio vale per tutti i suoi progetti |
| `WorkTaskFieldValues` | TaskId, FieldId, Value (nvarchar 4000, forma normalizzata per tipo: testo, numero invariante, data ISO, `true`/`false`, id opzioni, id persona), UpdatedAt, UpdatedByStaffUserId | chiave (TaskId, FieldId); valore vuoto = riga eliminata; indice (FieldId, Value) per filtri e ordinamento della Tabella |
| `TableViewPreferences` | StaffUserId, ProjectId, Settings (JSON: colonne, ordinamento, filtri, raggruppamento), UpdatedAt | una per persona e progetto |
| `TaskTemplates` | Id (uuid), SpaceId (null = tutti gli spazi), Name, Content (JSON: titolo, descrizione, checklist, sotto-attività, priorità, valori dei campi, responsabile, partecipanti, `dueInDays`), CreatedByStaffUserId, UpdatedAt, IsArchived, Version | |
| `ProjectTemplates` | Id (uuid), SpaceId (null), Name, Content (JSON: stati, campi di progetto, attività e sotto-attività con `dueInDays` dalla data di inizio), CreatedByStaffUserId, UpdatedAt, IsArchived, Version | |
| `WorkTaskDependencies` | TaskId (bloccata), DependsOnTaskId, CreatedAt | chiave (TaskId, DependsOnTaskId); riempita dalla migrazione, modifica e vista nel secondo rilascio |

- `Projects` + `FolderId` (null, cartella dello stesso spazio), `ClickUpId` (null, univoco). `Spaces`, `ProjectStatuses` + `ClickUpId`.
- `WorkTasks` + `ParentTaskId` (null: un solo livello, la sotto-attività sta nello stesso progetto o senza progetto come il padre), `Priority` (`None`, `Low`, `Normal`, `High`, `Urgent`; default `None`), `ClickUpId` (null, univoco). Indice (ParentTaskId).
- `WorkTaskComments` + `ClickUpId` (null, univoco), `ImportedAuthorName` (null: autore di ClickUp non riconosciuto tra il personale; nessun account creato). Le risposte di ClickUp diventano commenti in ordine di data, con il riferimento al commento a cui rispondono nel testo.
- `Cases` + `CommerceSubscriptionId` (null, abbonamento WooCommerce collegato, B.17), `ClickUpId` (null, univoco). Tipo di pratica **Disdetta** con fasi Da elaborare → In elaborazione → Abbonamento concluso (chiusura) / Disdetta rifiutata (chiusura).
- Migrazione `AddProjectsRelease1`.
  - *Come realizzato:* i modelli di attività e di progetto stanno in **un'unica tabella** `WorkTemplates` con il campo `Kind` (`Task`, `Project`); il contenuto resta JSON.
  - *Come realizzato:* nessun indice su (FieldId, Value): la vista Tabella filtra e ordina in memoria sulle attività del progetto (al massimo 2000 righe), sufficiente per i volumi attuali (726 attività in tutto ClickUp).
  - *Come realizzato:* nei progetti un'attività può restare **senza responsabile** (in ClickUp 106 attività non ne hanno); fuori dai progetti resta obbligatorio.
  - *Come realizzato:* una pratica può avere **più fasi finali** (Disdetta: "Abbonamento concluso" e "Disdetta rifiutata").
  - *Come realizzato:* `Cases.CommerceSubscriptionId` non ha chiave esterna verso `WooSubscriptions`, perché gli abbonamenti si possono rileggere da capo da WooCommerce; il Hub accetta solo un abbonamento dello stesso cliente.
  - *Come realizzato:* le regole "solo Super Amministratore" (campi di spazio, modelli per tutti gli spazi) si controllano sul flag `IsSuperAdmin`, non su `projects.manage`, che è nel ruolo Personale.
  - *Come realizzato:* le notifiche di attività ai partecipanti (commenti, cambi di stato) **non** sono deduplicate: ogni evento ne genera una.
  - *Come realizzato (migrazione):* le attività di ClickUp **archiviate e non chiuse** entrano come fatte e compaiono nel rapporto; gli stati delle liste che li ridefiniscono si ricavano dagli stati usati dalle attività (l'esportazione non li riporta), garantendo almeno uno stato "da fare" e uno "fatto"; gli allegati non si importano (106, solo elencati nel rapporto); le note della pratica Disdetta si importano solo quando la pratica viene creata, non ai rilanci.

### B.19 Progetti completi, secondo rilascio "Pianificazione" (Fase 5, REQ-PRJ-201…211) · APPROVATO (D-145)
| Tabella | Colonne principali | Note |
|---|---|---|
| `WorkTasks` (modifiche) | + StartDate (date, null), + EstimateMinutes (int, null) | vincolo StartDate ≤ DueDate; indice (ProjectId, StartDate, DueDate) per il Gantt |
| `WorkTaskDependencies` (modifiche) | + CreatedByStaffUserId (null per quelle importate) | chiave (TaskId, DependsOnTaskId) invariata; nessun cappio (TaskId ≠ DependsOnTaskId); i cicli si controllano nel servizio prima di salvare |
| `TimeEntries` | Id (uuid), TaskId, StaffUserId, Day (date), Minutes (int, 1…1440), Note (≤ 500, null), Source (Timer/Manual), CreatedAt, Version | indici (TaskId), (StaffUserId, Day); il cliente non si salva: si ricava dall'attività al momento del calcolo |
| `RunningTimers` | StaffUserId (chiave), TaskId, StartedAt | un solo timer per persona; fermandolo diventa una `TimeEntry` (ripartita per giorno se scavalca la mezzanotte, ora di Roma); se resta acceso oltre 12 ore si ferma da solo a 12 ore e la persona riceve una notifica |

Regole:
- **Spostamento automatico** (REQ-PRJ-205): quando cambia la scadenza di A (o l'inizio, se A non ha scadenza), per ogni attività B non fatta che attende A e inizia prima della fine di A, B si sposta in avanti dello scarto, mantenendo la durata; si prosegue a catena, in ampiezza, una sola volta per attività. Tutto in una transazione con la modifica di A: o tutte le date o nessuna. Un'attività senza date non si sposta e ferma la catena su quel ramo.
- **Anteprima**: lo stesso calcolo senza salvare restituisce l'elenco delle attività che verrebbero spostate; il salvataggio vero lo ricalcola (nel frattempo altri potrebbero aver cambiato date).
- **Totali per cliente**: tempo delle attività con CustomerId del cliente oppure collegate a una sua pratica; calcolati al momento con una query aggregata, senza tabelle di riepilogo.
- **Migrazione**: `clickup-import` porta anche `start_date`; rilanciandola aggiorna StartDate solo se nel Hub è vuota.
- Il registro delle modifiche annota per ogni attività spostata: data precedente, nuova, attività che ha causato lo spostamento.

**Come realizzato** (16/12/2026)
- Lo spostamento automatico è calcolato da `TaskPlanner`: visita le attività che aspettano (fino a 5.000 raggiungibili) e le sposta in ordine di dipendenza, così ognuna si sposta una volta sola anche quando aspetta più attività. Un'attività può iniziare lo **stesso giorno** in cui finisce quella che aspetta: si sposta solo se inizierebbe prima. Oltre 500 attività da spostare la modifica è rifiutata.
- Completare un'attività che aspetta attività non fatte chiede conferma (409 `open-dependencies`, come per le sotto-attività).
- Il timer fermato a cavallo della mezzanotte crea una registrazione per ogni giorno (ora di Roma); un timer acceso oltre 12 ore viene fermato dal Worker a 12 ore, con notifica.
- Nel Gantt la libreria considera la fine esclusiva: la barra va dall'inizio al giorno dopo la scadenza. Le attività di altri progetti collegate da una dipendenza compaiono in sola lettura, con il nome del progetto. Il doppio clic apre la pagina dell'attività invece dell'editor della libreria.
- Il timer acceso si vede in basso al centro su ogni pagina, con il link all'attività e "Ferma".
- Nella scheda cliente la sezione "Tempo dedicato" compare solo se nell'ultimo anno c'è tempo registrato.


### B.20 Progetti completi, terzo rilascio "Il resto" (Fase 5, REQ-PRJ-301…312) · APPROVATO (D-153)
| Tabella | Colonne principali | Note |
|---|---|---|
| `ChatChannels` | Id (guid), Kind (General, Space, Project, Free, Direct), Name (null per i diretti), SpaceId (null), ProjectId (null), IsPrivate, CreatedByStaffUserId, CreatedAt, ArchivedAt (null), LastMessageAt, Version | uno per spazio e uno per progetto (indici unici filtrati su SpaceId e ProjectId); il canale di un progetto archiviato diventa di sola lettura |
| `ChatMembers` | ChannelId, StaffUserId (chiave doppia), JoinedAt, LastReadMessageId (null), Muted, IsAdmin | nei canali di spazio e progetto i membri seguono chi può vedere lo spazio; nei diretti al massimo 9; indice (StaffUserId) |
| `ChatMessages` | Id (bigint, identità: ordina i messaggi), ChannelId, ParentMessageId (null, filo), AuthorStaffUserId, Body (testo, max 10.000), Mentions (json: persone, @canale), CreatedAt, EditedAt (null), DeletedAt (null), TaskId (null, attività creata dal messaggio), ReplyCount, LastReplyAt, Version | indice (ChannelId, Id); un messaggio cancellato perde il testo e resta come "messaggio cancellato"; ricerca full-text sul testo (catalogo esistente) |
| `ChatReactions` | MessageId, StaffUserId, Emoji (max 16) (chiave tripla), CreatedAt | |
| `ChatPins` | ChannelId, MessageId (chiave doppia), PinnedByStaffUserId, PinnedAt | al massimo 50 per canale |
| `WorkAttachments` (modifiche) | OwnerType + `ChatMessage` | stessi limiti, antivirus e archiviazione degli allegati di attività e pratiche |
| `GoalFolders` | Id (guid), Name, SortOrder, IsArchived, Version | |
| `Goals` | Id (guid), FolderId (null), Name, Description (null), OwnerStaffUserId, DueDate (null), IsArchived, CreatedByStaffUserId, CreatedAt, Version | |
| `GoalTargets` | Id (guid), GoalId, Name, Kind (Number, Currency, Boolean, Tasks, Project), StartValue, CurrentValue, TargetValue (decimal 18,2, null per Boolean/Tasks/Project), Done (bit, per Boolean), ProjectId (null), SortOrder, Version | avanzamento del traguardo: numero e valuta (attuale − iniziale)/(obiettivo − iniziale) limitato a 0–100%; sì/no 0 o 100%; attività e progetto = attività fatte / totali (calcolato alla lettura) |
| `GoalTargetTasks` | TargetId, TaskId (chiave doppia) | per i traguardi di tipo Tasks |
| `GoalTargetUpdates` | Id, TargetId, OldValue, NewValue, Note (null), StaffUserId, At | storico dei valori dei traguardi numerici |
| `TaskRecurrences` | TaskId (chiave: l'attività che porta la ricorrenza), Unit (Day, Week, Month, Year, DayOfMonth), Interval (1–365), DayOfMonth (1–31, null), Mode (OnCompletion, OnSchedule), LeadDays (0–60, per OnSchedule), EndsOn (null), NextDueDate, LastSpawnedTaskId (null), Version | la ricorrenza passa alla copia: la nuova attività diventa la portatrice e la precedente la perde; il giorno 31 nei mesi più corti diventa l'ultimo giorno del mese |
| `WorkTasks` (modifiche) | + RecurrenceSourceTaskId (null) | l'attività da cui è nata la copia |
| `AutomationEvents` | nuovi tipi di evento: task.created, task.status_changed, task.assignee_changed, task.priority_changed, task.commented, task.due_soon, task.overdue (soggetto Task, già previsto) | task.due_soon e task.overdue li genera il Worker una volta per attività e per scadenza |

Regole:
- Canali e messaggi diretti: chi non è membro non legge e non scrive; l'API lo controlla su ogni richiesta e il canale in tempo reale manda i messaggi solo ai membri (gruppo SignalR per canale, iscrizione verificata sul database).
- Non letti: calcolati da LastReadMessageId; il contatore totale è nel menu.
- Accesso eccezionale (D-147): una riga in `AccessLogEntry` (Section "ChatAudit", motivo obbligatorio, conversazione aperta); l'apertura dà la lettura per 60 minuti e non rende membri.
- Dashboard: nessuna tabella; calcolate alla lettura dalle attività, dal tempo (solo totali) e dagli obiettivi collegati.
- Conservazione: messaggi e allegati della chat secondo la politica di conservazione (D-069); in attesa, nessuna cancellazione automatica.

**Come realizzato** (16/12/2026)
- Canale generale (D-154): `Kind = General`, nome "Consulens", uno solo (se due nascono insieme si usa il più vecchio); ognuno ci entra alla prima apertura della chat, i Super Amministratori come amministratori; uscita e rimozione dei membri rifiutate. Nessuna colonna nuova: `Kind` è già testo.
- Iscrizione ai canali di spazio e generale: avviene alla lettura dell'elenco dei canali, non con un processo a parte; chi ha in carico un progetto entra anche nel canale del progetto.
- Menzioni: nel testo salvato sono `<@id-della-persona>`; il client le mostra come "@Nome".
- Ricorrenze: la ricorrenza passa alla copia appena creata (l'attività chiusa non la porta più), così ce n'è sempre una sola attiva per serie.
- Obiettivi: il valore dei traguardi lo aggiorna il responsabile dell'obiettivo o un **Super Amministratore**, non chi ha `projects.manage` (che è nel ruolo Personale).
- Eventi di scadenza delle automazioni (task.due_soon, task.overdue): una volta sola per attività e per scadenza; il Worker li controlla ogni 15 minuti insieme alle copie a calendario delle ricorrenze.
- Accesso eccezionale: l'API c'è, la pagina no. Chi ha `chat.audit` apre una conversazione conoscendone l'identificativo; la pagina si farà quando OI-37 sarà chiuso.

### B.21 Allineamento con ActiveCampaign e ClickUp (REQ-SYN-001…009) · APPROVATO (D-161)

**Come funziona.** Il Worker fa due tipi di giro per sistema, uno alla volta (lucchetto per sistema):
- **incrementale ogni 15 minuti**: chiede solo ciò che è cambiato dall'ultimo giro riuscito, con 5 minuti di sovrapposizione
  (i filtri delle API includono il limite). AC: `deals?filters[updated_after]`, `contacts?filters[updated_after]`, note nuove da
  `notes?orders[cdate]=DESC` fino a quelle già viste, note delle offerte cambiate da `deals/{id}/notes`. ClickUp:
  `team/{id}/task?date_updated_gt=…&include_closed=true&subtasks=true`, commenti delle attività cambiate;
- **completo ogni notte (02:30)**: rilegge tutti gli identificativi e le note/commenti. Serve per ciò che le API non segnalano
  come modifica: elementi cancellati, attività archiviate, note di AC modificate (le API non filtrano le note per data di modifica),
  commenti di ClickUp modificati. Costo stimato: circa 2.000 richieste ad AC e 600 a ClickUp, in pochi minuti.

Ogni elemento si aggiorna sulle righe che il primo import ha già creato, riconosciute dagli identificativi esistenti (`AcContactId`,
`AcDealId`, `AcNoteId`, `ExternalId`, `ClickUpId`, `SourceKey 'ac-deal:…'`): niente doppioni. Le regole di corrispondenza sono quelle
del primo import (pipeline escluse, fasi → fasi della pratica, persone per email).

| Tabella / colonna | Contenuto |
|---|---|
| `SyncStates` (nuova) | Una riga per sistema (`ActiveCampaign`, `ClickUp`): `Watermark` (inizio dell'ultimo giro incrementale riuscito), `LastIncrementalAt`, `LastFullAt`, `LastSuccessAt`, `ConsecutiveFailures`, `LastError` (testo tecnico, mai dati personali, max 1.000), `RequestedKind` (giro chiesto dalla pagina di stato, eseguito dal Worker entro un minuto), `StaleNotifiedAt`, `Version` |
| `IntegrationRuns` (esistente) | Registro dei giri, senza una tabella nuova: `Job` = `sync.activecampaign.incremental`, `sync.clickup.full` e così via; `Read`, `Written` (nuovi + aggiornati + rimossi), `Detail` (conteggi per voce e richieste fatte), `Error` (solo tipo e messaggio tecnico). Conservati 90 giorni |
| `SourceUpdatedAt` (nuova, facoltativa) | Su `CrmContacts`, `Opportunities`, `WorkTasks`: data di modifica nel sistema di origine; un elemento con la stessa data non si riscrive |
| `SourceRemovedAt` (nuova, facoltativa) | Su `CrmContacts`, `Opportunities`, `CrmNotes`, `CaseNotes`, `CustomerNotes`, `Cases`, `Spaces`, `ProjectFolders`, `Projects`, `WorkTaskComments`: l'elemento è stato cancellato nel sistema di origine. Nel Hub non si cancella: sparisce dagli elenchi e resta consultabile con la dicitura "eliminato in ActiveCampaign/ClickUp". Le **attività** cancellate in ClickUp vanno invece nel cestino (`WorkTasks.DeletedAt`, REQ-SYN-004) |

**Quali dati sono "di AC" o "di ClickUp"** (sola lettura nel Hub mentre l'allineamento del sistema è attivo, REQ-SYN-005): contatti con
`AcContactId`, opportunità con `AcDealId`, note con `AcNoteId`/`ExternalId` di AC, pratiche con `SourceKey 'ac-deal:…'` (la fase; note e
attività del Hub restano libere), spazi/cartelle/progetti/attività/commenti con `ClickUpId`, disdette con `ClickUpId`. Non serve una
colonna: lo decide l'identificativo di origine più l'impostazione del sistema.

## Punti decisi
- Stato e metodo di pagamento degli ordini: estensione della sincronizzazione nella Piattaforma (D-081).
- Tentativi di addebito: la scheda mostra "Prossimo tentativo il …" (D-081).
