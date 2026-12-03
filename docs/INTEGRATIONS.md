# INTEGRATIONS

> Stato: DA COMPILARE durante l'analisi.

Integrazioni: Gestionale, Piattaforma, WooCommerce, Google Workspace, ActiveCampaign, Tidio, ClickUp, ESP.

## Google Workspace — login del personale (D-023)

- OpenID Connect (flusso *authorization code* con PKCE) su `https://accounts.google.com`, scope `openid email profile`.
- Client OAuth di tipo "Web application", pubblico **Interno**; redirect URI `/signin-google` per ogni ambiente.
- Nessun token Google conservato: il Hub usa solo l'identità (sub, email, hd) e crea la propria sessione.
- Configurazione e procedura: `DEVELOPMENT.md` § "Accesso con Google Workspace".

## Piattaforma Consulens (D-079)

- **Lettura:** viste SQL in sola lettura nel DB `Consulens`, schema dedicato (proposta: `hub`), utente SQL dedicato al Hub con solo `SELECT` sulle viste.
- **Viste iniziali (Fase 1, da progettare sul codice):** `hub.Customers` (anagrafica, stato), `hub.CustomerTaxProfiles` (regime, forma giuridica, ATECO, inizio attività, cassa, deleghe), `hub.CustomerAdvisors` (commercialista assegnato, da `AssegnazioniConsulente`), `hub.Subscriptions`, `hub.Orders` (dalle copie WooCommerce).
- **Scrittura:** API della Piattaforma, autenticate e idempotenti: cambio commercialista (D-016), composizione micro team (D-022, via outbox con riconciliazione).
- **Contratto:** ogni vista e API documentata (colonne, tipi, significato, versione); un cambio di schema aggiorna la vista senza cambiare il contratto.

## Meta Lead Ads (Facebook / Instagram)

- As-is: lead raccolti con il modulo interno di Meta (D-050).
- To-be (PROPOSTA AI): webhook `leadgen` della Pagina Facebook + lettura del lead via Graph API; creazione/aggiornamento contatto nel Hub con fonte = campagna, gruppo di inserzioni, modulo; idempotenza sull'ID lead Meta; consensi privacy del modulo salvati con il contatto.
- Richiede: app Meta con autorizzazione `leads_retrieval` sulla Pagina aziendale (verifica dell'app da parte di Meta).
