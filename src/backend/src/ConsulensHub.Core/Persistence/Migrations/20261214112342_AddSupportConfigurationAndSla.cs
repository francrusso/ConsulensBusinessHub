using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportConfigurationAndSla : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AwaitingReplySince",
                table: "SupportConversations",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OpenedOutOfHours",
                table: "SupportConversations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Conversations already waiting for a reply start their SLA clock from the last customer message (best estimate).
            // In EXEC: the idempotent script runs the whole migration in one batch, where the new column does not exist yet at compile time.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE SupportConversations SET AwaitingReplySince = LastCustomerMessageAt
                WHERE Status IN (''New'', ''Assigned'') AND LastCustomerMessageAt IS NOT NULL
                  AND (LastAgentMessageAt IS NULL OR LastAgentMessageAt < LastCustomerMessageAt)');
                """);

            migrationBuilder.CreateTable(
                name: "AppSettings",
                columns: table => new
                {
                    Key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSettings", x => x.Key);
                    table.ForeignKey(
                        name: "FK_AppSettings_StaffUsers_UpdatedByStaffUserId",
                        column: x => x.UpdatedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CannedResponses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", maxLength: 5000, nullable: false),
                    CreatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CannedResponses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CannedResponses_StaffUsers_CreatedByStaffUserId",
                        column: x => x.CreatedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CannedResponses_StaffUsers_UpdatedByStaffUserId",
                        column: x => x.UpdatedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_AwaitingReplySince",
                table: "SupportConversations",
                column: "AwaitingReplySince");

            migrationBuilder.CreateIndex(
                name: "IX_AppSettings_UpdatedByStaffUserId",
                table: "AppSettings",
                column: "UpdatedByStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CannedResponses_CreatedByStaffUserId",
                table: "CannedResponses",
                column: "CreatedByStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CannedResponses_IsActive_Title",
                table: "CannedResponses",
                columns: new[] { "IsActive", "Title" });

            migrationBuilder.CreateIndex(
                name: "IX_CannedResponses_UpdatedByStaffUserId",
                table: "CannedResponses",
                column: "UpdatedByStaffUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AppSettings");

            migrationBuilder.DropTable(
                name: "CannedResponses");

            migrationBuilder.DropIndex(
                name: "IX_SupportConversations_AwaitingReplySince",
                table: "SupportConversations");

            migrationBuilder.DropColumn(
                name: "AwaitingReplySince",
                table: "SupportConversations");

            migrationBuilder.DropColumn(
                name: "OpenedOutOfHours",
                table: "SupportConversations");
        }
    }
}
