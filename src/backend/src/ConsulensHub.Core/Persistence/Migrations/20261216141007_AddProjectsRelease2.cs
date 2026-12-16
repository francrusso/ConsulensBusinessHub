using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectsRelease2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EstimateMinutes",
                table: "WorkTasks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "WorkTasks",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByStaffUserId",
                table: "WorkTaskDependencies",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RunningTimers",
                columns: table => new
                {
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TaskId = table.Column<long>(type: "bigint", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RunningTimers", x => x.StaffUserId);
                    table.ForeignKey(
                        name: "FK_RunningTimers_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RunningTimers_WorkTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TimeEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TaskId = table.Column<long>(type: "bigint", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Source = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimeEntries", x => x.Id);
                    table.CheckConstraint("CK_TimeEntries_Minutes", "[Minutes] BETWEEN 1 AND 1440");
                    table.ForeignKey(
                        name: "FK_TimeEntries_StaffUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalTable: "StaffUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TimeEntries_WorkTasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "WorkTasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkTasks_ProjectId_StartDate_DueDate",
                table: "WorkTasks",
                columns: new[] { "ProjectId", "StartDate", "DueDate" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkTasks_StartBeforeDue",
                table: "WorkTasks",
                sql: "[StartDate] IS NULL OR [DueDate] IS NULL OR [StartDate] <= [DueDate]");

            migrationBuilder.CreateIndex(
                name: "IX_WorkTaskDependencies_CreatedByStaffUserId",
                table: "WorkTaskDependencies",
                column: "CreatedByStaffUserId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkTaskDependencies_NotSelf",
                table: "WorkTaskDependencies",
                sql: "[TaskId] <> [DependsOnTaskId]");

            migrationBuilder.CreateIndex(
                name: "IX_RunningTimers_TaskId",
                table: "RunningTimers",
                column: "TaskId");

            migrationBuilder.CreateIndex(
                name: "IX_TimeEntries_StaffUserId_Day",
                table: "TimeEntries",
                columns: new[] { "StaffUserId", "Day" });

            migrationBuilder.CreateIndex(
                name: "IX_TimeEntries_TaskId",
                table: "TimeEntries",
                column: "TaskId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkTaskDependencies_StaffUsers_CreatedByStaffUserId",
                table: "WorkTaskDependencies",
                column: "CreatedByStaffUserId",
                principalTable: "StaffUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkTaskDependencies_StaffUsers_CreatedByStaffUserId",
                table: "WorkTaskDependencies");

            migrationBuilder.DropTable(
                name: "RunningTimers");

            migrationBuilder.DropTable(
                name: "TimeEntries");

            migrationBuilder.DropIndex(
                name: "IX_WorkTasks_ProjectId_StartDate_DueDate",
                table: "WorkTasks");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkTasks_StartBeforeDue",
                table: "WorkTasks");

            migrationBuilder.DropIndex(
                name: "IX_WorkTaskDependencies_CreatedByStaffUserId",
                table: "WorkTaskDependencies");

            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkTaskDependencies_NotSelf",
                table: "WorkTaskDependencies");

            migrationBuilder.DropColumn(
                name: "EstimateMinutes",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "WorkTasks");

            migrationBuilder.DropColumn(
                name: "CreatedByStaffUserId",
                table: "WorkTaskDependencies");
        }
    }
}
