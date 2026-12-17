using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSourceSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceUpdatedAt",
                table: "WorkTasks",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "WorkTaskComments",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "Spaces",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "Projects",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "ProjectFolders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "Opportunities",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceUpdatedAt",
                table: "Opportunities",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "CustomerNotes",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "CrmNotes",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "CrmContacts",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceUpdatedAt",
                table: "CrmContacts",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "Cases",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceRemovedAt",
                table: "CaseNotes",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SyncStates",
                columns: table => new
                {
                    System = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Watermark = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastIncrementalAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastFullAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastSuccessAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ConsecutiveFailures = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RequestedKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    StaleNotifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncStates", x => x.System);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SyncStates");

            migrationBuilder.DropColumn(
                name: "SourceUpdatedAt",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "WorkTaskComments");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "Spaces");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "ProjectFolders");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "SourceUpdatedAt",
                table: "Opportunities");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "CustomerNotes");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "CrmNotes");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "CrmContacts");

            migrationBuilder.DropColumn(
                name: "SourceUpdatedAt",
                table: "CrmContacts");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "Cases");

            migrationBuilder.DropColumn(
                name: "SourceRemovedAt",
                table: "CaseNotes");
        }
    }
}
