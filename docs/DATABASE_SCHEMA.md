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
| `CaseNotes` | Id, CaseId, AuthorStaffUserId, Body (testo semplice, max 10.000), Source (`Hub`, `ActiveCampaign`), CreatedAt, EditedAt, DeletedAt, Version | come le note del cliente (B.3); le note delle offerte AC importate con `Source = ActiveCampaign` |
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

---

## Punti decisi
- Stato e metodo di pagamento degli ordini: estensione della sincronizzazione nella Piattaforma (D-081).
- Tentativi di addebito: la scheda mostra "Prossimo tentativo il …" (D-081).
