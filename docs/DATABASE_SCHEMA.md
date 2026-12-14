# DATABASE_SCHEMA

> Stato: **Fase 1 APPROVATA (D-082)**. Deriva da D-079 (viste + API), D-080 (requisiti Fase 1).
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
La cronologia della scheda è **composta in lettura** (nessuna tabella dedicata): note e contatti (B.3) + ordini e abbonamenti (A.5, A.6) + cambi commercialista (`AuditLog`) + pratiche (Fase 3) + conversazioni (Fase 2). Ordinamento per data, filtri per tipo.

### B.5 Notifiche (D-072)
| Tabella | Colonne principali | Note |
|---|---|---|
| `Notifications` | Id (bigint), RecipientStaffUserId, Kind, Title, Body, LinkUrl, CustomerId, ActorStaffUserId, CreatedAt, ReadAt, EmailSentAt, DedupKey | `DedupKey` unique per non duplicare (es. stesso rinnovo fallito) |
| `NotificationPreferences` | StaffUserId, Kind, InApp, Email | |

Generatori Fase 1: rinnovo fallito (controllo periodico su `hub.Subscriptions`), menzione in nota, errore di sincronizzazione micro team (agli amministratori), cambio commercialista.

### B.6 Ricerca
| Tabella | Colonne principali | Note |
|---|---|---|
| `SearchIndex` | EntityType + EntityId (chiave), Title, Subtitle, SearchText (normalizzato: minuscole, senza accenti, più le sole cifre di telefoni e codici), UpdatedAt | aggiornato dal Worker all'avvio e ogni 5 minuti da A.7 (aggiunte, modifiche, rimozioni). Ricerca per parole contenute (`LIKE`): con circa 2.000 clienti basta; l'indice full-text di SQL Server si aggiunge se i volumi crescono |

### B.7 Audit e registro accessi (D-025, non disattivabili)
| Tabella | Colonne principali | Note |
|---|---|---|
| `AuditLog` | Id (bigint), At, StaffUserId, Action, EntityType, EntityId, BeforeJson, AfterJson, CorrelationId, IpAddress | solo inserimento: l'utente applicativo ha `INSERT`/`SELECT`, **non** `UPDATE`/`DELETE` |
| `AccessLog` | Id (bigint), At, StaffUserId, CustomerId, Section (`Header`, `TaxProfile`, `Export`…), CorrelationId | apertura scheda e dati fiscali (REQ-CLI-009) |

### B.8 Infrastruttura
| Tabella | Note |
|---|---|
| `IntegrationRuns` | esecuzioni di import/sincronizzazioni: inizio, fine, letti, scritti, scartati, errore (ripresa idempotente, D-078) |
| `AppSettings` | impostazioni modificabili dal Super Amministratore (es. `Modules:Support:Enabled` resta in configurazione del deploy) |

---

## Punti decisi
- Stato e metodo di pagamento degli ordini: estensione della sincronizzazione nella Piattaforma (D-081).
- Tentativi di addebito: la scheda mostra "Prossimo tentativo il …" (D-081).
