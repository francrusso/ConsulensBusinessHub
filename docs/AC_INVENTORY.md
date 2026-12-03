# Inventario ActiveCampaign (as-is)

> Letto in **sola lettura** via API il 2026-12-03 (autorizzazione dell'utente). Solo dati strutturali: nessun dato di clienti. I nomi di persona nei titoli sono sostituiti da `[persona]`.

## Numeri

| Voce | Valore |
|---|---|
| Contatti | 28723 |
| Utenti AC | 18 |
| Tag | 244 |
| Campi contatto | 113 |
| Campi offerta | 13 |
| Liste | 31 |
| Form | 6 |
| Pipeline | 28 |
| Automazioni | 182 (attive 125, inattive 47, bozze 10) |

## Pipeline

| Pipeline | Fasi (offerte aperte) | Vinte | Perse |
|---|---|---|---|
| Credito di Imposta "Investimenti Mezzogiorno" | Lead da contattare (117) → Consulenza programmata (110) → LINK INVIATO (23) → Consulenza di vendita (99) → Inviato Conferimento incarico e Lettera di mandato con rappresentanza (31) → Prospect presentato da Intermediario (1) → Prospect [door-to-door] (0) → Proposta inviata (0) → Firma Conferimento incarico e Lettera di mandato con rappresentanza (8) → Libro Cespiti ricevuto (3) → Richiesta inviata all'AdE (0) → Credito di imposta ottenuto / Fattura emessa (3) | 6 | 6177 |
| Intermediari Credito di Imposta "Investimenti Mezzogiorno" | Da contattare (27) → In contatto (101) → Inviato Contratto di Procacciamento (45) → Firma Contratto di Procacciamento (12) → Anagrafiche compilate (3) | 0 | 130 |
| Risparmio Fiscale | Lead da contattare (125) → LINK INVIATO (41) → Consulenza programmata (32) → In contatto (4) → Follow Up (2) | 1 | 275 |
| Credito di Imposta "Industria 4.0" | Da contattare (0) → Consulenza programmata (0) → In contatto (1) → Inviato Conferimento Incarico e Lettera di mandato con rappresentanza (0) → Follow Up (0) | 0 | 1 |
| Pipeline CIM Crediciò | Lead da contattare (0) → Consulenza programmata (0) → Consulenza di vendita (0) → Prospect presentato da Intermediario (0) → Inviato Conferimento incarico e Lettera di mandato con rappresentanza (0) → Firma Conferimento incarico e Lettera di mandato con rappresentanza (0) → Libro Cespiti ricevuto (0) → Proposta inviata (0) → Richiesta inviata all'AdE (0) → Credito di imposta ottenuto / Fattura emessa (0) | 0 | 313 |
| Pipeline CIM MIB | Lead da contattare (0) → NO SHOW (0) → Consulenza programmata (0) → Consulenza di vendita (0) → Prospect presentato da Intermediario (0) → Inviato Conferimento incarico e Lettera di mandato con rappresentanza (0) → Prospect [door-to-door] (0) → Firma Conferimento incarico e Lettera di mandato con rappresentanza (0) → Libro Cespiti ricevuto (0) → Proposta inviata (0) → Richiesta inviata all'AdE (0) → Credito di imposta ottenuto / Fattura emessa (0) | 0 | 353 |
| REGIME FORFETTARIO | LEAD DA CONTATTARE (126) → IN CONTATTO (208) → € ABBONAMENTO ACQUISTATO (10) → AFFIDAMENTO (7) → ➔ CAMBIO COMMERCIALISTA IN CORSO (26) → ✔ CAMBIO COMMERCIALISTA EFFETTUATO (620) → ➔ APERTURA PARTITA IVA IN CORSO (22) → ➔ PARTITA IVA APERTA [DELEGHE] (33) → ✔ PARTITA IVA [OPERATIVA] (569) | 2 | 18822 |
| Report Risparmio Fiscale | REPORT RICHIESTO (39) → REPORT RICEVUTO (6) → LINK INVIATO (8) → CONSULENZA ACQUISTATA (0) | 0 | 32 |
| REGIME SEMPLIFICATO | LEAD DA CONTATTARE (1) → IN CONTATTO (18) → ABBONAMENTO ACQUISTATO (7) → ➔ CAMBIO COMMERCIALISTA IN CORSO (0) → ✔ CAMBIO COMMERCIALISTA EFFETTUATO (35) → ➔ APERTURA PARTITA IVA IN CORSO (1) → ➔ PARTITA IVA APERTA [DELEGHE] (0) → ✔ PARTITA IVA [OPERATIVA] (10) | 0 | 185 |
| CAMPAGNA CROWDFUNDING OPSTART | Da contattare (3) → In contatto (0) → Follow Up (0) | 0 | 0 |
| FORFETTARIO | [persona] | ➔ CAMBIO COMMERCIALISTA IN CORSO (0) → ✔ CAMBIO COMMERCIALISTA EFFETTUATO (0) → ➔ APERTURA PARTITA IVA IN CORSO (0) → ➔ PARTITA IVA APERTA [DELEGHE] (0) → ✔ PARTITA IVA [OPERATIVA] (0) | 0 | 2 |
| FORFETTARIO | [persona] | ➔ CAMBIO COMMERCIALISTA IN CORSO (0) → ✔ CAMBIO COMMERCIALISTA EFFETTUATO (0) → ➔ APERTURA PARTITA IVA IN CORSO (0) → ➔ PARTITA IVA APERTA [DELEGHE] (0) → ✔ PARTITA IVA [OPERATIVA] (0) | 0 | 1 |
| REGIME ORDINARIO | In contatto (8) → Follow Up (1) → ABBONAMENTO ACQUISTATO (0) → ➔ CAMBIO COMMERCIALISTA IN CORSO (1) → ✔ CAMBIO COMMERCIALISTA EFFETTUATO (2) → ➔ APERTURA PARTITA IVA IN CORSO (0) → ➔ PARTITA IVA APERTA [DELEGHE] (0) → ✔ PARTITA IVA [OPERATIVA] (1) | 0 | 88 |
| FORFETTARIO | [persona] | ➔ CAMBIO COMMERCIALISTA IN CORSO (0) → ✔ CAMBIO COMMERCIALISTA EFFETTUATO (0) → ➔ APERTURA PARTITA IVA IN CORSO (0) → ➔ PARTITA IVA APERTA [DELEGHE] (0) → ✔ PARTITA IVA [OPERATIVA] (0) | 0 | 1 |
| FORFETTARIO TEST IT | ➔ CAMBIO COMMERCIALISTA IN CORSO (0) → ✔ CAMBIO COMMERCIALISTA EFFETTUATO (0) → ➔ APERTURA PARTITA IVA IN CORSO (0) → ➔ PARTITA IVA APERTA [DELEGHE] (0) → ✔ PARTITA IVA [OPERATIVA] (0) | 0 | 0 |
| FORFETTARIO TEST IT (2) | ➔ CAMBIO COMMERCIALISTA IN CORSO (1) → ✔ CAMBIO COMMERCIALISTA EFFETTUATO (0) → ➔ APERTURA PARTITA IVA IN CORSO (0) → ➔ PARTITA IVA APERTA [DELEGHE] (0) → ✔ PARTITA IVA [OPERATIVA] (0) | 0 | 0 |
| INFLUENCER | PRIMA EMAIL (24) → CALL FATTA (0) → CONTRATTO INVIATO (0) → CONTRATTO FIRMATO (0) → INIZO COLLABORAZIONE (2) | 0 | 1 |
| AFFILIATI OFFLINE | IN CONTATTO (9) → CONTRATTO INVIATO (0) → CONTRATTO FIRMATO (1) → INIZO COLLABORAZIONE (0) | 0 | 80 |
| ORDINI PROFESSIONALI / ASSOCIAZIONI | PRIMA EMAIL (5) → CALL FATTA (0) → CONTRATTO INVIATO (0) → CONTRATTO FIRMATO (0) → INIZO COLLABORAZIONE (0) | 0 | 0 |
| PARTNER | IN CONTATTO (0) → CONTRATTO INVIATO (0) → CONTRATTO FIRMATO (0) → INIZO COLLABORAZIONE (0) | 0 | 0 |
| SERVIZI PLUS | PRESA IN CARICO (25) → IN LAVORAZIONE (13) → EVASA (17) | 481 | 22 |
| AFFILIATI ONLINE | IN CONTATTO (10) → CONTRATTO INVIATO (0) → CONTRATTO FIRMATO (0) → INIZO COLLABORAZIONE (0) | 0 | 1 |
| DICHIARAZIONE DEI REDDITI 2026 (redditi 2025) | QUESTIONARIO FIRMATO (0) → DELEGA FIRMATA (3) → PRECOMPILATA RICHIESTA (0) → PRECOMPILATA SCARICATA (0) → DICHIARAZIONE IN LAVORAZIONE (2) → DICHIARAZIONE EVASA (882) | 3 | 6 |
| DICHIARAZIONE DEI REDDITI 2026 (redditi 2025) (Copia) | QUESTIONARIO FIRMATO (0) → DELEGA FIRMATA (0) → PRECOMPILATA RICHIESTA (0) → PRECOMPILATA SCARICATA (0) → DICHIARAZIONE IN LAVORAZIONE (0) → DICHIARAZIONE EVASA (0) | 0 | 0 |
| PLUGIN WOOCOMMERCE | PROVA 14GG (0) → PLUGIN ACQUISTATO (0) | 0 | 0 |
| AGENZIE PARTNER PLUGIN | DA CONTATTARE (0) → CONTRATTO FIRMATO (0) → AGENZIA ATTIVA (0) | 0 | 0 |
| TEAM [persona] [SERVIZI PLUS] | PRESA IN CARICO (4) → IN LAVORAZIONE (3) → EVASA (7) | 19 | 0 |
| REVOLUT | PROVA ATTIVATA (0) → PROVA IN CORSO (0) → PROVA SCADUTA (0) | 0 | 0 |

## Campi personalizzati delle offerte

Data di chiusura prevista, Consulente fiscale, Consulente Commerciale, SCADENZA OFFERTA, Data acquisto rinnovo, Fatturazione, Contabilità, Prossimo Rinnovo, Primo acquisto, Piano, Messaggio form convenzione, INIZIO PROVA, FINE PROVA

## Campi contatto

A quale argomento sei più interessat*?, Abbonamento, Ad ID, Ad Name, Adset ID, Adset Name, Anno bilancio, Apertura Partita IVA / Cambio Commercialista, Ateco, Attività da Partita IVA è uguale a quella da lavoratore dipendente, Attività svolta, Azienda / Professionista o Persona Fisica, Balance, CAP, CIM, Campaign ID, Campaign Name, Celluare, Città, Codice Fiscale, Cognome, Collaboratore di riferimento, Consulente, Consulente Commerciale, Contratto Partner Procacciatori, Contributi, Contributi art comm 2025/1, Coupon Lead, Created, Currency, Data, Data Acquisto Forfettario Mensile, Data Fine Prova, Data Rinnovo Forfettario, Data e Ora Fine Evento, Data e Ora Inizio Evento, Data rilascio, Data scadenza, Durante la demo gratuita cosa ti piacerebbe vedere?, Durata Evento, EBITDA, EBT, Email, Email Intermediario, Evento, Evento assegnato a, Facebook Lead ID, Fascia Oraria Lead Chat, Fatture inviate all'Estero e/o UE, Fatture ricevute dall'Estero, Form ID, Forma giuridica, Hai la Partita IVA?, ID Facebook, ID PayPal, ID Stripe, Imposte, In quale Regime Fiscale vorresti operare?, Indirizzo, Indirizzo PEC o Codice Destinatario, Intermediario, Invio, Invio di comunicazioni su prodotti Soul Digital Srl e piattaforma Consulens, Invio di comunicazioni su prodotti di Terzi, Invio pratica a carico dell'intermediario (solo se commercialista), Invoice_prefix, Legale Rappresentante, Mail Consulente Commerciale, Messaggio Form Chat, Messaggio Form Pagina Contatti, Messaggio form convenzione, Messaggio utente, Newsletter: privacy e trattamento dei dati, Nome, Nome e Cognome, Nota offerta, Note Call Center, Numero documento, Ore da lavoratore dipendente, Paese, Partita IVA, Personalizzazione delle offerte, Pipeline Forfettario, Primo acquisto abbonamento, Privacy, Newsletter e Trattamento dei dati per offerte personalizzate, profilazione marketing, Provincia, Qual è la difficoltà principale che incontro (o pensi di incontrare) nella gestione della tua attività?, Qual è la tua situazione attuale?, Quanti crediti inesigibili hai nel bilancio?, Ragione Sociale, Reddito da lavoratore dipendente, Regione, Relazione, Ricavi, Risparmio fiscale max, Risparmio fiscale min, Risultato netto, SCADENZA OFFERTA, Servizio Richiesto, Settore, Stanza virtuale, Termini e Condizioni, Tipo documento, Totale bilancio, ULTIMO SERVIZIO PLUS, default_source, delinquent, description, first_name, last_name, livemode, phone, tax_exempt

## Liste

Lista contatti master, Customers, Lista Investimenti Mezzogiorno, Recensione Lead Consulenza Credito di Imposta Mezzogiorno, Lista Prova, Newsletter - Consuletter, Lista CIM Crediciò, Lista CIM MIB, Community Facebook, Customers | Forfettario, Investitori Opstart, Customers | Semplificato, Customers | Ordinario, LISTA TEST, INFLUENCER, ORDINI PROFESSIONALI, PARTNER, RESELLER, Deleghe scadute al 3 dicembre 2025, Clienti Sistema TS 2025, ART COM FORF 0%, ART COM 0% 35% 50%, 2025_14.04.26_DIC, 2025_15.04.26_DIC, 2025_17.04.26_DIC, 2025_20.04.26_DIC, 2024-2023_23.04.26_DIC, 2024-2023_22.05.26_DIC, 2025_22.05.26_DIC, Demo Plugin WooCommerce, PLUGIN E-COMMERCE | Woocommerce

## Form

Iscrizione Community Facebook, Iscrizione Contenuti Gratuiti, Iscrizione Newsletter - Consuletter, Iscrizione Newsletter - Ebook Risparmio Fiscale, Iscrizione Webinar, Modulo chat conversazioni

## Automazioni attive (per numero di ingressi totali)

| Ingressi | Ultima modifica | Nome |
|---|---|---|
| 15720 | 2025-03-31 | ASSEGNAZIONE CONSULENTE COMMERCIALE (CAMPO PERS. OFFERTA) |
| 14743 | 2026-11-27 | Iscrizione FORM FACEBOOK |
| 9582 | 2023-01-09 | Iscrizione Newsletter DoubleOptin POST ISCRIZIONE WEBINAR / FORM SITO |
| 7559 | 2024-03-20 | FUNNEL EVENT FACEBOOK CONVERSION | "LEAD DA CONTATTARE" > "IN CONTATTO" |
| 6761 | 2025-10-14 | NOTIFICA NUOVO ACQUISTO |
| 6573 | 2023-01-03 | Scarica Guida Credito di imposta Mezzogiorno 2023 (FORM FB) |
| 6246 | 2022-10-07 | Iscrizione Newsletter DoubleOptin POST ACQUISTO |
| 2876 | 2025-03-24 | SOLLECITO LETTERA INCARICO OTP |
| 2635 | 2023-10-18 | Consulenza Lead Sito (Home / Prezzi) |
| 2285 | 2026-11-25 | GESTIONE SERVIZI PLUS |
| 2159 | 2024-10-11 | ACQUISTO FORFETTARIO ANNUALE |
| 1894 | 2022-12-21 | Funnel Consulenza CIM Prenotata |
| 1874 | 2025-10-17 | RINNOVI ABBONAMENTI SEMPLIFICATO |
| 1872 | 2025-10-17 | RINNOVI ABBONAMENTI ORDINARIO |
| 1779 | 2025-10-01 | RINNOVI ABBONAMENTI FORFETTARIO |
| 1394 | 2023-04-12 | Campagna lead Report Risparmio Fiscale |
| 1264 | 2022-12-02 | Iscrizione FORM Articoli Partita IVA Professioni |
| 1224 | 2023-11-08 | PRENOTAZIONE CALL DELEGHE |
| 1145 | 2025-11-30 | CAMPAGNA EVERGREEN DA OTTOBRE 2025 |
| 1061 | 2025-09-18 | DICHIARAZIONE DEI REDDITI | AGGIUNTA TAG |
| 917 | 2024-01-09 | CONSULENZA APERTURA PARTITA IVA / CAMBIO COMMERCIALISTA |
| 915 | 2025-11-06 | Seguito della campagna 1545 |
| 886 | 2026-03-26 | QUESTIONARIO FIRMATO |
| 883 | 2026-03-26 | ASSEGNAZIONE DICHIARAZIONE 2026 |
| 876 | 2024-12-18 | ➔ CAMBIO COMMERCIALISTA IN CORSO | FORFETTARIO |
| 829 | 2026-03-26 | DELEGA FIRMATA |
| 797 | 2025-04-18 | ✔ CAMBIO COMMERCIALISTA EFFETTUATO | FORFETTARIO |
| 785 | 2024-01-31 | AFFIDAMENTO FORFETTARIO |
| 762 | 2025-03-20 | ➔ PARTITA IVA APERTA [DELEGHE] | FORFETTARIO |
| 759 | 2026-04-03 | DICHIARAZIONE EVASA |
| 757 | 2025-01-03 | ➔ APERTURA PARTITA IVA IN CORSO | FORFETTARIO |
| 738 | 2023-11-09 | PRENOTAZIONE CALL PRE APERTURA PARTITA IVA |
| 687 | 2023-11-24 | LEAD PAGINA CONTATTI SITO |
| 638 | 2026-06-12 | ✔ PARTITA IVA APERTA [OPERATIVA] | FORFETTARIO |
| 619 | 2026-04-03 | DICHIARAZIONE IN LAVORAZIONE |
| 608 | 2025-03-28 | LETTERA INCARICO FIRMATA - TASK |
| 572 | 2026-08-20 | Automazione 158 |
| 556 | 2026-04-13 | AGGIUNTA TAG E CONSULENTE [persona] |
| 435 | 2025-03-28 | LETTERA D'INCARICO FIRMATA - SPOSTAMENTO |
| 393 | 2023-06-16 | Scarica Guida AVVIARE ATTIVITÀ |
| 299 | 2023-04-20 | Campagna Report Risparmio Fiscale (ISCRITTI CIM) |
| 286 | 2022-05-30 | Funnel Call Center Credicio |
| 255 | 2022-05-27 | Funnel Call Center Mezzogiorno |
| 238 | 2022-09-26 | WEBINAR Bonus Sud | Lead da contattare Consulenza Gratuita |
| 231 | 2023-06-14 | Scarica Guida Credito di imposta Mezzogiorno 2023 (ARTICOLO BLOG) |
| 206 | 2026-03-20 | Automazione 148 (copia) |
| 194 | 2022-09-09 | Funnel Consulenza Prenotata (CREDICIO' / MIB) |
| 187 | 2024-05-03 | ACQUISTO FORFETTARIO TRIMESTRALE |
| 179 | 2026-03-26 | PRECOMPILATA RICHIESTA |
| 176 | 2026-04-03 | PRECOMPILATA SCARICATA |
| 143 | 2024-09-23 | tito |
| 136 | 2023-04-05 | Report Risparmio Fiscale |
| 120 | 2024-06-05 | REGIME SEMPLIFICATO |
| 117 | 2026-03-13 | CONSULENZA GRATUITA+ DEMO |
| 116 | 2024-01-12 | CALL INFORMATIVA SU CAMPAGNA CROWDFUNDING (copia) |
| 112 | 2022-10-13 | Webinar Riduzione Imposte SRL REGISTRATO |
| 92 | 2023-12-29 | Forfettario 1° Anno 97€ | Da Firma a Apertura Partita IVA |
| 90 | 2026-06-17 | Iscrizione FORM FACEBOOK RETARGETING GIUGNO 2026 |
| 80 | 2024-01-31 | START PIPELINE | FORFETTARIO | [persona] |
| 71 | 2024-01-29 | START PIPELINE | FORFETTARIO | [persona] |
| 66 | 2022-09-15 | Webinar Bonus Sud REGISTRATO |
| 64 | 2024-12-11 | MODULO FB TENUTA CONTABILE |
| 59 | 2026-07-09 | LEAD ENPAM |
| 52 | 2023-06-30 | Richiesta Consulenza Credito di imposta Mezzogiorno 2023 (ARTICOLO BLOG) |
| 52 | 2024-03-20 | Iscrizione FORM Articolo REGIME FO |
| 48 | 2024-01-31 | ➔ CAMBIO COMMERCIALISTA IN CORSO | FORFETTARIO [persona] |
| 45 | 2023-02-16 | Iscrizione Newsletter DoubleOptin PROVVISORIA (copia) |
| 44 | 2023-11-22 | NUOVO LEAD MESSENGER / INSTAGRAM |
| 40 | 2022-10-05 | Webinar Incentivi Imprese Sud Italia 2022 REGISTRATO |
| 38 | 2022-10-20 | Consulenza Prenotata Risparmio Fiscale |
| 38 | 2024-01-29 | ➔ CAMBIO COMMERCIALISTA IN CORSO | FORFETTARIO [persona] |
| 38 | 2024-01-31 | ✔ CAMBIO COMMERCIALISTA EFFETTUATO | FORFETTARIO [persona] |
| 37 | 2022-09-28 | Webinar Cumulabilità Agevolazioni Beni Strumentali REGISTRATO |
| 35 | 2024-01-29 | ➔ APERTURA PARTITA IVA IN CORSO | FORFETTARIO [persona] |
| 32 | 2024-01-31 | ➔ APERTURA PARTITA IVA IN CORSO | FORFETTARIO [persona] |
| 31 | 2022-09-21 | Webinar Credito d'Imposta 4.0 REGISTRATO |
| 30 | 2024-01-29 | ➔ PARTITA IVA APERTA [DELEGHE] | FORFETTARIO [persona] |
| 28 | 2024-01-31 | ➔ PARTITA IVA APERTA [DELEGHE] | FORFETTARIO [persona] |
| 27 | 2023-01-09 | Automazione per la lettura di "Recupero iscrizione newsletter Iscritti 3-6 gennaio 2023" |
| 27 | 2024-09-23 | ➔ CAMBIO COMMERCIALISTA IN CORSO | SEMPLIFICATO |
| 26 | 2024-01-29 | ✔ PARTITA IVA APERTA [OPERATIVA] | FORFETTARIO [persona] |
| 26 | 2024-01-31 | ✔ PARTITA IVA APERTA [OPERATIVA] | FORFETTARIO [persona] |
| 26 | 2024-09-23 | ✔ CAMBIO COMMERCIALISTA EFFETTUATO | SEMPLIFICATO |
| 24 | 2024-01-29 | ✔ CAMBIO COMMERCIALISTA EFFETTUATO | FORFETTARIO [persona] |
| 19 | 2022-06-14 | Funnel Intermediazione Credito di Imposta Mezzogiorno |
| 17 | 2022-07-08 | Notifiche Pipeline CIM: 1) Da Inviato conf > Firma conf |
| 17 | 2023-11-23 | NUOVO LEAD CHAT SITO |
| 17 | 2024-05-13 | START PIPELINE | FORFETTARIO | [persona] |
| 14 | 2022-10-20 | Consulenza Prenotata Apertura Partita IVA |
| 14 | 2022-11-30 | Webinar Cessione Crediti REGISTRATO |
| 14 | 2024-05-13 | ➔ CAMBIO COMMERCIALISTA IN CORSO | FORFETTARIO [persona] |
| 13 | 2026-07-16 | ACQUISTO FORFETTARIO MENSILE |
| 11 | 2022-10-20 | Webinar Apertura Partita IVA REGISTRATO |
| 11 | 2023-01-10 | Scarica Legge Bilancio 2023 (FORM SITO) |
| 11 | 2023-01-20 | Webinar Da Ditta Individuale a SRL REGISTRATO |
| 10 | 2026-11-03 | ACQUISTO FORFETTARIO ANNUALE DA 2027 |
| 9 | 2024-09-23 | ➔ APERTURA PARTITA IVA IN CORSO | SEMPLIFICATO |
| 9 | 2024-09-23 | ✔ PARTITA IVA APERTA [OPERATIVA] | SEMPLIFICATO |
| 9 | 2026-10-02 | LEAD DA PARTNER |
| 8 | 2022-07-08 | Notifiche Pipeline CIM: 2) Da Firma conf > Libro cespiti ricevuto |
| 8 | 2025-03-21 | TEST SPOKI |
| 7 | 2024-09-23 | ➔ PARTITA IVA APERTA [DELEGHE] | SEMPLIFICATO |
| 6 | 2023-03-28 | Webinar SRL vs SRLS: quale scegliere? REGISTRATO |
| 6 | 2026-04-27 | ASSEGNAZIONE CLIENTE AFFILIATO [persona] |
| 5 | 2023-01-25 | Webinar Risparmio Fiscale 25012023 REGISTRATO |
| 5 | 2024-05-13 | ✔ CAMBIO COMMERCIALISTA EFFETTUATO | FORFETTARIO [persona] |
| 5 | 2024-05-13 | ➔ APERTURA PARTITA IVA IN CORSO | FORFETTARIO [persona] |
| 5 | 2025-04-02 | NO SHOW CALL APERTURA PARTITA IVA |
| 5 | 2026-04-27 | ASSEGNAZIONE LEAD AFFILIATI  A [persona] |
| 4 | 2022-07-11 | Funnel Intermediazione Credito di Imposta Mezzogiorno (R-Data) |
| 4 | 2023-03-23 | Webinar Holding Cassaforte Risparmio Fiscale REGISTRATO |
| 3 | 2022-07-08 | Notifiche Pipeline CIM: 3) Da Libro cespiti ricevuto > Proposta inviata |
| 3 | 2022-07-08 | Notifiche Pipeline CIM: 4) Da Proposta inviata > Richiesta inviata all'AdE |
| 3 | 2022-07-08 | Notifiche Pipeline CIM: 5) Da Richiesta inviata all'AdE > CIM ottenuto |
| 3 | 2024-01-11 | CALL INFORMATIVA SU CAMPAGNA CROWDFUNDING |
| 3 | 2026-04-13 | AGGIUNTA TAG E CONSULENTE [persona] |
| 2 | 2024-03-19 | NOTIFICA CONSULENZA PER [persona] |
| 2 | 2024-05-13 | ✔ PARTITA IVA APERTA [OPERATIVA] | FORFETTARIO [persona] |
| 2 | 2024-05-13 | ➔ PARTITA IVA APERTA [DELEGHE] | FORFETTARIO [persona] |
| 2 | 2026-07-09 | LEAD AICEL |
| 1 | 2022-09-21 | Funnel Consulenza Prenotata Credito d'Imposta 4.0 |
| 1 | 2023-04-06 | Consulenza Prenotata Pianificazione e Risparmio Fiscale |
| 1 | 2026-10-16 | REVOLUT - CREA OFFERTA |
| 0 | 2026-07-16 | RINNOVI MENSILE FORFETTARIO |
| 0 | 2026-10-16 | REVOLUT - REMINDER EMAIL |
