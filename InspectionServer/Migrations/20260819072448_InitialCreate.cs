using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InspectionServer.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "agent_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    machine_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    request_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: true),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_polled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_requests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "hourly_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    period_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    machine_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_registered = table.Column<bool>(type: "boolean", nullable: false),
                    class_count = table.Column<string>(type: "jsonb", nullable: true),
                    cluster = table.Column<string>(type: "jsonb", nullable: true),
                    raw_payload = table.Column<string>(type: "jsonb", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_hourly_reports", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "machine_snapshots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    snapshot_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    machine_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_registered = table.Column<bool>(type: "boolean", nullable: false),
                    class_count = table.Column<string>(type: "jsonb", nullable: true),
                    cluster = table.Column<string>(type: "jsonb", nullable: true),
                    raw_payload = table.Column<string>(type: "jsonb", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_machine_snapshots", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "machines",
                columns: table => new
                {
                    machine_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_machines", x => x.machine_id);
                });

            migrationBuilder.CreateTable(
                name: "model_change_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    change_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    machine_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_registered = table.Column<bool>(type: "boolean", nullable: false),
                    class_count = table.Column<string>(type: "jsonb", nullable: true),
                    cluster = table.Column<string>(type: "jsonb", nullable: true),
                    raw_payload = table.Column<string>(type: "jsonb", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_model_change_reports", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_agent_requests_machine_id_status",
                table: "agent_requests",
                columns: new[] { "machine_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_hourly_reports_machine_id_period_start_period_end",
                table: "hourly_reports",
                columns: new[] { "machine_id", "period_start", "period_end" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_hourly_reports_received_at",
                table: "hourly_reports",
                column: "received_at");

            migrationBuilder.CreateIndex(
                name: "IX_machine_snapshots_machine_id_snapshot_time",
                table: "machine_snapshots",
                columns: new[] { "machine_id", "snapshot_time" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_machine_snapshots_received_at",
                table: "machine_snapshots",
                column: "received_at");

            migrationBuilder.CreateIndex(
                name: "IX_model_change_reports_machine_id_change_time_model",
                table: "model_change_reports",
                columns: new[] { "machine_id", "change_time", "model" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_model_change_reports_received_at",
                table: "model_change_reports",
                column: "received_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agent_requests");

            migrationBuilder.DropTable(
                name: "hourly_reports");

            migrationBuilder.DropTable(
                name: "machine_snapshots");

            migrationBuilder.DropTable(
                name: "machines");

            migrationBuilder.DropTable(
                name: "model_change_reports");
        }
    }
}
