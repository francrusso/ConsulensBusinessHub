# SECURITY

> Stato: **Fase 1 APPROVATA (D-084)**. Deriva da D-023, D-024, D-025, D-061, D-062, D-077, D-079, D-082, D-083.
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
