# Dipendenze e licenze

> Regola (CLAUDE.md): solo librerie mature con licenza compatibile; ogni dipendenza è annotata qui con la licenza verificata.
> Verifica: campo `license` del pacchetto installato (npm) e pagina NuGet. Aggiornare questo file a ogni dipendenza aggiunta.
> Ultima verifica: 2026-12-09.

## Backend (.NET 10 LTS)

| Pacchetto | Versione | Licenza | Uso |
|---|---|---|---|
| .NET SDK / ASP.NET Core | 10.0 | MIT | Piattaforma applicativa |
| Microsoft.EntityFrameworkCore.SqlServer | 10.0.15 | MIT | Accesso a SQL Server |
| Microsoft.EntityFrameworkCore.Design | 10.0.15 | MIT | Migrazioni (solo sviluppo) |
| Microsoft.Extensions.Hosting.WindowsServices | 10.0.15 | MIT | Worker come servizio Windows |
| Microsoft.AspNetCore.Authentication.OpenIdConnect | 10.0.15 | MIT | Login con Google Workspace |
| Microsoft.Extensions.Options.ConfigurationExtensions | 10.0.15 | MIT | Lettura della configurazione |
| Elsa.Workflows.Runtime, Elsa.Workflows.Management, Elsa.Scheduling, Elsa.Persistence.EFCore.SqlServer | 3.11.3 | MIT | Motore delle automazioni, solo nel Worker (D-070, D-132). Escluso il pacchetto "Elsa" completo, che porta con sé API web (FastEndpoints, Swagger) non necessarie |
| Microsoft.Bcl.Cryptography | 10.0.16 | MIT | Solo per forzare la versione corretta (avviso GHSA-jhxf-6qff-p2jg, CVE-2026-128145): arriva da IdentityModel del login Google |
| MimeKit.Core | 5.1.0 | MIT | Lettura e composizione delle email dei ticket (D-113) |
| Microsoft.AspNetCore.DataProtection.Extensions | 10.0.15 | MIT | Chiavi condivise da API e Worker per cifrare i token delle caselle (D-113) |
| dotnet-ef (strumento) | 10.0.15 | MIT | Migrazioni (solo sviluppo) |
| xunit, xunit.runner.visualstudio | 2.9.3, 3.1.4 | Apache-2.0 | Test |
| Microsoft.NET.Test.Sdk | 17.14.1 | MIT | Test |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.15 | MIT | Test di integrazione dell'API |
| Microsoft.EntityFrameworkCore.InMemory | 10.0.15 | MIT | Database in memoria per i test |
| Microsoft.EntityFrameworkCore.Sqlite | 10.0.15 | MIT | Solo nei test: database relazionale in memoria per provare le transazioni (strategia dei tentativi) |
| Microsoft.Extensions.TimeProvider.Testing | 10.0.0 | MIT | Orologio controllabile nei test |
| coverlet.collector | 6.0.4 | MIT | Copertura dei test |

I pacchetti Microsoft sono fissati alla serie **10.0.x** (le versioni 11.x sono per .NET 11).

## Frontend

| Pacchetto | Versione | Licenza | Uso |
|---|---|---|---|
| react, react-dom | 19.3.1 | MIT | Interfaccia |
| @tanstack/react-query | 5.108.4 | MIT | Dati dal server, cache |
| @tanstack/react-table | 9.3.1 | MIT | Tabelle |
| radix-ui | 1.8.1 | MIT | Componenti accessibili (base di shadcn/ui) |
| @xyflow/react (React Flow) | 13.1.0 | MIT | Editor visuale delle automazioni (D-070) |
| @svar-ui/react-gantt (SVAR React Gantt) | 2.8.5 | MIT | Vista Gantt dei progetti (REQ-PRJ-202). Porta con sé i pacchetti `@svar-ui/*` (lib-dom, lib-react, lib-state, grid-store, gantt-store, react-core, react-grid, react-editor, gantt-data-provider, react-comments), tutti MIT, e date-fns 3.6.0 (MIT). Installato da npm, nessun CDN |
| shadcn | 4.24.0 | MIT | Componenti shadcn/ui (stile `radix-nova`) e loro CSS |
| class-variance-authority | 0.7.1 | Apache-2.0 | Varianti dei componenti |
| cn | 0.5.2 | MIT | Unione delle classi Tailwind (progetto shadcn-ui) |
| tw-animate-css | 1.4.0 | MIT | Animazioni dei componenti |
| @remixicon/react | 4.9.0 | Apache-2.0 (componenti) · icone Remix Icon License 1.0 | Icone (D-087, vedi nota) |
| react-router | 8.5.3 | MIT | Navigazione tra le pagine (D-088) |
| sonner | 2.0.8 | MIT | Messaggi di conferma ed errore (componente shadcn/ui) |
| @microsoft/signalr | 11.0.0 | MIT | Tempo reale di assistenza e widget (client di SignalR, D-060) |
| @fontsource/poppins | 5.3.0 | OFL-1.1 (font) | Font Poppins, solo caratteri latini |
| tailwindcss, @tailwindcss/vite | 4.3.5 | MIT | Stili (sviluppo) |
| vite, @vitejs/plugin-react | 8.4.1, 6.3.1 | MIT | Build (sviluppo) |
| typescript | 7.0.2 | Apache-2.0 | Linguaggio (sviluppo) |
| oxlint | 1.96.0 | MIT | Controllo del codice (sviluppo) |
| @types/* | — | MIT | Tipi (sviluppo) |

## Strumenti (fuori dall'applicazione)

| Pacchetto | Versione | Licenza | Uso |
|---|---|---|---|
| playwright (Python) | ultima 1.x | Apache-2.0 | `tools/tidio_export.py`: esportazione una tantum dei CSV delle chat Tidio (D-112); installato solo sul computer di chi esporta |

## Note
- **Icone** (D-087): Remix Icon, come il design system Consulens. Il pacchetto React è Apache-2.0, le icone sono sotto "Remix Icon License 1.0" (dal 2026): uso libero nelle applicazioni, vietato rivenderle come pacchetto di icone o usarle come logo. Lucide (installata di serie da shadcn/ui) è stata rimossa.
- **Quasimoda** (titoli): la Piattaforma la ospita in locale; licenza per il Hub da verificare (UI_UX_GUIDELINES). Fino ad allora i titoli usano Poppins.
- Strumenti usati solo una volta per generare file (`create-vite`, CLI `shadcn init`) non sono dipendenze dell'applicazione.
