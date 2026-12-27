using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DataGateMonitor.DataBase.Migrations
{
    /// <inheritdoc />
    public partial class AddClientDiagnostics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClientDiagnosticReports",
                schema: "xgb_dashopnvpn",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionSessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    AttemptId = table.Column<Guid>(type: "uuid", nullable: true),
                    SequenceNumber = table.Column<int>(type: "integer", nullable: true),
                    InstallationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UserId = table.Column<int>(type: "integer", nullable: true),
                    ServerId = table.Column<int>(type: "integer", nullable: true),
                    Platform = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ClientVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    BuildNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    OsVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Architecture = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    DeviceModel = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    EngineVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Protocol = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Transport = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SelectionMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    EventType = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    Severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    FailureStage = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    FailureReason = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    NativeErrorCode = table.Column<int>(type: "integer", nullable: true),
                    UserInitiated = table.Column<bool>(type: "boolean", nullable: true),
                    NetworkType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    InternetAvailable = table.Column<bool>(type: "boolean", nullable: true),
                    BackendAvailable = table.Column<bool>(type: "boolean", nullable: true),
                    NetworkChanged = table.Column<bool>(type: "boolean", nullable: true),
                    CountryCode = table.Column<string>(type: "character(2)", fixedLength: true, maxLength: 2, nullable: true),
                    Asn = table.Column<int>(type: "integer", nullable: true),
                    NetworkAttributionSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    NetworkAttributionConfidence = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Recovered = table.Column<bool>(type: "boolean", nullable: true),
                    SameServerAttempts = table.Column<int>(type: "integer", nullable: true),
                    AlternativeServerAttempts = table.Column<int>(type: "integer", nullable: true),
                    OriginalServerId = table.Column<int>(type: "integer", nullable: true),
                    NewServerId = table.Column<int>(type: "integer", nullable: true),
                    RecoveryDurationMs = table.Column<long>(type: "bigint", nullable: true),
                    ConnectedDurationMs = table.Column<long>(type: "bigint", nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SchemaVersion = table.Column<short>(type: "smallint", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientDiagnosticReports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ClientDiagnosticServerAvailabilitySnapshots",
                schema: "xgb_dashopnvpn",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    VpnServerId = table.Column<int>(type: "integer", nullable: false),
                    ObservedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsOnline = table.Column<bool>(type: "boolean", nullable: false),
                    MonitoringEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    ProbeAvailable = table.Column<bool>(type: "boolean", nullable: false),
                    ProbeCheckedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientDiagnosticServerAvailabilitySnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ClientConnectionAttempts",
                schema: "xgb_dashopnvpn",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReportRowId = table.Column<long>(type: "bigint", nullable: false),
                    AttemptId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConnectionSessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Ordinal = table.Column<short>(type: "smallint", nullable: false),
                    ServerId = table.Column<int>(type: "integer", nullable: true),
                    Protocol = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Transport = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Stage = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    Result = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Reason = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    DurationMs = table.Column<long>(type: "bigint", nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClientConnectionAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClientConnectionAttempts_ClientDiagnosticReports_ReportRowId",
                        column: x => x.ReportRowId,
                        principalSchema: "xgb_dashopnvpn",
                        principalTable: "ClientDiagnosticReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClientConnectionAttempts_AttemptId",
                schema: "xgb_dashopnvpn",
                table: "ClientConnectionAttempts",
                column: "AttemptId",
                unique: true,
                filter: "\"AttemptId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClientConnectionAttempts_ReceivedAtUtc",
                schema: "xgb_dashopnvpn",
                table: "ClientConnectionAttempts",
                column: "ReceivedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ClientConnectionAttempts_ReportRowId",
                schema: "xgb_dashopnvpn",
                table: "ClientConnectionAttempts",
                column: "ReportRowId");

            migrationBuilder.CreateIndex(
                name: "IX_ClientConnectionAttempts_ServerId_OccurredAtUtc",
                schema: "xgb_dashopnvpn",
                table: "ClientConnectionAttempts",
                columns: new[] { "ServerId", "OccurredAtUtc" },
                filter: "\"ServerId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticReports_ConnectionSessionId_SequenceNumber",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticReports",
                columns: new[] { "ConnectionSessionId", "SequenceNumber" },
                filter: "\"ConnectionSessionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticReports_EventType_OccurredAtUtc",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticReports",
                columns: new[] { "EventType", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticReports_FailureReason_OccurredAtUtc",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticReports",
                columns: new[] { "FailureReason", "OccurredAtUtc" },
                filter: "\"FailureReason\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticReports_Platform_ClientVersion_OccurredAtUtc",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticReports",
                columns: new[] { "Platform", "ClientVersion", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticReports_ReceivedAtUtc",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticReports",
                column: "ReceivedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticReports_ReportId",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticReports",
                column: "ReportId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticReports_ServerId_OccurredAtUtc",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticReports",
                columns: new[] { "ServerId", "OccurredAtUtc" },
                filter: "\"ServerId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticServerAvailabilitySnapshots_ObservedAtUtc",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticServerAvailabilitySnapshots",
                column: "ObservedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ClientDiagnosticServerAvailabilitySnapshots_VpnServerId_Obs~",
                schema: "xgb_dashopnvpn",
                table: "ClientDiagnosticServerAvailabilitySnapshots",
                columns: new[] { "VpnServerId", "ObservedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClientConnectionAttempts",
                schema: "xgb_dashopnvpn");

            migrationBuilder.DropTable(
                name: "ClientDiagnosticServerAvailabilitySnapshots",
                schema: "xgb_dashopnvpn");

            migrationBuilder.DropTable(
                name: "ClientDiagnosticReports",
                schema: "xgb_dashopnvpn");
        }
    }
}
