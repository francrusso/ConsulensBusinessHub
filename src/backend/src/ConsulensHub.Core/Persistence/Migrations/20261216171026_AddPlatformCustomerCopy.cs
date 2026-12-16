using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformCustomerCopy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "platform");

            migrationBuilder.CreateTable(
                name: "Advisors",
                schema: "platform",
                columns: table => new
                {
                    AdvisorId = table.Column<int>(type: "int", nullable: false),
                    FirstName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LastName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    IsMainAdvisor = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Advisors", x => x.AdvisorId);
                });

            migrationBuilder.CreateTable(
                name: "Customers",
                schema: "platform",
                columns: table => new
                {
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    WordPressId = table.Column<int>(type: "int", nullable: false),
                    FirstName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LastName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BusinessName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    VatNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    TaxCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    IsDisabled = table.Column<bool>(type: "bit", nullable: false),
                    AcquiredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastLoginAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Fingerprint = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CopiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Customers", x => x.CustomerId);
                });

            migrationBuilder.CreateTable(
                name: "CustomerAdvisors",
                schema: "platform",
                columns: table => new
                {
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    AdvisorId = table.Column<int>(type: "int", nullable: false),
                    AssignedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerAdvisors", x => x.CustomerId);
                    table.ForeignKey(
                        name: "FK_CustomerAdvisors_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "platform",
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CustomerDelegations",
                schema: "platform",
                columns: table => new
                {
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    DelegationId = table.Column<int>(type: "int", nullable: false),
                    DelegationType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    StatusDescription = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    StartDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerDelegations", x => new { x.CustomerId, x.DelegationId });
                    table.ForeignKey(
                        name: "FK_CustomerDelegations_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "platform",
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CustomerTaxProfiles",
                schema: "platform",
                columns: table => new
                {
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    TaxRegimeCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    AccountingRegime = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LegalForm = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ActivityStartDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PensionFund = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    VatRegime = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    PrimaryAtecoCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    PrimaryAtecoDescription = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerTaxProfiles", x => x.CustomerId);
                    table.ForeignKey(
                        name: "FK_CustomerTaxProfiles_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalSchema: "platform",
                        principalTable: "Customers",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerAdvisors_AdvisorId",
                schema: "platform",
                table: "CustomerAdvisors",
                column: "AdvisorId");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Email",
                schema: "platform",
                table: "Customers",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_WordPressId",
                schema: "platform",
                table: "Customers",
                column: "WordPressId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Advisors",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "CustomerAdvisors",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "CustomerDelegations",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "CustomerTaxProfiles",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "Customers",
                schema: "platform");
        }
    }
}
