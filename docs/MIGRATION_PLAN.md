# Migration Plan

> **D-112 (2026-12-15):** lo storico Tidio si importa nel Hub come conversazioni (revoca D-109): **chat dai CSV** esportati dall'interfaccia (script Playwright), **ticket dalla casella `assistenza@`** con la Gmail API. Niente piano Plus.

> Stato: IN COMPILAZIONE.

## Tidio → Customer Care del Hub

| Elemento | Regola | Rif. |
|---|---|---|
| Storico conversazioni e ticket | **Tutto** lo storico, importato una tantum come conversazioni `Source = Tidio`, già chiuse, escluse da coda, SLA e statistiche | D-042, D-112 |
| Collegamento ai clienti | Match per email con `Utenti` della Piattaforma; i non riconosciuti diventano contatti/lead | D-042 |
| Note interne, tag, assegnatario | **Non importati**: assenti da CSV e Gmail | D-039, D-112 |
| Risposte predefinite | Ricreate/importate | D-039 |
| Email `assistenza@` | Periodo di doppia ricezione (Tidio + Hub), poi rimozione dell'inoltro | D-031 |
| Widget Piattaforma | Sostituzione dello script Tidio in `_Layout.cshtml` con il widget del Hub, attivo solo con `Modules:Support:Enabled` | D-040 |
| Widget sito pubblico | Sostituzione su WordPress | D-031 |

Procedura (D-112):
1. Verificare i Termini di Tidio sull'automazione dell'interfaccia.
2. Esportazione delle chat con `tools/tidio_export.py` (lanciato dall'utente con il proprio account, con pause tra i clic) in una cartella **fuori dal repository**. La prima volta `--calibrate`: si clicca una conversazione dell'elenco e il pulsante ⋮ della conversazione, lo script salva come trovarli (in `~/.consulens/tidio-selectors.json`, da rifare se Tidio cambia la pagina). Poi `--check`, una prova con `--limit 5` e l'esportazione completa. Si esporta l'elenco aperto nel pannello: va lanciato per ogni elenco (es. "Conversazioni live › Risolte", "Le mie aperte", "Non assegnate"). La voce del menu riconosciuta è "Esporta la trascrizione in .CSV" (o "Export transcript to .CSV").
3. Copia dei CSV sul server, in una cartella leggibile dal Worker, e import con il Worker (stessa configurazione del servizio):
   ```
   ConsulensHub.Worker tidio-import chats D:\ConsulensHub\tidio-csv --dry-run
   ConsulensHub.Worker tidio-import chats D:\ConsulensHub\tidio-csv
   ConsulensHub.Worker tidio-import email assistenza@consulens.online --before 2027-01-15 --dry-run
   ConsulensHub.Worker tidio-import email assistenza@consulens.online --before 2027-01-15
   ```
   La prova (`--dry-run`) non scrive nulla e mostra il rapporto: operatori non riconosciuti, mittenti dei CSV che non sono né email né operatori (Flow da aggiungere a `Modules:Support:TidioImport:AutomaticSenders`), domini delle email con il ruolo assegnato (se le risposte di Tidio partivano da un dominio diverso dalla casella, aggiungerlo ad `AgentEmailDomains`). Correggere la configurazione **prima** dell'import reale: una conversazione già importata non viene più aggiornata. `--before` è il giorno del passaggio al Hub (ora italiana); la casella deve essere già collegata e autorizzata nel Hub.
   ExternalId: `chat:<visitorID>:<inizio della sessione, UTC>` per le chat, `gmail:<id della discussione>` per i ticket.
4. Verifica a campione, passaggio a widget e caselle del Hub (periodo di doppia ricezione), **secondo giro** di esportazione e import per le chat arrivate nel frattempo (al posto di Zapier, D-112), poi disdetta di Tidio. Infine cancellare i CSV dal computer e dal server.
Rollback: fino alla dismissione definitiva Tidio resta attivo e ripristinabile riattivando script e inoltro.

### Formato del CSV di una chat Tidio (esempio reale esaminato il 2026-12-15)
- Un file per **visitatore**: nome `visitorID=<id>.csv`; lo stesso `<id>` compare nei link degli allegati (`.../conversation/<id>/...`). Può contenere più sessioni di chat dello stesso visitatore.
- Colonne `time,sender,content`; CSV standard con virgolette e testo su più righe.
- `time`: `gg/mm/aa, hh:mm`, **senza secondi né fuso orario** (va assunto il fuso di chi esporta, Europe/Rome); messaggi nello stesso minuto ordinati solo dalla posizione nel file.
- `sender`: l'**email del visitatore** per i suoi messaggi (utile per il collegamento al cliente); per gli operatori `"<Nome> | Consulens"` **oppure solo il nome** (`Giuliana`, `Adriana Corcione`: verificato su 6 esportazioni reali il 2026-12-15); il nome di un Flow o una riga di sistema per i messaggi automatici (es. "Gestisci le conversazioni perse", `Conversazione contrassegnata come "Risolta"`). L'importatore considera operatore ogni mittente che non è un'email né un messaggio automatico configurato (`AutomaticSenders`, anche con `*` finale per "inizia con").
- Nome del file = identificativo nell'indirizzo della conversazione nel pannello (`.../conversations/solved/<id>`): lo script salta le conversazioni già esportate.
- `content`: testo con entità HTML (`&gt;`) e link in formato Markdown; gli **allegati sono solo un link** a `tidio-files-prod.s3...amazonaws.com` e vanno scaricati (e passati all'antivirus, D-111) finché Tidio è attivo.
- Assenti: stato, assegnatario, note interne, canale (Piattaforma o sito), identificativo del visitatore senza email (da verificare su una chat di un visitatore che non ha lasciato l'email).
