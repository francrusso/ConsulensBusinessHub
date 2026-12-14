# Migration Plan

> **D-109 (2026-12-14):** lo storico Tidio non si importa nel Hub; l'utente crea una pagina apposita da cui leggerlo. Le parti di questo piano sull'import restano come riferimento.

> Stato: IN COMPILAZIONE.

## Tidio → Customer Care del Hub

| Elemento | Regola | Rif. |
|---|---|---|
| Storico conversazioni e ticket | **Tutto** lo storico, importato una tantum | D-042 |
| Collegamento ai clienti | Match per email con `Utenti` della Piattaforma; i non riconosciuti diventano contatti/lead | D-042 |
| Note interne, tag, assegnatario | Importati se esposti dall'API/export Tidio | D-039 |
| Risposte predefinite | Ricreate/importate | D-039 |
| Email `assistenza@` | Periodo di doppia ricezione (Tidio + Hub), poi rimozione dell'inoltro | D-031 |
| Widget Piattaforma | Sostituzione dello script Tidio in `_Layout.cshtml` con il widget del Hub, attivo solo con `Modules:Support:Enabled` | D-040 |
| Widget sito pubblico | Sostituzione su WordPress | D-031 |

Prerequisito (D-028): la prova del 2026-12-03 ha confermato che con Growth l'API non è accessibile (HTTP 403). Procedura:
1. Prima del passaggio, attivare **Tidio Plus per un mese** e generare le credenziali OpenAPI.
2. Import idempotente di contatti, conversazioni (`/contacts/{id}/messages`) e ticket (`/tickets/{id}`), rispettando il limite di 60 chiamate/minuto; rapporto importati/scartati.
3. Verifica a campione, periodo di doppia ricezione, poi disdetta di Tidio.
Rollback: fino alla dismissione definitiva Tidio resta attivo e ripristinabile riattivando script e inoltro.
