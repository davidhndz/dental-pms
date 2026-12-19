using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CdtCodesAndFeeSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "procedure_code",
                table: "treatment_item",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "fee_schedule_id",
                table: "patient",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "procedure_code",
                table: "completed_procedure",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "fee_schedule",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_schedule", x => x.id);
                    table.ForeignKey(
                        name: "FK_fee_schedule_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fee_schedule_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "fee_schedule_entry",
                columns: table => new
                {
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    procedure_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_schedule_entry", x => new { x.schedule_id, x.procedure_id });
                    table.CheckConstraint("ck_fee_schedule_fee", "fee >= 0");
                    table.ForeignKey(
                        name: "FK_fee_schedule_entry_fee_schedule_schedule_id",
                        column: x => x.schedule_id,
                        principalTable: "fee_schedule",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_fee_schedule_entry_procedure_catalog_procedure_id",
                        column: x => x.procedure_id,
                        principalTable: "procedure_catalog",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_patient_fee_schedule_id",
                table: "patient",
                column: "fee_schedule_id");

            migrationBuilder.CreateIndex(
                name: "IX_fee_schedule_created_by_id",
                table: "fee_schedule",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_fee_schedule_updated_by_id",
                table: "fee_schedule",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_fee_schedule_name",
                table: "fee_schedule",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_fee_schedule_entry_procedure_id",
                table: "fee_schedule_entry",
                column: "procedure_id");

            migrationBuilder.AddForeignKey(
                name: "FK_patient_fee_schedule_fee_schedule_id",
                table: "patient",
                column: "fee_schedule_id",
                principalTable: "fee_schedule",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Re-code the demo catalog's short codes to CDT codes. A code already taken is left alone (codes are unique).
            foreach (var (from, to) in new[]
            {
                ("EXAM", "D0150"), ("RECALL", "D0120"), ("CLEAN", "D1110"), ("FILL", "D2391"), ("CROWN", "D2750"),
                ("EXT", "D7140"), ("GUARD", "D9944"), ("REVIEW", "D0171"), ("SPORT", "D9941"), ("RETAIN", "D8680"),
                ("MODEL", "D0470"), ("SGUIDE", "D6190"), ("CBRIDGE", "D2740"), ("DENTURE", "D5110")
            })
            {
                migrationBuilder.Sql($"""
                    UPDATE procedure_catalog SET code = '{to}'
                    WHERE code = '{from}' AND NOT EXISTS (SELECT 1 FROM procedure_catalog WHERE code = '{to}');
                    """);
            }

            migrationBuilder.Sql("""
                UPDATE procedure_catalog SET name = 'Lab crown (porcelain fused to metal)' WHERE code = 'D2750' AND name = 'Crown';
                UPDATE treatment_item t SET procedure_code = p.code FROM procedure_catalog p WHERE p.id = t.catalog_id;
                UPDATE completed_procedure c SET procedure_code = p.code FROM procedure_catalog p WHERE p.id = c.catalog_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_patient_fee_schedule_fee_schedule_id",
                table: "patient");

            migrationBuilder.DropTable(
                name: "fee_schedule_entry");

            migrationBuilder.DropTable(
                name: "fee_schedule");

            migrationBuilder.DropIndex(
                name: "IX_patient_fee_schedule_id",
                table: "patient");

            migrationBuilder.DropColumn(
                name: "procedure_code",
                table: "treatment_item");

            migrationBuilder.DropColumn(
                name: "fee_schedule_id",
                table: "patient");

            migrationBuilder.DropColumn(
                name: "procedure_code",
                table: "completed_procedure");
        }
    }
}
