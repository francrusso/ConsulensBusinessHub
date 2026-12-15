using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCrm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "OpportunityId",
                table: "WorkTasks",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CrmContacts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    FirstName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LastName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    MarketingConsent = table.Column<bool>(type: "bit", nullable: false),
                    MarketingConsentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    MarketingConsentSource = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    UnsubscribedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AcContactId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmContacts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmFormSubmissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FormKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    IpHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", maxLength: 16384, nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OpportunityId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmFormSubmissions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmSalesReps",
                columns: table => new
                {
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    AwayFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    AwayTo = table.Column<DateOnly>(type: "date", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmSalesReps", x => x.StaffUserId);
                    table.ForeignKey(
                        name: "FK_CrmSalesReps_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Opportunities",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1000, 1"),
                    ContactId = table.Column<long>(type: "bigint", nullable: false),
                    Stage = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    LostReason = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    LostNote = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    TaxRegime = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    SourceChannel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SourceCampaign = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SourceAdSet = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SourceAd = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SourceForm = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    OwnerStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Value = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: true),
                    OpenedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StageEnteredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastActivityAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    InactivityWarnedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WonCustomerId = table.Column<int>(type: "int", nullable: true),
                    WonOrderId = table.Column<int>(type: "int", nullable: true),
                    ActivationCaseId = table.Column<long>(type: "bigint", nullable: true),
                    AcDealId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Opportunities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Opportunities_CrmContacts_ContactId",
                        column: x => x.ContactId,
                        principalTable: "CrmContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Opportunities_StaffUsers_CreatedByStaffUserId",
                        column: x => x.CreatedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Opportunities_StaffUsers_OwnerStaffUserId",
                        column: x => x.OwnerStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CrmNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContactId = table.Column<long>(type: "bigint", nullable: false),
                    OpportunityId = table.Column<long>(type: "bigint", nullable: true),
                    AuthorStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", maxLength: 10000, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AcNoteId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EditedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmNotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmNotes_CrmContacts_ContactId",
                        column: x => x.ContactId,
                        principalTable: "CrmContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmNotes_Opportunities_OpportunityId",
                        column: x => x.OpportunityId,
                        principalTable: "Opportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmNotes_StaffUsers_AuthorStaffUserId",
                        column: x => x.AuthorStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OpportunityEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OpportunityId = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    FromValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ToValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Detail = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpportunityEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OpportunityEvents_Opportunities_OpportunityId",
                        column: x => x.OpportunityId,
                        principalTable: "Opportunities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OpportunityEvents_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CrmNoteMentions",
                columns: table => new
                {
                    NoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmNoteMentions", x => new { x.NoteId, x.StaffUserId });
                    table.ForeignKey(
                        name: "FK_CrmNoteMentions_CrmNotes_NoteId",
                        column: x => x.NoteId,
                        principalTable: "CrmNotes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CrmNoteMentions_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "Permission", "RoleId" },
                values: new object[,]
                {
                    { "crm.configure", new Guid("0193a7c0-0000-7000-8000-000000000001") },
                    { "crm.read", new Guid("0193a7c0-0000-7000-8000-000000000001") },
                    { "crm.write", new Guid("0193a7c0-0000-7000-8000-000000000001") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_OpportunityId",
                table: "WorkTasks",
                column: "OpportunityId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmContacts_AcContactId",
                table: "CrmContacts",
                column: "AcContactId",
                unique: true,
                filter: "[AcContactId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CrmContacts_CustomerId",
                table: "CrmContacts",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmContacts_Email",
                table: "CrmContacts",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmFormSubmissions_IpHash_ReceivedAt",
                table: "CrmFormSubmissions",
                columns: new[] { "IpHash", "ReceivedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmFormSubmissions_ReceivedAt",
                table: "CrmFormSubmissions",
                column: "ReceivedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CrmNoteMentions_StaffUserId",
                table: "CrmNoteMentions",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmNotes_AcNoteId",
                table: "CrmNotes",
                column: "AcNoteId",
                unique: true,
                filter: "[AcNoteId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CrmNotes_AuthorStaffUserId",
                table: "CrmNotes",
                column: "AuthorStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmNotes_ContactId_CreatedAt",
                table: "CrmNotes",
                columns: new[] { "ContactId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmNotes_OpportunityId",
                table: "CrmNotes",
                column: "OpportunityId");

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_AcDealId",
                table: "Opportunities",
                column: "AcDealId",
                unique: true,
                filter: "[AcDealId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_ContactId_OpenedAt",
                table: "Opportunities",
                columns: new[] { "ContactId", "OpenedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_CreatedByStaffUserId",
                table: "Opportunities",
                column: "CreatedByStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_OwnerStaffUserId",
                table: "Opportunities",
                column: "OwnerStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_Stage_LastActivityAt",
                table: "Opportunities",
                columns: new[] { "Stage", "LastActivityAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Opportunities_Stage_OwnerStaffUserId",
                table: "Opportunities",
                columns: new[] { "Stage", "OwnerStaffUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_OpportunityEvents_OpportunityId_Id",
                table: "OpportunityEvents",
                columns: new[] { "OpportunityId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_OpportunityEvents_StaffUserId",
                table: "OpportunityEvents",
                column: "StaffUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTasks_Opportunities_OpportunityId",
                table: "WorkTasks",
                column: "OpportunityId",
                principalTable: "Opportunities",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkTasks_Opportunities_OpportunityId",
                table: "WorkTasks");

            migrationBuilder.DropTable(
                name: "CrmFormSubmissions");

            migrationBuilder.DropTable(
                name: "CrmNoteMentions");

            migrationBuilder.DropTable(
                name: "CrmSalesReps");

            migrationBuilder.DropTable(
                name: "OpportunityEvents");

            migrationBuilder.DropTable(
                name: "CrmNotes");

            migrationBuilder.DropTable(
                name: "Opportunities");

            migrationBuilder.DropTable(
                name: "CrmContacts");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_OpportunityId",
                table: "WorkTasks");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "crm.configure", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "crm.read", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "crm.write", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DropColumn(
                name: "OpportunityId",
                table: "WorkTasks");
        }
    }
}
