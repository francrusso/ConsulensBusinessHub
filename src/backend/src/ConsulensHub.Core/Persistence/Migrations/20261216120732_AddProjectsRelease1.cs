using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectsRelease1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClickUpId",
                table: "WorkTasks",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ParentTaskId",
                table: "WorkTasks",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Priority",
                table: "WorkTasks",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<Guid>(
                name: "AuthorStaffUserId",
                table: "WorkTaskComments",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<string>(
                name: "ClickUpId",
                table: "WorkTaskComments",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImportedAuthorName",
                table: "WorkTaskComments",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClickUpId",
                table: "Spaces",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClickUpId",
                table: "ProjectStatuses",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClickUpId",
                table: "Projects",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FolderId",
                table: "Projects",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClickUpId",
                table: "Cases",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CommerceSubscriptionId",
                table: "Cases",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CustomFields",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProjectId = table.Column<long>(type: "bigint", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Options = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    ClickUpId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomFields", x => x.Id);
                    table.CheckConstraint("CK_CustomFields_Owner", "([SpaceId] IS NULL AND [ProjectId] IS NOT NULL) OR ([SpaceId] IS NOT NULL AND [ProjectId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_CustomFields_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CustomFields_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalTable: "Spaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectFolders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    MicroTeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    ClickUpId = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectFolders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectFolders_MicroTeams_MicroTeamId",
                        column: x => x.MicroTeamId,
                        principalTable: "MicroTeams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectFolders_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalTable: "Spaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TableViewPreferences",
                columns: table => new
                {
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: false),
                    Settings = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TableViewPreferences", x => new { x.StaffUserId, x.ProjectId });
                    table.ForeignKey(
                        name: "FK_TableViewPreferences_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TableViewPreferences_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkTaskDependencies",
                columns: table => new
                {
                    TaskId = table.Column<long>(type: "bigint", nullable: false),
                    DependsOnTaskId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTaskDependencies", x => new { x.TaskId, x.DependsOnTaskId });
                    table.ForeignKey(
                        name: "FK_WorkTaskDependencies_WorkTasks_DependsOnTaskId",
                        column: x => x.DependsOnTaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTaskDependencies_WorkTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkTaskParticipants",
                columns: table => new
                {
                    TaskId = table.Column<long>(type: "bigint", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AddedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTaskParticipants", x => new { x.TaskId, x.StaffUserId });
                    table.ForeignKey(
                        name: "FK_WorkTaskParticipants_StaffUsers_AddedByStaffUserId",
                        column: x => x.AddedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTaskParticipants_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTaskParticipants_WorkTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkTemplates_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalTable: "Spaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTemplates_StaffUsers_CreatedByStaffUserId",
                        column: x => x.CreatedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkTaskFieldValues",
                columns: table => new
                {
                    TaskId = table.Column<long>(type: "bigint", nullable: false),
                    FieldId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Value = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkTaskFieldValues", x => new { x.TaskId, x.FieldId });
                    table.ForeignKey(
                        name: "FK_WorkTaskFieldValues_CustomFields_FieldId",
                        column: x => x.FieldId,
                        principalTable: "CustomFields",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTaskFieldValues_StaffUsers_UpdatedByStaffUserId",
                        column: x => x.UpdatedByStaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkTaskFieldValues_WorkTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "CaseTypes",
                columns: new[] { "Id", "Code", "IsActive", "Name", "Version" },
                values: new object[] { new Guid("0193a7c0-0000-7000-8000-000000000104"), "Cancellation", true, "Disdetta", 1 });

            migrationBuilder.InsertData(
                table: "CaseStages",
                columns: new[] { "Id", "CaseTypeId", "IsActive", "IsFinal", "Name", "PlatformStep", "SortOrder", "WaitingOnCustomer" },
                values: new object[,]
                {
                    { new Guid("0193a7c0-0000-7000-8000-000000000231"), new Guid("0193a7c0-0000-7000-8000-000000000104"), true, false, "Da elaborare", null, 1, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000232"), new Guid("0193a7c0-0000-7000-8000-000000000104"), true, false, "In elaborazione", null, 2, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000233"), new Guid("0193a7c0-0000-7000-8000-000000000104"), true, true, "Abbonamento concluso", null, 3, false },
                    { new Guid("0193a7c0-0000-7000-8000-000000000234"), new Guid("0193a7c0-0000-7000-8000-000000000104"), true, true, "Disdetta rifiutata", null, 4, false }
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_ClickUpId",
                table: "WorkTasks",
                column: "ClickUpId",
                unique: true,
                filter: "[ClickUpId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_ParentTaskId",
                table: "WorkTasks",
                column: "ParentTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskComments_ClickUpId",
                table: "WorkTaskComments",
                column: "ClickUpId",
                unique: true,
                filter: "[ClickUpId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Spaces_ClickUpId",
                table: "Spaces",
                column: "ClickUpId",
                unique: true,
                filter: "[ClickUpId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ClickUpId",
                table: "Projects",
                column: "ClickUpId",
                unique: true,
                filter: "[ClickUpId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_FolderId",
                table: "Projects",
                column: "FolderId");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_ClickUpId",
                table: "Cases",
                column: "ClickUpId",
                unique: true,
                filter: "[ClickUpId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_CommerceSubscriptionId",
                table: "Cases",
                column: "CommerceSubscriptionId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomFields_ClickUpId",
                table: "CustomFields",
                column: "ClickUpId",
                unique: true,
                filter: "[ClickUpId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomFields_ProjectId_SortOrder",
                table: "CustomFields",
                columns: new[] { "ProjectId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomFields_SpaceId_SortOrder",
                table: "CustomFields",
                columns: new[] { "SpaceId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectFolders_ClickUpId",
                table: "ProjectFolders",
                column: "ClickUpId",
                unique: true,
                filter: "[ClickUpId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectFolders_MicroTeamId",
                table: "ProjectFolders",
                column: "MicroTeamId",
                unique: true,
                filter: "[MicroTeamId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectFolders_SpaceId_SortOrder",
                table: "ProjectFolders",
                columns: new[] { "SpaceId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_TableViewPreferences_ProjectId",
                table: "TableViewPreferences",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskDependencies_DependsOnTaskId",
                table: "WorkTaskDependencies",
                column: "DependsOnTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskFieldValues_FieldId",
                table: "WorkTaskFieldValues",
                column: "FieldId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskFieldValues_UpdatedByStaffUserId",
                table: "WorkTaskFieldValues",
                column: "UpdatedByStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskParticipants_AddedByStaffUserId",
                table: "WorkTaskParticipants",
                column: "AddedByStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskParticipants_StaffUserId",
                table: "WorkTaskParticipants",
                column: "StaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTemplates_CreatedByStaffUserId",
                table: "WorkTemplates",
                column: "CreatedByStaffUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTemplates_Kind_SpaceId_IsArchived",
                table: "WorkTemplates",
                columns: new[] { "Kind", "SpaceId", "IsArchived" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTemplates_SpaceId",
                table: "WorkTemplates",
                column: "SpaceId");

            migrationBuilder.AddForeignKey(
                name: "FK_Projects_ProjectFolders_FolderId",
                table: "Projects",
                column: "FolderId",
                principalTable: "ProjectFolders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTasks_WorkTasks_ParentTaskId",
                table: "WorkTasks",
                column: "ParentTaskId",
                principalTable: "WorkTasks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Projects_ProjectFolders_FolderId",
                table: "Projects");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkTasks_WorkTasks_ParentTaskId",
                table: "WorkTasks");

            migrationBuilder.DropTable(
                name: "ProjectFolders");

            migrationBuilder.DropTable(
                name: "TableViewPreferences");

            migrationBuilder.DropTable(
                name: "WorkTaskDependencies");

            migrationBuilder.DropTable(
                name: "WorkTaskFieldValues");

            migrationBuilder.DropTable(
                name: "WorkTaskParticipants");

            migrationBuilder.DropTable(
                name: "WorkTemplates");

            migrationBuilder.DropTable(
                name: "CustomFields");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_ClickUpId",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_ParentTaskId",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_WorkTaskComments_ClickUpId",
                table: "WorkTaskComments");

            migrationBuilder.DropIndex(
                name: "IX_Spaces_ClickUpId",
                table: "Spaces");

            migrationBuilder.DropIndex(
                name: "IX_Projects_ClickUpId",
                table: "Projects");

            migrationBuilder.DropIndex(
                name: "IX_Projects_FolderId",
                table: "Projects");

            migrationBuilder.DropIndex(
                name: "IX_Cases_ClickUpId",
                table: "Cases");

            migrationBuilder.DropIndex(
                name: "IX_Cases_CommerceSubscriptionId",
                table: "Cases");

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000231"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000232"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000233"));

            migrationBuilder.DeleteData(
                table: "CaseStages",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000234"));

            migrationBuilder.DeleteData(
                table: "CaseTypes",
                keyColumn: "Id",
                keyValue: new Guid("0193a7c0-0000-7000-8000-000000000104"));

            migrationBuilder.DropColumn(
                name: "ClickUpId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "ParentTaskId",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "ClickUpId",
                table: "WorkTaskComments");

            migrationBuilder.DropColumn(
                name: "ImportedAuthorName",
                table: "WorkTaskComments");

            migrationBuilder.DropColumn(
                name: "ClickUpId",
                table: "Spaces");

            migrationBuilder.DropColumn(
                name: "ClickUpId",
                table: "ProjectStatuses");

            migrationBuilder.DropColumn(
                name: "ClickUpId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "FolderId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "ClickUpId",
                table: "Cases");

            migrationBuilder.DropColumn(
                name: "CommerceSubscriptionId",
                table: "Cases");

            migrationBuilder.AlterColumn<Guid>(
                name: "AuthorStaffUserId",
                table: "WorkTaskComments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
