/*
 * Contract views for the Business Hub on the Platform database `Consulens` (D-079, DATABASE_SCHEMA §A).
 * Read-only: the Hub reads these views with a dedicated SQL user that has SELECT on schema `hub` only.
 * Idempotent: safe to run again (CREATE OR ALTER). Run by the DBA on test first, then production.
 *
 * Phase 1, first part: customers, tax profile, delegations, advisors, search.
 * Subscriptions and orders (A.5, A.6) follow after the Platform adds order status and payment method (D-081).
 */

IF SCHEMA_ID(N'hub') IS NULL EXEC(N'CREATE SCHEMA hub AUTHORIZATION dbo');
GO

/* A.1 Customers: only clients (NORM_USER), no credential columns. */
CREATE OR ALTER VIEW hub.Customers AS
SELECT
    u.CodiceUtente      AS CustomerId,
    u.Id_Wordpress      AS WordPressId,
    u.Nome              AS FirstName,
    u.Cognome           AS LastName,
    cs.Denominazione    AS BusinessName,
    u.email             AS Email,
    u.cellulare         AS Phone,
    u.PartitaIva        AS VatNumber,
    u.CodiceFiscale     AS TaxCode,
    CAST(ISNULL(u.accountDisabled, 0) AS bit) AS IsDisabled,
    u.DataAcquisizione  AS AcquiredAt,
    u.LastLogin         AS LastLoginAt
FROM dbo.Utenti AS u
LEFT JOIN dbo.ContabilitaSemplificate AS cs ON cs.CodiceUtente = u.CodiceUtente
WHERE u.Ruolo = N'NORM_USER';
GO

/* A.2 Tax profile. ATECO codes are linked to the customer by CodiceUtente (as the Platform code does). */
CREATE OR ALTER VIEW hub.CustomerTaxProfiles AS
SELECT
    cs.CodiceUtente         AS CustomerId,
    cs.CodiceRegimeFiscale  AS TaxRegimeCode,
    cs.RegimeContabile      AS AccountingRegime,   -- FF forfettario, OR ordinario, SP semplificato
    cs.FormaGiuridica       AS LegalForm,          -- DI, SP, SC, AA
    cs.DataInizioAttivita   AS ActivityStartDate,
    cs.CassaPrevidenziale   AS PensionFund,
    cs.RegimeIVA            AS VatRegime,
    ateco.Code              AS PrimaryAtecoCode,
    ateco.Description       AS PrimaryAtecoDescription
FROM dbo.ContabilitaSemplificate AS cs
JOIN dbo.Utenti AS u ON u.CodiceUtente = cs.CodiceUtente AND u.Ruolo = N'NORM_USER'
OUTER APPLY (
    SELECT TOP (1) a.[Codice Ateco 2007] AS Code, a.Descrizione AS Description
    FROM dbo.CodiciAteco_ContabilitaSemplificata AS a
    WHERE a.ID_ContabilitaSemplificata = cs.CodiceUtente
      AND a.AtecoPrincipale = 1
      AND a.DataDismissioneATECO IS NULL
    ORDER BY a.ID DESC
) AS ateco;
GO

/*
 * A.3 Delegations (NuovaDelega), matched by fiscal code of the person and of the business, case-insensitive.
 * IsActive: same rule as the Platform's StatoIntegrazioniService (today between start and end, status not
 * revoked / expired / cancelled / refused / not active).
 */
CREATE OR ALTER VIEW hub.CustomerDelegations AS
SELECT DISTINCT
    u.CodiceUtente      AS CustomerId,
    d.Id                AS DelegationId,
    d.TipoDelega        AS DelegationType,
    d.Stato             AS Status,
    d.DescrizioneStato  AS StatusDescription,
    d.DataInizioDelega  AS StartDate,
    d.DataFineDelega    AS EndDate,
    CAST(CASE
        WHEN d.DataInizioDelega <= CAST(CAST(GETDATE() AS date) AS datetime2)
         AND d.DataFineDelega   >= CAST(CAST(GETDATE() AS date) AS datetime2)
         AND (d.Stato IS NULL OR (
                  LOWER(d.Stato) NOT LIKE N'%revoc%' AND LOWER(d.Stato) NOT LIKE N'%scad%'
              AND LOWER(d.Stato) NOT LIKE N'%annull%' AND LOWER(d.Stato) NOT LIKE N'%rifiut%'
              AND LOWER(d.Stato) NOT LIKE N'%non attiv%'))
        THEN 1 ELSE 0 END AS bit) AS IsActive
FROM dbo.Utenti AS u
LEFT JOIN dbo.ContabilitaSemplificate AS cs ON cs.CodiceUtente = u.CodiceUtente
CROSS APPLY (VALUES (u.CodiceFiscale), (u.PartitaIva), (cs.PartitaIvaAttiva), (cs.PartitaIva),
                    (cs.CodiceFiscaleAzienda), (cs.CodiceFiscale)) AS c(Cf)
JOIN dbo.NuovaDelega AS d ON UPPER(d.CfDelegante) = UPPER(LTRIM(RTRIM(c.Cf)))
WHERE u.Ruolo = N'NORM_USER'
  AND NULLIF(LTRIM(RTRIM(c.Cf)), N'') IS NOT NULL;
GO

/* A.4 Assigned commercialista and list of commercialisti (CONS_USER). */
CREATE OR ALTER VIEW hub.CustomerAdvisors AS
SELECT a.CodiceUtente AS CustomerId, a.Consulente AS AdvisorId, a.DataAssegnazione AS AssignedAt
FROM dbo.AssegnazioniConsulente AS a
JOIN dbo.Utenti AS u ON u.CodiceUtente = a.CodiceUtente AND u.Ruolo = N'NORM_USER';
GO

CREATE OR ALTER VIEW hub.Advisors AS
SELECT
    u.CodiceUtente AS AdvisorId,
    u.Nome         AS FirstName,
    u.Cognome      AS LastName,
    u.email        AS Email,
    CAST(ISNULL(u.ConsulentePrincipale, 0) AS bit) AS IsMainAdvisor
FROM dbo.Utenti AS u
WHERE u.Ruolo = N'CONS_USER';
GO

/* A.7 Reduced view for the global search index (the Hub reads it every 5 minutes). */
CREATE OR ALTER VIEW hub.CustomerSearch AS
SELECT
    u.CodiceUtente      AS CustomerId,
    u.Nome              AS FirstName,
    u.Cognome           AS LastName,
    cs.Denominazione    AS BusinessName,
    u.email             AS Email,
    u.cellulare         AS Phone,
    u.CodiceFiscale     AS TaxCode,
    u.PartitaIva        AS VatNumber
FROM dbo.Utenti AS u
LEFT JOIN dbo.ContabilitaSemplificate AS cs ON cs.CodiceUtente = u.CodiceUtente
WHERE u.Ruolo = N'NORM_USER';
GO

/*
 * Read-only access for the Hub (SECURITY.md §5). The login/user is created by the DBA, with its password kept
 * outside the repository; then:
 *
 *   CREATE ROLE hub_reader;                       -- once
 *   GRANT SELECT ON SCHEMA::hub TO hub_reader;     -- only the views, never dbo tables
 *   ALTER ROLE hub_reader ADD MEMBER [<utente SQL del Hub>];
 */
IF DATABASE_PRINCIPAL_ID(N'hub_reader') IS NULL EXEC(N'CREATE ROLE hub_reader');
GO
GRANT SELECT ON SCHEMA::hub TO hub_reader;
GO
