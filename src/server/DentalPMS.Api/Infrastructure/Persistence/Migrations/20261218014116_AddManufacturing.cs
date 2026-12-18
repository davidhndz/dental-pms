using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddManufacturing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_schedulable_resource_type",
                table: "schedulable_resource");

            migrationBuilder.AlterColumn<Guid>(
                name: "appointment_id",
                table: "resource_reservation",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "print_job_id",
                table: "resource_reservation",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "production_task_id",
                table: "resource_reservation",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "fabrication_requirement",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    treatment_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_appointment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    required_by = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    input_ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    input_ready_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    compatibility_tag = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fabrication_requirement", x => x.id);
                    table.ForeignKey(
                        name: "FK_fabrication_requirement_appointment_delivery_appointment_id",
                        column: x => x.delivery_appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fabrication_requirement_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fabrication_requirement_staff_input_ready_by_id",
                        column: x => x.input_ready_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fabrication_requirement_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fabrication_requirement_treatment_item_treatment_item_id",
                        column: x => x.treatment_item_id,
                        principalTable: "treatment_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "post_processing_station",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_processing_station", x => x.id);
                    table.ForeignKey(
                        name: "FK_post_processing_station_schedulable_resource_resource_id",
                        column: x => x.resource_id,
                        principalTable: "schedulable_resource",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "printer",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    compatibility_tags = table.Column<string[]>(type: "text[]", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_printer", x => x.id);
                    table.ForeignKey(
                        name: "FK_printer_schedulable_resource_resource_id",
                        column: x => x.resource_id,
                        principalTable: "schedulable_resource",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "staff_qualification",
                columns: table => new
                {
                    staff_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    compatibility_tag = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_staff_qualification", x => new { x.staff_id, x.task_type, x.compatibility_tag });
                    table.ForeignKey(
                        name: "FK_staff_qualification_staff_staff_id",
                        column: x => x.staff_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "print_job",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fabrication_requirement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempt_number = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    printer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    setup_minutes = table.Column<int>(type: "integer", nullable: false),
                    print_minutes = table.Column<int>(type: "integer", nullable: false),
                    unload_minutes = table.Column<int>(type: "integer", nullable: false),
                    post_process_minutes = table.Column<int>(type: "integer", nullable: false),
                    planned_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    predicted_ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_setup_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_print_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_print_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_release_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    outcome_reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_print_job", x => x.id);
                    table.ForeignKey(
                        name: "FK_print_job_fabrication_requirement_fabrication_requirement_id",
                        column: x => x.fabrication_requirement_id,
                        principalTable: "fabrication_requirement",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_print_job_printer_printer_id",
                        column: x => x.printer_id,
                        principalTable: "printer",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_print_job_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_print_job_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "production_task",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    print_job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    staff_id = table.Column<Guid>(type: "uuid", nullable: false),
                    station_id = table.Column<Guid>(type: "uuid", nullable: true),
                    planned_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    planned_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actual_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_production_task", x => x.id);
                    table.ForeignKey(
                        name: "FK_production_task_post_processing_station_station_id",
                        column: x => x.station_id,
                        principalTable: "post_processing_station",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_production_task_print_job_print_job_id",
                        column: x => x.print_job_id,
                        principalTable: "print_job",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_production_task_staff_staff_id",
                        column: x => x.staff_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_schedulable_resource_type",
                table: "schedulable_resource",
                sql: "type IN ('Staff', 'Patient', 'Operatory', 'Printer', 'PostProcessingStation')");

            migrationBuilder.CreateIndex(
                name: "IX_resource_reservation_print_job_id",
                table: "resource_reservation",
                column: "print_job_id");

            migrationBuilder.CreateIndex(
                name: "IX_resource_reservation_production_task_id",
                table: "resource_reservation",
                column: "production_task_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reservation_one_owner",
                table: "resource_reservation",
                sql: "num_nonnulls(appointment_id, print_job_id, production_task_id) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_fabrication_requirement_created_by_id",
                table: "fabrication_requirement",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_fabrication_requirement_delivery_appointment_id",
                table: "fabrication_requirement",
                column: "delivery_appointment_id");

            migrationBuilder.CreateIndex(
                name: "IX_fabrication_requirement_input_ready_by_id",
                table: "fabrication_requirement",
                column: "input_ready_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_fabrication_requirement_treatment_item_id",
                table: "fabrication_requirement",
                column: "treatment_item_id");

            migrationBuilder.CreateIndex(
                name: "IX_fabrication_requirement_updated_by_id",
                table: "fabrication_requirement",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_post_processing_station_resource_id",
                table: "post_processing_station",
                column: "resource_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_print_job_created_by_id",
                table: "print_job",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_print_job_fabrication_requirement_id_attempt_number",
                table: "print_job",
                columns: new[] { "fabrication_requirement_id", "attempt_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_print_job_updated_by_id",
                table: "print_job",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_print_job_occupied_printer",
                table: "print_job",
                column: "printer_id",
                unique: true,
                filter: "actual_setup_at IS NOT NULL AND actual_release_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_printer_resource_id",
                table: "printer",
                column: "resource_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_production_task_print_job_id",
                table: "production_task",
                column: "print_job_id");

            migrationBuilder.CreateIndex(
                name: "IX_production_task_staff_id",
                table: "production_task",
                column: "staff_id");

            migrationBuilder.CreateIndex(
                name: "IX_production_task_station_id",
                table: "production_task",
                column: "station_id");

            migrationBuilder.AddForeignKey(
                name: "FK_resource_reservation_print_job_print_job_id",
                table: "resource_reservation",
                column: "print_job_id",
                principalTable: "print_job",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_resource_reservation_production_task_production_task_id",
                table: "resource_reservation",
                column: "production_task_id",
                principalTable: "production_task",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM schedulable_resource WHERE type IN ('Printer', 'PostProcessingStation'))
                        OR EXISTS (SELECT 1 FROM fabrication_requirement)
                        OR EXISTS (SELECT 1 FROM staff_qualification)
                        OR EXISTS (SELECT 1 FROM resource_reservation WHERE appointment_id IS NULL) THEN
                        RAISE EXCEPTION 'Export and remove manufacturing records before reverting this migration.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_resource_reservation_print_job_print_job_id",
                table: "resource_reservation");

            migrationBuilder.DropForeignKey(
                name: "FK_resource_reservation_production_task_production_task_id",
                table: "resource_reservation");

            migrationBuilder.DropTable(
                name: "production_task");

            migrationBuilder.DropTable(
                name: "staff_qualification");

            migrationBuilder.DropTable(
                name: "post_processing_station");

            migrationBuilder.DropTable(
                name: "print_job");

            migrationBuilder.DropTable(
                name: "fabrication_requirement");

            migrationBuilder.DropTable(
                name: "printer");

            migrationBuilder.DropCheckConstraint(
                name: "ck_schedulable_resource_type",
                table: "schedulable_resource");

            migrationBuilder.DropIndex(
                name: "IX_resource_reservation_print_job_id",
                table: "resource_reservation");

            migrationBuilder.DropIndex(
                name: "IX_resource_reservation_production_task_id",
                table: "resource_reservation");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reservation_one_owner",
                table: "resource_reservation");

            migrationBuilder.DropColumn(
                name: "print_job_id",
                table: "resource_reservation");

            migrationBuilder.DropColumn(
                name: "production_task_id",
                table: "resource_reservation");

            migrationBuilder.AlterColumn<Guid>(
                name: "appointment_id",
                table: "resource_reservation",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_schedulable_resource_type",
                table: "schedulable_resource",
                sql: "type IN ('Staff', 'Patient', 'Operatory')");
        }
    }
}
