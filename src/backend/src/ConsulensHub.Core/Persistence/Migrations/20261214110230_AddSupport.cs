using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BusinessHours",
                columns: table => new
                {
                    DayOfWeek = table.Column<int>(type: "int", nullable: false),
                    OpensAt = table.Column<TimeOnly>(type: "time", nullable: false),
                    ClosesAt = table.Column<TimeOnly>(type: "time", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessHours", x => x.DayOfWeek);
                });

            migrationBuilder.CreateTable(
                name: "Holidays",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Holidays", x => x.Date);
                });

            migrationBuilder.CreateTable(
                name: "SupportCategories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultTeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RouteToCustomerMicroTeam = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportCategories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportCategories_Teams_DefaultTeamId",
                        column: x => x.DefaultTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportContacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    ConsentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ConsentTextVersion = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Source = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportContacts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupportTags",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportTags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupportConversations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1000, 1"),
                    Channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    ContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IdentityVerified = table.Column<bool>(type: "bit", nullable: false),
                    OwnerSessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequesterName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RequesterEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AssigneeStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AssigneeMicroTeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PreviousConversationId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FirstResponseAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastCustomerMessageAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastAgentMessageAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AutoCloseAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Rating = table.Column<int>(type: "int", nullable: true),
                    RatingComment = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Source = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportConversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportConversations_MicroTeams_AssigneeMicroTeamId",
                        column: x => x.AssigneeMicroTeamId,
                        principalTable: "MicroTeams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportConversations_StaffUsers_AssigneeStaffUserId",
                        column: x => x.AssigneeStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportConversations_SupportCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "SupportCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportConversations_SupportContacts_ContactId",
                        column: x => x.ContactId,
                        principalTable: "SupportContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportConversations_SupportConversations_PreviousConversationId",
                        column: x => x.PreviousConversationId,
                        principalTable: "SupportConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportWidgetSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    ContactId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportWidgetSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportWidgetSessions_SupportContacts_ContactId",
                        column: x => x.ContactId,
                        principalTable: "SupportContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportConversationEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConversationId = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FromValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ToValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportConversationEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportConversationEvents_SupportConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "SupportConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportConversationTags",
                columns: table => new
                {
                    ConversationId = table.Column<long>(type: "bigint", nullable: false),
                    TagId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportConversationTags", x => new { x.ConversationId, x.TagId });
                    table.ForeignKey(
                        name: "FK_SupportConversationTags_SupportConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "SupportConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportConversationTags_SupportTags_TagId",
                        column: x => x.TagId,
                        principalTable: "SupportTags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportMessages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConversationId = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AuthorStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", maxLength: 20000, nullable: false),
                    ClientMessageId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    EmailMessageId = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EditedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Source = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportMessages_StaffUsers_AuthorStaffUserId",
                        column: x => x.AuthorStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportMessages_SupportConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "SupportConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportMessageMentions",
                columns: table => new
                {
                    MessageId = table.Column<long>(type: "bigint", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportMessageMentions", x => new { x.MessageId, x.StaffUserId });
                    table.ForeignKey(
                        name: "FK_SupportMessageMentions_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportMessageMentions_SupportMessages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "SupportMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "BusinessHours",
                columns: new[] { "DayOfWeek", "ClosesAt", "OpensAt" },
                values: new object[,]
                {
                    { 1, new TimeOnly(17, 30, 0), new TimeOnly(9, 0, 0) },
                    { 2, new TimeOnly(17, 30, 0), new TimeOnly(9, 0, 0) },
                    { 3, new TimeOnly(17, 30, 0), new TimeOnly(9, 0, 0) },
                    { 4, new TimeOnly(17, 30, 0), new TimeOnly(9, 0, 0) },
                    { 5, new TimeOnly(17, 30, 0), new TimeOnly(9, 0, 0) }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "Permission", "RoleId" },
                values: new object[,]
                {
                    { "support.configure", new Guid("0193a7c0-0000-7000-8000-000000000001") },
                    { "support.read", new Guid("0193a7c0-0000-7000-8000-000000000001") },
                    { "support.reply", new Guid("0193a7c0-0000-7000-8000-000000000001") }
                });

            migrationBuilder.InsertData(
                table: "SupportCategories",
                columns: new[] { "Id", "DefaultTeamId", "IsActive", "Name", "RouteToCustomerMicroTeam", "SortOrder", "Version" },
                values: new object[,]
                {
                    { new Guid("0193a7c0-0000-7000-8000-000000000101"), null, true, "Abbonamenti e pagamenti", false, 1, 1 },
                    { new Guid("0193a7c0-0000-7000-8000-000000000102"), null, true, "Fatturazione", false, 2, 1 },
                    { new Guid("0193a7c0-0000-7000-8000-000000000103"), null, true, "Piattaforma", false, 3, 1 },
                    { new Guid("0193a7c0-0000-7000-8000-000000000104"), null, true, "Domande fiscali", true, 4, 1 },
                    { new Guid("0193a7c0-0000-7000-8000-000000000105"), null, true, "Consigli sull'attività", true, 5, 1 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupportCategories_DefaultTeamId",
                table: "SupportCategories",
                column: "DefaultTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportCategories_Name",
                table: "SupportCategories",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportContacts_CustomerId",
                table: "SupportContacts",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportContacts_Email",
                table: "SupportContacts",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversationEvents_ConversationId_Id",
                table: "SupportConversationEvents",
                columns: new[] { "ConversationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_AssigneeMicroTeamId",
                table: "SupportConversations",
                column: "AssigneeMicroTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_AssigneeStaffUserId",
                table: "SupportConversations",
                column: "AssigneeStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_AutoCloseAt",
                table: "SupportConversations",
                column: "AutoCloseAt");

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_CategoryId",
                table: "SupportConversations",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_ContactId",
                table: "SupportConversations",
                column: "ContactId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_CustomerId",
                table: "SupportConversations",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_PreviousConversationId",
                table: "SupportConversations",
                column: "PreviousConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_Source_ExternalId",
                table: "SupportConversations",
                columns: new[] { "Source", "ExternalId" },
                unique: true,
                filter: "[ExternalId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_Status_LastCustomerMessageAt",
                table: "SupportConversations",
                columns: new[] { "Status", "LastCustomerMessageAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversationTags_TagId",
                table: "SupportConversationTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportMessageMentions_StaffUserId",
                table: "SupportMessageMentions",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportMessages_AuthorStaffUserId",
                table: "SupportMessages",
                column: "AuthorStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportMessages_ConversationId_ClientMessageId",
                table: "SupportMessages",
                columns: new[] { "ConversationId", "ClientMessageId" },
                unique: true,
                filter: "[ClientMessageId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupportMessages_ConversationId_Id",
                table: "SupportMessages",
                columns: new[] { "ConversationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportTags_Name",
                table: "SupportTags",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportWidgetSessions_ContactId",
                table: "SupportWidgetSessions",
                column: "ContactId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportWidgetSessions_TokenHash",
                table: "SupportWidgetSessions",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BusinessHours");

            migrationBuilder.DropTable(
                name: "Holidays");

            migrationBuilder.DropTable(
                name: "SupportConversationEvents");

            migrationBuilder.DropTable(
                name: "SupportConversationTags");

            migrationBuilder.DropTable(
                name: "SupportMessageMentions");

            migrationBuilder.DropTable(
                name: "SupportWidgetSessions");

            migrationBuilder.DropTable(
                name: "SupportTags");

            migrationBuilder.DropTable(
                name: "SupportMessages");

            migrationBuilder.DropTable(
                name: "SupportConversations");

            migrationBuilder.DropTable(
                name: "SupportCategories");

            migrationBuilder.DropTable(
                name: "SupportContacts");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "support.configure", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "support.read", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "support.reply", new Guid("0193a7c0-0000-7000-8000-000000000001") });
        }
    }
}
