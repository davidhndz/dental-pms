using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMaterialsAndTelemetry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_seen_at",
                table: "printer",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "loaded_resin_tag",
                table: "printer",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "tank_capacity_ml",
                table: "printer",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "tank_expires_on",
                table: "printer",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "tank_ml",
                table: "printer",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "telemetry_state",
                table: "printer",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "vat_life_prints",
                table: "printer",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "vat_print_count",
                table: "printer",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "resin_used_ml",
                table: "print_job",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "telemetry_at",
                table: "print_job",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "telemetry_progress",
                table: "print_job",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "lab_fee",
                table: "appliance_profile",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "resin_ml",
                table: "appliance_profile",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "printer_event",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    printer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    print_job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    severity = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    message = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_printer_event", x => x.id);
                    table.ForeignKey(
                        name: "FK_printer_event_print_job_print_job_id",
                        column: x => x.print_job_id,
                        principalTable: "print_job",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_printer_event_printer_printer_id",
                        column: x => x.printer_id,
                        principalTable: "printer",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "resin_type",
                columns: table => new
                {
                    tag = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    cost_per_ml = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    estimate = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resin_type", x => x.tag);
                });

            migrationBuilder.CreateTable(
                name: "resin_lot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    resin_tag = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    lot_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    volume_ml = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    remaining_ml = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resin_lot", x => x.id);
                    table.CheckConstraint("ck_resin_lot_volume", "remaining_ml >= 0 AND remaining_ml <= volume_ml");
                    table.ForeignKey(
                        name: "FK_resin_lot_resin_type_resin_tag",
                        column: x => x.resin_tag,
                        principalTable: "resin_type",
                        principalColumn: "tag",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_printer_event_at",
                table: "printer_event",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "IX_printer_event_print_job_id",
                table: "printer_event",
                column: "print_job_id");

            migrationBuilder.CreateIndex(
                name: "IX_printer_event_printer_id",
                table: "printer_event",
                column: "printer_id");

            migrationBuilder.CreateIndex(
                name: "IX_resin_lot_lot_code",
                table: "resin_lot",
                column: "lot_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_resin_lot_resin_tag",
                table: "resin_lot",
                column: "resin_tag");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "printer_event");

            migrationBuilder.DropTable(
                name: "resin_lot");

            migrationBuilder.DropTable(
                name: "resin_type");

            migrationBuilder.DropColumn(
                name: "last_seen_at",
                table: "printer");

            migrationBuilder.DropColumn(
                name: "loaded_resin_tag",
                table: "printer");

            migrationBuilder.DropColumn(
                name: "tank_capacity_ml",
                table: "printer");

            migrationBuilder.DropColumn(
                name: "tank_expires_on",
                table: "printer");

            migrationBuilder.DropColumn(
                name: "tank_ml",
                table: "printer");

            migrationBuilder.DropColumn(
                name: "telemetry_state",
                table: "printer");

            migrationBuilder.DropColumn(
                name: "vat_life_prints",
                table: "printer");

            migrationBuilder.DropColumn(
                name: "vat_print_count",
                table: "printer");

            migrationBuilder.DropColumn(
                name: "resin_used_ml",
                table: "print_job");

            migrationBuilder.DropColumn(
                name: "telemetry_at",
                table: "print_job");

            migrationBuilder.DropColumn(
                name: "telemetry_progress",
                table: "print_job");

            migrationBuilder.DropColumn(
                name: "lab_fee",
                table: "appliance_profile");

            migrationBuilder.DropColumn(
                name: "resin_ml",
                table: "appliance_profile");
        }
    }
}
