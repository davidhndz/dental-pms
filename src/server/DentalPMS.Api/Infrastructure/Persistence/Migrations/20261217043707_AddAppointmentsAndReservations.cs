using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAppointmentsAndReservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist");

            migrationBuilder.CreateTable(
                name: "appointment",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operatory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scheduled_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    scheduled_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actual_arrival = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actual_checkout = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancellation_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_appointment", x => x.id);
                    table.CheckConstraint("ck_appointment_interval", "scheduled_end > scheduled_start");
                    table.CheckConstraint("ck_appointment_status", "status IN ('Scheduled','CheckedIn','InTreatment','Completed','CheckedOut','Cancelled','NoShow')");
                    table.ForeignKey(
                        name: "FK_appointment_appointment_type_appointment_type_id",
                        column: x => x.appointment_type_id,
                        principalTable: "appointment_type",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_operatory_operatory_id",
                        column: x => x.operatory_id,
                        principalTable: "operatory",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_provider_provider_id",
                        column: x => x.provider_id,
                        principalTable: "provider",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "appointment_status_event",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    new_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    changed_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_appointment_status_event", x => x.id);
                    table.ForeignKey(
                        name: "FK_appointment_status_event_appointment_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_status_event_staff_changed_by_id",
                        column: x => x.changed_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "resource_reservation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    resource_id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resource_reservation", x => x.id);
                    table.CheckConstraint("ck_reservation_interval", "end_at > start_at");
                    table.ForeignKey(
                        name: "FK_resource_reservation_appointment_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_resource_reservation_schedulable_resource_resource_id",
                        column: x => x.resource_id,
                        principalTable: "schedulable_resource",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                ALTER TABLE resource_reservation
                ADD CONSTRAINT ex_resource_reservation_no_overlap
                EXCLUDE USING gist (
                    resource_id WITH =,
                    tstzrange(start_at, end_at, '[)') WITH &&
                )
                WHERE (released_at IS NULL);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_appointment_appointment_type_id",
                table: "appointment",
                column: "appointment_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_created_by_id",
                table: "appointment",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_operatory_id",
                table: "appointment",
                column: "operatory_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_patient_id_scheduled_start",
                table: "appointment",
                columns: new[] { "patient_id", "scheduled_start" });

            migrationBuilder.CreateIndex(
                name: "IX_appointment_provider_id_scheduled_start",
                table: "appointment",
                columns: new[] { "provider_id", "scheduled_start" });

            migrationBuilder.CreateIndex(
                name: "IX_appointment_scheduled_start",
                table: "appointment",
                column: "scheduled_start");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_status_scheduled_start",
                table: "appointment",
                columns: new[] { "status", "scheduled_start" });

            migrationBuilder.CreateIndex(
                name: "IX_appointment_updated_by_id",
                table: "appointment",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_status_event_appointment_id",
                table: "appointment_status_event",
                column: "appointment_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_status_event_changed_by_id",
                table: "appointment_status_event",
                column: "changed_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_resource_reservation_appointment_id",
                table: "resource_reservation",
                column: "appointment_id");

            migrationBuilder.CreateIndex(
                name: "IX_resource_reservation_resource_id",
                table: "resource_reservation",
                column: "resource_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "appointment_status_event");

            migrationBuilder.DropTable(
                name: "resource_reservation");

            migrationBuilder.DropTable(
                name: "appointment");
        }
    }
}
