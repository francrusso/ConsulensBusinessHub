using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ConsulensHub.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAutomations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AcCommands",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Target = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Value = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Marketing = table.Column<bool>(type: "bit", nullable: false),
                    RunId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DoneAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcCommands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AcContacts",
                columns: table => new
                {
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    AcContactId = table.Column<long>(type: "bigint", nullable: false),
                    LastPushedHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    LastPushedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcContacts", x => x.Email);
                });

            migrationBuilder.CreateTable(
                name: "AutomationEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    SubjectType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SubjectId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    ContactId = table.Column<long>(type: "bigint", nullable: true),
                    Payload = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CausedByRunId = table.Column<long>(type: "bigint", nullable: true),
                    Depth = table.Column<int>(type: "int", nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutomationEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Automations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1000, 1"),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    State = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PausedReason = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DraftGraph = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DraftHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ActiveVersionNumber = table.Column<int>(type: "int", nullable: true),
                    ActiveTrigger = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    HourlyLimit = table.Column<int>(type: "int", nullable: false),
                    ConsecutiveErrors = table.Column<int>(type: "int", nullable: false),
                    CreatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    PublishedHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Automations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CalendlyBookings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InviteeUri = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    EventTypeUri = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    EventTypeName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    InviteeEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    InviteeName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    StartAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    State = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CanceledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    ContactId = table.Column<long>(type: "bigint", nullable: true),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendlyBookings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExternalCatalog",
                columns: table => new
                {
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    RefreshedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalCatalog", x => new { x.Kind, x.ExternalId });
                });

            migrationBuilder.CreateTable(
                name: "WooOrders",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false),
                    WooCustomerId = table.Column<long>(type: "bigint", nullable: true),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Number = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaymentMethodTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PaidAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SubscriptionId = table.Column<long>(type: "bigint", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SyncedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WooOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WooSubscriptions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false),
                    WooCustomerId = table.Column<long>(type: "bigint", nullable: true),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ParentOrderId = table.Column<long>(type: "bigint", nullable: true),
                    PlanName = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ProductId = table.Column<long>(type: "bigint", nullable: true),
                    BillingPeriod = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    BillingInterval = table.Column<int>(type: "int", nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaymentMethodTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    StartDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NextPaymentDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastPaymentDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PaymentRetryDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ModifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SyncedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RenewalDueRaisedFor = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WooSubscriptions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AutomationRuns",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AutomationId = table.Column<long>(type: "bigint", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    EventId = table.Column<long>(type: "bigint", nullable: false),
                    SubjectType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SubjectId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    ContactId = table.Column<long>(type: "bigint", nullable: true),
                    State = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CurrentStepKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    WaitingUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    WaitingForEvent = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    ElsaInstanceId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Depth = table.Column<int>(type: "int", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutomationRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AutomationRuns_Automations_AutomationId",
                        column: x => x.AutomationId,
                        principalTable: "Automations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AutomationSimulations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AutomationId = table.Column<long>(type: "bigint", nullable: false),
                    GraphHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RunByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PeriodFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PeriodTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Matches = table.Column<int>(type: "int", nullable: false),
                    ActionCounts = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Sample = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Warnings = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutomationSimulations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AutomationSimulations_Automations_AutomationId",
                        column: x => x.AutomationId,
                        principalTable: "Automations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AutomationVersions",
                columns: table => new
                {
                    AutomationId = table.Column<long>(type: "bigint", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Graph = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    GraphHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Trigger = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    SimulationId = table.Column<long>(type: "bigint", nullable: false),
                    PublishedByStaffUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutomationVersions", x => new { x.AutomationId, x.Number });
                    table.ForeignKey(
                        name: "FK_AutomationVersions_Automations_AutomationId",
                        column: x => x.AutomationId,
                        principalTable: "Automations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WooOrderItems",
                columns: table => new
                {
                    OrderId = table.Column<long>(type: "bigint", nullable: false),
                    LineId = table.Column<long>(type: "bigint", nullable: false),
                    ProductId = table.Column<long>(type: "bigint", nullable: false),
                    VariationId = table.Column<long>(type: "bigint", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WooOrderItems", x => new { x.OrderId, x.LineId });
                    table.ForeignKey(
                        name: "FK_WooOrderItems_WooOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "WooOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AutomationRunSteps",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunId = table.Column<long>(type: "bigint", nullable: false),
                    StepKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    BlockKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutomationRunSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AutomationRunSteps_AutomationRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AutomationRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "Permission", "RoleId" },
                values: new object[] { "automations.read", new Guid("0193a7c0-0000-7000-8000-000000000001") });

            migrationBuilder.CreateIndex(
                name: "IX_AcCommands_DoneAt_NextAttemptAt",
                table: "AcCommands",
                columns: new[] { "DoneAt", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AcCommands_Email",
                table: "AcCommands",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_AutomationEvents_Kind_OccurredAt",
                table: "AutomationEvents",
                columns: new[] { "Kind", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AutomationEvents_ProcessedAt",
                table: "AutomationEvents",
                column: "ProcessedAt",
                filter: "[ProcessedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AutomationRuns_AutomationId_EventId",
                table: "AutomationRuns",
                columns: new[] { "AutomationId", "EventId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AutomationRuns_AutomationId_StartedAt",
                table: "AutomationRuns",
                columns: new[] { "AutomationId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AutomationRuns_ContactId",
                table: "AutomationRuns",
                column: "ContactId");

            migrationBuilder.CreateIndex(
                name: "IX_AutomationRuns_CustomerId",
                table: "AutomationRuns",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_AutomationRuns_State_WaitingUntil",
                table: "AutomationRuns",
                columns: new[] { "State", "WaitingUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_AutomationRunSteps_RunId",
                table: "AutomationRunSteps",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_Automations_State_ActiveTrigger",
                table: "Automations",
                columns: new[] { "State", "ActiveTrigger" });

            migrationBuilder.CreateIndex(
                name: "IX_AutomationSimulations_AutomationId_RunAt",
                table: "AutomationSimulations",
                columns: new[] { "AutomationId", "RunAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendlyBookings_ContactId",
                table: "CalendlyBookings",
                column: "ContactId");

            migrationBuilder.CreateIndex(
                name: "IX_CalendlyBookings_CustomerId",
                table: "CalendlyBookings",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CalendlyBookings_InviteeEmail",
                table: "CalendlyBookings",
                column: "InviteeEmail");

            migrationBuilder.CreateIndex(
                name: "IX_CalendlyBookings_InviteeUri",
                table: "CalendlyBookings",
                column: "InviteeUri",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WooOrderItems_ProductId",
                table: "WooOrderItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_WooOrders_CustomerId",
                table: "WooOrders",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_WooOrders_Email",
                table: "WooOrders",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_WooOrders_PaidAt",
                table: "WooOrders",
                column: "PaidAt");

            migrationBuilder.CreateIndex(
                name: "IX_WooSubscriptions_CustomerId",
                table: "WooSubscriptions",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_WooSubscriptions_Email",
                table: "WooSubscriptions",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_WooSubscriptions_Status_NextPaymentDate",
                table: "WooSubscriptions",
                columns: new[] { "Status", "NextPaymentDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AcCommands");

            migrationBuilder.DropTable(
                name: "AcContacts");

            migrationBuilder.DropTable(
                name: "AutomationEvents");

            migrationBuilder.DropTable(
                name: "AutomationRunSteps");

            migrationBuilder.DropTable(
                name: "AutomationSimulations");

            migrationBuilder.DropTable(
                name: "AutomationVersions");

            migrationBuilder.DropTable(
                name: "CalendlyBookings");

            migrationBuilder.DropTable(
                name: "ExternalCatalog");

            migrationBuilder.DropTable(
                name: "WooOrderItems");

            migrationBuilder.DropTable(
                name: "WooSubscriptions");

            migrationBuilder.DropTable(
                name: "AutomationRuns");

            migrationBuilder.DropTable(
                name: "WooOrders");

            migrationBuilder.DropTable(
                name: "Automations");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "Permission", "RoleId" },
                keyValues: new object[] { "automations.read", new Guid("0193a7c0-0000-7000-8000-000000000001") });
        }
    }
}
