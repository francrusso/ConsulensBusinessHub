using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CaseTypes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseTypes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "IntegrationRuns",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Job = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Read = table.Column<int>(type: "int", nullable: false),
                    Written = table.Column<int>(type: "int", nullable: false),
                    Skipped = table.Column<int>(type: "int", nullable: false),
                    Error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Detail = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IntegrationRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CaseProducts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WooProductId = table.Column<int>(type: "int", nullable: false),
                    WooVariationId = table.Column<int>(type: "int", nullable: true),
                    CaseTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ServiceName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseProducts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CaseProducts_CaseTypes_CaseTypeId",
                        column: x => x.CaseTypeId,
                        principalTable: "CaseTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CaseStages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CaseTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsFinal = table.Column<bool>(type: "bit", nullable: false),
                    WaitingOnCustomer = table.Column<bool>(type: "bit", nullable: false),
                    PlatformStep = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseStages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CaseStages_CaseTypes_CaseTypeId",
                        column: x => x.CaseTypeId,
                        principalTable: "CaseTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Cases",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1000, 1"),
                    CaseTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ServiceName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    MicroTeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResponsibleStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TaxYear = table.Column<int>(type: "int", nullable: true),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SourceKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    OrderId = table.Column<int>(type: "int", nullable: true),
                    OrderLineId = table.Column<int>(type: "int", nullable: true),
                    OpenedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StageEnteredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Cases_CaseStages_StageId",
                        column: x => x.StageId,
                        principalTable: "CaseStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Cases_CaseTypes_CaseTypeId",
                        column: x => x.CaseTypeId,
                        principalTable: "CaseTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Cases_MicroTeams_MicroTeamId",
                        column: x => x.MicroTeamId,
                        principalTable: "MicroTeams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Cases_StaffUsers_CreatedByStaffUserId",
                        column: x => x.CreatedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Cases_StaffUsers_ResponsibleStaffUserId",
                        column: x => x.ResponsibleStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CaseEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CaseId = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    FromValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ToValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Detail = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CaseEvents_Cases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "Cases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CaseEvents_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CaseNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CaseId = table.Column<long>(type: "bigint", nullable: false),
                    AuthorStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", maxLength: 10000, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EditedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CaseNotes_Cases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "Cases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CaseNotes_StaffUsers_AuthorStaffUserId",
                        column: x => x.AuthorStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlatformInboundEvents",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    TaxYear = table.Column<int>(type: "int", nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", maxLength: 16384, nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CaseId = table.Column<long>(type: "bigint", nullable: true),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformInboundEvents", x => x.EventId);
                    table.ForeignKey(
                        name: "FK_PlatformInboundEvents_Cases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "Cases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CaseNoteMentions",
                columns: table => new
                {
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseNoteMentions", x => new { x.NoteId, x.StaffUserId });
                    table.ForeignKey(
                        name: "FK_CaseNoteMentions_CaseNotes_NoteId",
                        column: x => x.NoteId,
                        principalTable: "CaseNotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CaseNoteMentions_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "CaseTypes",
                columns: new[] { "Id", "Code", "IsActive", "Name", "Version" },
                values: new object[,]
                {
                    { new Guid("0193a7c0-0000-7000-8000-000000000101"), "ServicePlus", true, "Servizio plus", 1 },
                    { new Guid("0193a7c0-0000-7000-8000-000000000102"), "TaxReturn", true, "Dichiarazione dei redditi", 1 }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "Permission", "RoleId" },
                values: new object[,]
                {
                    { "cases.configure", new Guid("0193a7c0-0000-7000-8000-000000000001") },
                    { "cases.read", new Guid("0193a7c0-0000-7000-8000-000000000001") },
                    { "cases.write", new Guid("0193a7c0-0000-7000-8000-000000000001") },
                    { "tasks.read", new Guid("0193a7c0-0000-7000-8000-000000000001") },
                    { "tasks.write", new Guid("0193a7c0-0000-7000-8000-000000000001") }
                });

            migrationBuilder.InsertData(
                table: "CaseStages",
                columns: new[] { "Id", "CaseTypeId", "IsActive", "IsFinal", "Name", "PlatformStep", "SortOrder", "WaitingOnCustomer" },
                values: new object[,]
                {
                    { new Guid("0193a7c0-0000-7000-8000-000000000201"), new Guid("0193a7c0-0000-7000-8000-000000000101"), true, false, "Presa in carico", null, 1, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000202"), new Guid("0193a7c0-0000-7000-8000-000000000101"), true, false, "In lavorazione", null, 2, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000203"), new Guid("0193a7c0-0000-7000-8000-000000000101"), true, true, "Evasa", null, 3, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000211"), new Guid("0193a7c0-0000-7000-8000-000000000102"), true, false, "Questionario firmato", "TaxReturnQuestionnaireSigned", 1, true },
                    { new Guid("0193a7c0-0000-7000-8000-000000000212"), new Guid("0193a7c0-0000-7000-8000-000000000102"), true, false, "Delega firmata", "TaxReturnDelegationSigned", 2, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000213"), new Guid("0193a7c0-0000-7000-8000-000000000102"), true, false, "Precompilata richiesta", null, 3, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000214"), new Guid("0193a7c0-0000-7000-8000-000000000102"), true, false, "Precompilata scaricata", null, 4, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000215"), new Guid("0193a7c0-0000-7000-8000-000000000102"), true, false, "Dichiarazione in lavorazione", null, 5, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000216"), new Guid("0193a7c0-0000-7000-8000-000000000102"), true, true, "Evasa", null, 6, false }
                });

            migrationBuilder.CreateIndex(
                name: "IX_CaseEvents_CaseId_Id",
                table: "CaseEvents",
                columns: new[] { "CaseId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CaseEvents_StaffUserId",
                table: "CaseEvents",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseNoteMentions_StaffUserId",
                table: "CaseNoteMentions",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseNotes_AuthorStaffUserId",
                table: "CaseNotes",
                column: "AuthorStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseNotes_CaseId_CreatedAt",
                table: "CaseNotes",
                columns: new[] { "CaseId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CaseProducts_CaseTypeId",
                table: "CaseProducts",
                column: "CaseTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseProducts_WooProductId_WooVariationId",
                table: "CaseProducts",
                columns: new[] { "WooProductId", "WooVariationId" },
                unique: true,
                filter: "[WooVariationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_CaseTypeId_ClosedAt_StageId",
                table: "Cases",
                columns: new[] { "CaseTypeId", "ClosedAt", "StageId" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_CreatedByStaffUserId",
                table: "Cases",
                column: "CreatedByStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_CustomerId_CaseTypeId_TaxYear",
                table: "Cases",
                columns: new[] { "CustomerId", "CaseTypeId", "TaxYear" },
                unique: true,
                filter: "[TaxYear] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_CustomerId_OpenedAt",
                table: "Cases",
                columns: new[] { "CustomerId", "OpenedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_MicroTeamId_ClosedAt",
                table: "Cases",
                columns: new[] { "MicroTeamId", "ClosedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_ResponsibleStaffUserId",
                table: "Cases",
                column: "ResponsibleStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_SourceKey",
                table: "Cases",
                column: "SourceKey",
                unique: true,
                filter: "[SourceKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_StageId",
                table: "Cases",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseStages_CaseTypeId_SortOrder",
                table: "CaseStages",
                columns: new[] { "CaseTypeId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_CaseTypes_Code",
                table: "CaseTypes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IntegrationRuns_Job_StartedAt",
                table: "IntegrationRuns",
                columns: new[] { "Job", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformInboundEvents_CaseId",
                table: "PlatformInboundEvents",
                column: "CaseId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformInboundEvents_CustomerId_ReceivedAt",
                table: "PlatformInboundEvents",
                columns: new[] { "CustomerId", "ReceivedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CaseEvents");

            migrationBuilder.DropTable(
                name: "CaseNoteMentions");

            migrationBuilder.DropTable(
                name: "CaseProducts");

            migrationBuilder.DropTable(
                name: "IntegrationRuns");

            migrationBuilder.DropTable(
                name: "PlatformInboundEvents");

            migrationBuilder.DropTable(
                name: "CaseNotes");

            migrationBuilder.DropTable(
                name: "Cases");

            migrationBuilder.DropTable(
                name: "CaseStages");

            migrationBuilder.DropTable(
                name: "CaseTypes");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "cases.configure", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "cases.read", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "cases.write", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "tasks.read", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "tasks.write", new Guid("0193a7c0-0000-7000-8000-000000000001") });
        }
    }
}
