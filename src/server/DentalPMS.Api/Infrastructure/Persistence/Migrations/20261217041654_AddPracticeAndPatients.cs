using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPracticeAndPatients : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "created_at",
                table: "staff",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AddColumn<Guid>(
                name: "created_by_id",
                table: "staff",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at",
                table: "staff",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "CURRENT_TIMESTAMP");

            migrationBuilder.AddColumn<Guid>(
                name: "updated_by_id",
                table: "staff",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "version",
                table: "staff",
                type: "uuid",
                nullable: false,
                defaultValueSql: "gen_random_uuid()");

            migrationBuilder.CreateTable(
                name: "appointment_type",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    default_duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_appointment_type", x => x.id);
                    table.CheckConstraint("ck_appointment_type_duration", "default_duration_minutes BETWEEN 1 AND 1440");
                    table.ForeignKey(
                        name: "FK_appointment_type_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_type_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "operatory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_operatory", x => x.id);
                    table.ForeignKey(
                        name: "FK_operatory_schedulable_resource_resource_id",
                        column: x => x.resource_id,
                        principalTable: "schedulable_resource",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_operatory_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_operatory_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "practice",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    timezone = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_practice", x => x.id);
                    table.CheckConstraint("ck_practice_singleton", "id = 1");
                    table.ForeignKey(
                        name: "FK_practice_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_practice_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "procedure_catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    requires_tooth = table.Column<bool>(type: "boolean", nullable: false),
                    requires_surface = table.Column<bool>(type: "boolean", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_procedure_catalog", x => x.id);
                    table.CheckConstraint("ck_procedure_duration", "duration_minutes BETWEEN 1 AND 1440");
                    table.CheckConstraint("ck_procedure_fee", "fee >= 0");
                    table.CheckConstraint("ck_procedure_surface", "NOT requires_surface OR requires_tooth");
                    table.ForeignKey(
                        name: "FK_procedure_catalog_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_procedure_catalog_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "provider",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    staff_id = table.Column<Guid>(type: "uuid", nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_provider", x => x.id);
                    table.ForeignKey(
                        name: "FK_provider_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_provider_staff_staff_id",
                        column: x => x.staff_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_provider_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "resource_availability",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day_of_week = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false),
                    local_start = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    local_end = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resource_availability", x => x.id);
                    table.CheckConstraint("ck_resource_availability_interval", "local_end > local_start");
                    table.ForeignKey(
                        name: "FK_resource_availability_schedulable_resource_resource_id",
                        column: x => x.resource_id,
                        principalTable: "schedulable_resource",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "resource_unavailability",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resource_unavailability", x => x.id);
                    table.CheckConstraint("ck_resource_unavailability_interval", "end_at > start_at");
                    table.ForeignKey(
                        name: "FK_resource_unavailability_schedulable_resource_resource_id",
                        column: x => x.resource_id,
                        principalTable: "schedulable_resource",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "practice_hours",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    practice_id = table.Column<int>(type: "integer", nullable: false),
                    day_of_week = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false),
                    local_start = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    local_end = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_practice_hours", x => x.id);
                    table.CheckConstraint("ck_practice_hours_interval", "local_end > local_start");
                    table.ForeignKey(
                        name: "FK_practice_hours_practice_practice_id",
                        column: x => x.practice_id,
                        principalTable: "practice",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "patient",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    search_name = table.Column<string>(type: "character varying(220)", maxLength: 220, nullable: false),
                    birth_date = table.Column<DateOnly>(type: "date", nullable: false),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    responsible_party = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    primary_provider_id = table.Column<Guid>(type: "uuid", nullable: true),
                    insurance_carrier = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    insurance_member_reference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patient", x => x.id);
                    table.ForeignKey(
                        name: "FK_patient_provider_primary_provider_id",
                        column: x => x.primary_provider_id,
                        principalTable: "provider",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_schedulable_resource_resource_id",
                        column: x => x.resource_id,
                        principalTable: "schedulable_resource",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "medical_history_entry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    supersedes_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_by_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_medical_history_entry", x => x.id);
                    table.CheckConstraint("ck_medical_history_type", "type IN ('Condition','Allergy','Medication','Alert')");
                    table.ForeignKey(
                        name: "FK_medical_history_entry_medical_history_entry_supersedes_id",
                        column: x => x.supersedes_id,
                        principalTable: "medical_history_entry",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_medical_history_entry_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_medical_history_entry_staff_author_id",
                        column: x => x.author_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_medical_history_entry_staff_reviewed_by_id",
                        column: x => x.reviewed_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                INSERT INTO practice (id, name, timezone)
                VALUES (1, 'Dental Practice', 'America/Los_Angeles');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_staff_created_by_id",
                table: "staff",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_staff_updated_by_id",
                table: "staff",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_type_created_by_id",
                table: "appointment_type",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_type_updated_by_id",
                table: "appointment_type",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_medical_history_entry_author_id",
                table: "medical_history_entry",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "IX_medical_history_entry_patient_id_recorded_at",
                table: "medical_history_entry",
                columns: new[] { "patient_id", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "IX_medical_history_entry_reviewed_by_id",
                table: "medical_history_entry",
                column: "reviewed_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_medical_history_supersedes",
                table: "medical_history_entry",
                column: "supersedes_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_operatory_created_by_id",
                table: "operatory",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_operatory_resource_id",
                table: "operatory",
                column: "resource_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_operatory_updated_by_id",
                table: "operatory",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_created_by_id",
                table: "patient",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_last_name_first_name_id",
                table: "patient",
                columns: new[] { "last_name", "first_name", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_patient_primary_provider_id",
                table: "patient",
                column: "primary_provider_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_resource_id",
                table: "patient",
                column: "resource_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_patient_search_name",
                table: "patient",
                column: "search_name");

            migrationBuilder.CreateIndex(
                name: "IX_patient_updated_by_id",
                table: "patient",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_patient_number",
                table: "patient",
                column: "patient_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_practice_created_by_id",
                table: "practice",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_practice_updated_by_id",
                table: "practice",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_practice_hours_practice_id",
                table: "practice_hours",
                column: "practice_id");

            migrationBuilder.CreateIndex(
                name: "IX_procedure_catalog_created_by_id",
                table: "procedure_catalog",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_procedure_catalog_updated_by_id",
                table: "procedure_catalog",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_procedure_code",
                table: "procedure_catalog",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_provider_created_by_id",
                table: "provider",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_provider_staff_id",
                table: "provider",
                column: "staff_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_provider_updated_by_id",
                table: "provider",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_resource_availability_resource_id",
                table: "resource_availability",
                column: "resource_id");

            migrationBuilder.CreateIndex(
                name: "IX_resource_unavailability_resource_id_start_at",
                table: "resource_unavailability",
                columns: new[] { "resource_id", "start_at" });

            migrationBuilder.AddForeignKey(
                name: "FK_staff_staff_created_by_id",
                table: "staff",
                column: "created_by_id",
                principalTable: "staff",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_staff_staff_updated_by_id",
                table: "staff",
                column: "updated_by_id",
                principalTable: "staff",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_staff_staff_created_by_id",
                table: "staff");

            migrationBuilder.DropForeignKey(
                name: "FK_staff_staff_updated_by_id",
                table: "staff");

            migrationBuilder.DropTable(
                name: "appointment_type");

            migrationBuilder.DropTable(
                name: "medical_history_entry");

            migrationBuilder.DropTable(
                name: "operatory");

            migrationBuilder.DropTable(
                name: "practice_hours");

            migrationBuilder.DropTable(
                name: "procedure_catalog");

            migrationBuilder.DropTable(
                name: "resource_availability");

            migrationBuilder.DropTable(
                name: "resource_unavailability");

            migrationBuilder.DropTable(
                name: "patient");

            migrationBuilder.DropTable(
                name: "practice");

            migrationBuilder.DropTable(
                name: "provider");

            migrationBuilder.DropIndex(
                name: "IX_staff_created_by_id",
                table: "staff");

            migrationBuilder.DropIndex(
                name: "IX_staff_updated_by_id",
                table: "staff");

            migrationBuilder.DropColumn(
                name: "created_at",
                table: "staff");

            migrationBuilder.DropColumn(
                name: "created_by_id",
                table: "staff");

            migrationBuilder.DropColumn(
                name: "updated_at",
                table: "staff");

            migrationBuilder.DropColumn(
                name: "updated_by_id",
                table: "staff");

            migrationBuilder.DropColumn(
                name: "version",
                table: "staff");
        }
    }
}
