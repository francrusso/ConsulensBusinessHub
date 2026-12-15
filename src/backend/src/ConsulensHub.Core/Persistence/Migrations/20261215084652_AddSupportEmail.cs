using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CustomerReadMessageId",
                table: "SupportConversations",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MailboxId",
                table: "SupportConversations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SupportMailboxes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Address = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    RefreshTokenProtected = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    AuthorizedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AuthorizedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LastHistoryId = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    LastSyncAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportMailboxes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportMailboxes_StaffUsers_AuthorizedByStaffUserId",
                        column: x => x.AuthorizedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportInboundEmails",
                columns: table => new
                {
                    MailboxId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GmailMessageId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RfcMessageId = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ConversationId = table.Column<long>(type: "bigint", nullable: true),
                    MessageId = table.Column<long>(type: "bigint", nullable: true),
                    FromAddress = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Error = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportInboundEmails", x => new { x.MailboxId, x.GmailMessageId });
                    table.ForeignKey(
                        name: "FK_SupportInboundEmails_SupportConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "SupportConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportInboundEmails_SupportMailboxes_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "SupportMailboxes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupportOutboundEmails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<long>(type: "bigint", nullable: false),
                    MessageId = table.Column<long>(type: "bigint", nullable: false),
                    MailboxId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ToAddress = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    GmailMessageId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    RfcMessageId = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportOutboundEmails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportOutboundEmails_SupportConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "SupportConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportOutboundEmails_SupportMailboxes_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "SupportMailboxes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupportOutboundEmails_SupportMessages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "SupportMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupportConversations_MailboxId",
                table: "SupportConversations",
                column: "MailboxId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportInboundEmails_ConversationId",
                table: "SupportInboundEmails",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportInboundEmails_RfcMessageId",
                table: "SupportInboundEmails",
                column: "RfcMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportMailboxes_Address",
                table: "SupportMailboxes",
                column: "Address",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportMailboxes_AuthorizedByStaffUserId",
                table: "SupportMailboxes",
                column: "AuthorizedByStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportOutboundEmails_ConversationId",
                table: "SupportOutboundEmails",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportOutboundEmails_MailboxId",
                table: "SupportOutboundEmails",
                column: "MailboxId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportOutboundEmails_MessageId",
                table: "SupportOutboundEmails",
                column: "MessageId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportOutboundEmails_RfcMessageId",
                table: "SupportOutboundEmails",
                column: "RfcMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportOutboundEmails_Status_NextAttemptAt",
                table: "SupportOutboundEmails",
                columns: new[] { "Status", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportOutboundEmails_ToAddress_SentAt",
                table: "SupportOutboundEmails",
                columns: new[] { "ToAddress", "SentAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_SupportConversations_SupportMailboxes_MailboxId",
                table: "SupportConversations",
                column: "MailboxId",
                principalTable: "SupportMailboxes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SupportConversations_SupportMailboxes_MailboxId",
                table: "SupportConversations");

            migrationBuilder.DropTable(
                name: "SupportInboundEmails");

            migrationBuilder.DropTable(
                name: "SupportOutboundEmails");

            migrationBuilder.DropTable(
                name: "SupportMailboxes");

            migrationBuilder.DropIndex(
                name: "IX_SupportConversations_MailboxId",
                table: "SupportConversations");

            migrationBuilder.DropColumn(
                name: "CustomerReadMessageId",
                table: "SupportConversations");

            migrationBuilder.DropColumn(
                name: "MailboxId",
                table: "SupportConversations");
        }
    }
}
