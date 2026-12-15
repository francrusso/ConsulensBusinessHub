using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddActivation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "CaseTypes",
                columns: new[] { "Id", "Code", "IsActive", "Name", "Version" },
                values: new object[] { new Guid("0193a7c0-0000-7000-8000-000000000103"), "Activation", true, "Attivazione cliente", 1 });

            migrationBuilder.InsertData(
                table: "CaseStages",
                columns: new[] { "Id", "CaseTypeId", "IsActive", "IsFinal", "Name", "PlatformStep", "SortOrder", "WaitingOnCustomer" },
                values: new object[,]
                {
                    { new Guid("0193a7c0-0000-7000-8000-000000000221"), new Guid("0193a7c0-0000-7000-8000-000000000103"), true, false, "Affidamento", null, 1, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000222"), new Guid("0193a7c0-0000-7000-8000-000000000103"), true, false, "Cambio commercialista", null, 2, true },
                    { new Guid("0193a7c0-0000-7000-8000-000000000223"), new Guid("0193a7c0-0000-7000-8000-000000000103"), true, false, "Apertura P.IVA", null, 3, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000224"), new Guid("0193a7c0-0000-7000-8000-000000000103"), true, false, "Deleghe", null, 4, true },
                    { new Guid("0193a7c0-0000-7000-8000-000000000225"), new Guid("0193a7c0-0000-7000-8000-000000000103"), true, true, "Operativo", null, 5, false }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000221"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000222"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000223"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000224"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000225"));

            migrationBuilder.DeleteData(
                table: "CaseTypes",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000103"));
        }
    }
}
