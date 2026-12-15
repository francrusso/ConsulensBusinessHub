using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSupportAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQL Server refuses to change a column used by an index: drop it, change the column, recreate it.
            migrationBuilder.DropIndex(name: "IX_AccessLog_CustomerId_At", table: "AccessLog");

            migrationBuilder.AlterColumn<int>(
                name: "CustomerId",
                table: "AccessLog",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.CreateIndex(name: "IX_AccessLog_CustomerId_At", table: "AccessLog", columns: new[] { "CustomerId", "At" });

            migrationBuilder.AddColumn<string>(
                name: "ResourceId",
                table: "AccessLog",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SupportAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConversationId = table.Column<long>(type: "bigint", nullable: true),
                    MessageId = table.Column<long>(type: "bigint", nullable: true),
                    UploadedByKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    UploadedBy = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    DeclaredContentType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    StoragePath = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ScanStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ScannedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ImageType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    UploadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportAttachments", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupportAttachments_MessageId",
                table: "SupportAttachments",
                column: "MessageId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportAttachments_MessageId_UploadedAt",
                table: "SupportAttachments",
                columns: new[] { "MessageId", "UploadedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportAttachments_UploadedBy_MessageId",
                table: "SupportAttachments",
                columns: new[] { "UploadedBy", "MessageId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupportAttachments");

            migrationBuilder.DropColumn(
                name: "ResourceId",
                table: "AccessLog");

            migrationBuilder.DropIndex(name: "IX_AccessLog_CustomerId_At", table: "AccessLog");

            migrationBuilder.AlterColumn<int>(
                name: "CustomerId",
                table: "AccessLog",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(name: "IX_AccessLog_CustomerId_At", table: "AccessLog", columns: new[] { "CustomerId", "At" });
        }
    }
}
