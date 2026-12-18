using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApplianceOrdering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "scan_id",
                table: "fabrication_requirement",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "appliance_profile",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    material = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    compatibility_tag = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    setup_minutes = table.Column<int>(type: "integer", nullable: false),
                    print_minutes = table.Column<int>(type: "integer", nullable: false),
                    unload_minutes = table.Column<int>(type: "integer", nullable: false),
                    post_process_minutes = table.Column<int>(type: "integer", nullable: false),
                    delivery_appointment_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_buffer_minutes = table.Column<int>(type: "integer", nullable: false),
                    needs_design = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_appliance_profile", x => x.id);
                    table.CheckConstraint("ck_appliance_profile_buffer", "delivery_buffer_minutes BETWEEN 0 AND 1440");
                    table.CheckConstraint("ck_appliance_profile_minutes", "setup_minutes BETWEEN 1 AND 1440 AND print_minutes BETWEEN 1 AND 1440 AND unload_minutes BETWEEN 1 AND 1440 AND post_process_minutes BETWEEN 1 AND 1440");
                    table.ForeignKey(
                        name: "FK_appliance_profile_appointment_type_delivery_appointment_typ~",
                        column: x => x.delivery_appointment_type_id,
                        principalTable: "appointment_type",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appliance_profile_procedure_catalog_id",
                        column: x => x.id,
                        principalTable: "procedure_catalog",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appliance_profile_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appliance_profile_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "patient_scan",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    format = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    uploaded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patient_scan", x => x.id);
                    table.CheckConstraint("ck_patient_scan_size", "size_bytes BETWEEN 1 AND 52428800");
                    table.ForeignKey(
                        name: "FK_patient_scan_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_scan_staff_uploaded_by_id",
                        column: x => x.uploaded_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_fabrication_requirement_scan_id",
                table: "fabrication_requirement",
                column: "scan_id");

            migrationBuilder.CreateIndex(
                name: "IX_appliance_profile_created_by_id",
                table: "appliance_profile",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_appliance_profile_delivery_appointment_type_id",
                table: "appliance_profile",
                column: "delivery_appointment_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_appliance_profile_updated_by_id",
                table: "appliance_profile",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_scan_patient_id",
                table: "patient_scan",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_scan_uploaded_by_id",
                table: "patient_scan",
                column: "uploaded_by_id");

            migrationBuilder.AddForeignKey(
                name: "FK_fabrication_requirement_patient_scan_scan_id",
                table: "fabrication_requirement",
                column: "scan_id",
                principalTable: "patient_scan",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_fabrication_requirement_patient_scan_scan_id",
                table: "fabrication_requirement");

            migrationBuilder.DropTable(
                name: "appliance_profile");

            migrationBuilder.DropTable(
                name: "patient_scan");

            migrationBuilder.DropIndex(
                name: "IX_fabrication_requirement_scan_id",
                table: "fabrication_requirement");

            migrationBuilder.DropColumn(
                name: "scan_id",
                table: "fabrication_requirement");
        }
    }
}
