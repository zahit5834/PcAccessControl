using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcAccessControl.Backend.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AdminUsers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DeviceIdentifier = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ApnsDeviceToken = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    RefreshTokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RefreshTokenExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SigningSecret = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    PairedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InviteCodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Label = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedByAdminId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UsedByAdminId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InviteCodes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ManagedPcs",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MachineName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    AgentSecretHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SigningSecret = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IsOnline = table.Column<bool>(type: "boolean", nullable: false),
                    CurrentState = table.Column<int>(type: "integer", nullable: false),
                    ActiveWindowsUser = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RemainingSeconds = table.Column<int>(type: "integer", nullable: false),
                    GraceSecondsRemaining = table.Column<int>(type: "integer", nullable: true),
                    UnlimitedMode = table.Column<bool>(type: "boolean", nullable: false),
                    UnlimitedModeByAdminName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    UnlimitedModeChangedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastHeartbeatAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManagedPcs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AccessRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PcId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    WindowsUserName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RequestedMinutes = table.Column<int>(type: "integer", nullable: false),
                    ApprovedMinutes = table.Column<int>(type: "integer", nullable: true),
                    UserNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ResolvedByAdminId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResolvedByAdminName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AdminNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ResolvedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccessRequests_ManagedPcs_PcId",
                        column: x => x.PcId,
                        principalTable: "ManagedPcs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PcId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ActorType = table.Column<int>(type: "integer", nullable: false),
                    ActorName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Details = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    TimestampUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuditLogs_ManagedPcs_PcId",
                        column: x => x.PcId,
                        principalTable: "ManagedPcs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ScheduleRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PcId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DayOfWeek = table.Column<int>(type: "integer", nullable: false),
                    IsAllowed = table.Column<bool>(type: "boolean", nullable: false),
                    AllowedStartTime = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    AllowedEndTime = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    DailyLimitMinutes = table.Column<int>(type: "integer", nullable: false),
                    RequireApprovalOnLogin = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduleRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScheduleRules_ManagedPcs_PcId",
                        column: x => x.PcId,
                        principalTable: "ManagedPcs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SessionUsageLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PcId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DateLocal = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    WindowsUserName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    TotalUsedMinutes = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SessionUsageLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SessionUsageLogs_ManagedPcs_PcId",
                        column: x => x.PcId,
                        principalTable: "ManagedPcs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccessRequests_PcId_Status_CreatedAtUtc",
                table: "AccessRequests",
                columns: new[] { "PcId", "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AdminUsers_DeviceIdentifier",
                table: "AdminUsers",
                column: "DeviceIdentifier");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_PcId_TimestampUtc",
                table: "AuditLogs",
                columns: new[] { "PcId", "TimestampUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_InviteCodes_Code",
                table: "InviteCodes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleRules_PcId_DayOfWeek",
                table: "ScheduleRules",
                columns: new[] { "PcId", "DayOfWeek" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SessionUsageLogs_PcId_DateLocal_WindowsUserName",
                table: "SessionUsageLogs",
                columns: new[] { "PcId", "DateLocal", "WindowsUserName" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccessRequests");

            migrationBuilder.DropTable(
                name: "AdminUsers");

            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.DropTable(
                name: "InviteCodes");

            migrationBuilder.DropTable(
                name: "ScheduleRules");

            migrationBuilder.DropTable(
                name: "SessionUsageLogs");

            migrationBuilder.DropTable(
                name: "ManagedPcs");
        }
    }
}
