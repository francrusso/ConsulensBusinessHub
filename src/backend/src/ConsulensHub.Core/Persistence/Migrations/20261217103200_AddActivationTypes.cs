using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddActivationTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "CaseTypes",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000103"),
                column: "Name",
                value: "Attivazione forfettario");

            migrationBuilder.InsertData(
                table: "CaseTypes",
                columns: new[] { "Id", "Code", "IsActive", "Name", "Version" },
                values: new object[,]
                {
                    { new Guid("0193a7c0-0000-7000-8000-000000000105"), "ActivationSemplificato", true, "Attivazione semplificato", 1 },
                    { new Guid("0193a7c0-0000-7000-8000-000000000106"), "ActivationOrdinario", true, "Attivazione ordinario", 1 }
                });

            migrationBuilder.InsertData(
                table: "CaseStages",
                columns: new[] { "Id", "CaseTypeId", "IsActive", "IsFinal", "Name", "PlatformStep", "SortOrder", "WaitingOnCustomer" },
                values: new object[,]
                {
                    { new Guid("0193a7c0-0000-7000-8000-000000000241"), new Guid("0193a7c0-0000-7000-8000-000000000105"), true, false, "Affidamento", null, 1, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000242"), new Guid("0193a7c0-0000-7000-8000-000000000105"), true, false, "Cambio commercialista", null, 2, true },
                    { new Guid("0193a7c0-0000-7000-8000-000000000243"), new Guid("0193a7c0-0000-7000-8000-000000000105"), true, false, "Apertura P.IVA", null, 3, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000244"), new Guid("0193a7c0-0000-7000-8000-000000000105"), true, false, "Deleghe", null, 4, true },
                    { new Guid("0193a7c0-0000-7000-8000-000000000245"), new Guid("0193a7c0-0000-7000-8000-000000000105"), true, true, "Operativo", null, 5, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000251"), new Guid("0193a7c0-0000-7000-8000-000000000106"), true, false, "Affidamento", null, 1, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000252"), new Guid("0193a7c0-0000-7000-8000-000000000106"), true, false, "Cambio commercialista", null, 2, true },
                    { new Guid("0193a7c0-0000-7000-8000-000000000253"), new Guid("0193a7c0-0000-7000-8000-000000000106"), true, false, "Apertura P.IVA", null, 3, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000254"), new Guid("0193a7c0-0000-7000-8000-000000000106"), true, false, "Deleghe", null, 4, true },
                    { new Guid("0193a7c0-0000-7000-8000-000000000255"), new Guid("0193a7c0-0000-7000-8000-000000000106"), true, true, "Operativo", null, 5, false }
                });

            // D-162: the activations already in the Hub go to the type of the regime of their sale, at the stage in the same position.
            migrationBuilder.Sql(@"
UPDATE c SET c.CaseTypeId = '0193a7c0-0000-7000-8000-000000000105', c.StageId = ns.Id, c.ServiceName = N'Attivazione semplificato', c.Version = c.Version + 1
FROM Cases c
JOIN CaseStages os ON os.Id = c.StageId
JOIN CaseStages ns ON ns.CaseTypeId = '0193a7c0-0000-7000-8000-000000000105' AND ns.SortOrder = os.SortOrder
JOIN Opportunities o ON o.ActivationCaseId = c.Id
WHERE c.CaseTypeId = '0193a7c0-0000-7000-8000-000000000103' AND o.TaxRegime = N'Semplificato';");
            migrationBuilder.Sql(@"
UPDATE c SET c.CaseTypeId = '0193a7c0-0000-7000-8000-000000000106', c.StageId = ns.Id, c.ServiceName = N'Attivazione ordinario', c.Version = c.Version + 1
FROM Cases c
JOIN CaseStages os ON os.Id = c.StageId
JOIN CaseStages ns ON ns.CaseTypeId = '0193a7c0-0000-7000-8000-000000000106' AND ns.SortOrder = os.SortOrder
JOIN Opportunities o ON o.ActivationCaseId = c.Id
WHERE c.CaseTypeId = '0193a7c0-0000-7000-8000-000000000103' AND o.TaxRegime = N'Ordinario';");
            migrationBuilder.Sql(@"UPDATE Cases SET ServiceName = N'Attivazione forfettario', Version = Version + 1
WHERE CaseTypeId = '0193a7c0-0000-7000-8000-000000000103' AND ServiceName = N'Attivazione cliente';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to the single type: the activations of the two new types return to it first.
            migrationBuilder.Sql(@"
UPDATE c SET c.CaseTypeId = '0193a7c0-0000-7000-8000-000000000103', c.StageId = ns.Id, c.Version = c.Version + 1
FROM Cases c
JOIN CaseStages os ON os.Id = c.StageId
JOIN CaseStages ns ON ns.CaseTypeId = '0193a7c0-0000-7000-8000-000000000103' AND ns.SortOrder = os.SortOrder
WHERE c.CaseTypeId = '0193a7c0-0000-7000-8000-000000000105';");
            migrationBuilder.Sql(@"
UPDATE c SET c.CaseTypeId = '0193a7c0-0000-7000-8000-000000000103', c.StageId = ns.Id, c.Version = c.Version + 1
FROM Cases c
JOIN CaseStages os ON os.Id = c.StageId
JOIN CaseStages ns ON ns.CaseTypeId = '0193a7c0-0000-7000-8000-000000000103' AND ns.SortOrder = os.SortOrder
WHERE c.CaseTypeId = '0193a7c0-0000-7000-8000-000000000106';");
            migrationBuilder.Sql(@"UPDATE Cases SET ServiceName = N'Attivazione cliente' WHERE CaseTypeId = '0193a7c0-0000-7000-8000-000000000103' AND ServiceName LIKE N'Attivazione %';");

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000241"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000242"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000243"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000244"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000245"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000251"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000252"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000253"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000254"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000255"));

            migrationBuilder.DeleteData(
                table: "CaseTypes",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000105"));

            migrationBuilder.DeleteData(
                table: "CaseTypes",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000106"));

            migrationBuilder.UpdateData(
                table: "CaseTypes",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000103"),
                column: "Name",
                value: "Attivazione cliente");
        }
    }
}
