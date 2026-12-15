using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAcImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AcNoteId",
                table: "CaseNotes",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CaseNotes_AcNoteId",
                table: "CaseNotes",
                column: "AcNoteId",
                unique: true,
                filter: "[AcNoteId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CaseNotes_AcNoteId",
                table: "CaseNotes");

            migrationBuilder.DropColumn(
                name: "AcNoteId",
                table: "CaseNotes");
        }
    }
}
