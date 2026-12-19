using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InsuranceCoverage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "insurance_carrier",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payer_id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_insurance_carrier", x => x.id);
                    table.ForeignKey(
                        name: "FK_insurance_carrier_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_insurance_carrier_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "insurance_plan",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    carrier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    group_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    annual_maximum = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    deductible = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    preventive_percent = table.Column<int>(type: "integer", nullable: false),
                    basic_percent = table.Column<int>(type: "integer", nullable: false),
                    major_percent = table.Column<int>(type: "integer", nullable: false),
                    fee_schedule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    frequency_limits = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_insurance_plan", x => x.id);
                    table.CheckConstraint("ck_insurance_plan_amounts", "annual_maximum >= 0 AND deductible >= 0");
                    table.CheckConstraint("ck_insurance_plan_percent", "preventive_percent BETWEEN 0 AND 100 AND basic_percent BETWEEN 0 AND 100 AND major_percent BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "FK_insurance_plan_fee_schedule_fee_schedule_id",
                        column: x => x.fee_schedule_id,
                        principalTable: "fee_schedule",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_insurance_plan_insurance_carrier_carrier_id",
                        column: x => x.carrier_id,
                        principalTable: "insurance_carrier",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_insurance_plan_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_insurance_plan_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "patient_coverage",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rank = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    relationship = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    subscriber_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    subscriber_birth_date = table.Column<DateOnly>(type: "date", nullable: true),
                    member_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: true),
                    used_this_year = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    deductible_met = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patient_coverage", x => x.id);
                    table.CheckConstraint("ck_patient_coverage_amounts", "used_this_year >= 0 AND deductible_met >= 0");
                    table.ForeignKey(
                        name: "FK_patient_coverage_insurance_plan_plan_id",
                        column: x => x.plan_id,
                        principalTable: "insurance_plan",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_coverage_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_coverage_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_coverage_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_insurance_carrier_created_by_id",
                table: "insurance_carrier",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_insurance_carrier_updated_by_id",
                table: "insurance_carrier",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_insurance_carrier_name",
                table: "insurance_carrier",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_insurance_plan_created_by_id",
                table: "insurance_plan",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_insurance_plan_fee_schedule_id",
                table: "insurance_plan",
                column: "fee_schedule_id");

            migrationBuilder.CreateIndex(
                name: "IX_insurance_plan_updated_by_id",
                table: "insurance_plan",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_insurance_plan_name",
                table: "insurance_plan",
                columns: new[] { "carrier_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_patient_coverage_created_by_id",
                table: "patient_coverage",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_coverage_plan_id",
                table: "patient_coverage",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_coverage_updated_by_id",
                table: "patient_coverage",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_patient_coverage_current_rank",
                table: "patient_coverage",
                columns: new[] { "patient_id", "rank" },
                unique: true,
                filter: "ended_at IS NULL");

            // Carry the old per-patient demo benefits over as plans and primary coverage, then drop the old table.
            migrationBuilder.Sql("""
                INSERT INTO insurance_carrier (id, name, active)
                SELECT gen_random_uuid(), 'Demo benefits', true WHERE EXISTS (SELECT 1 FROM patient_benefit_plan);

                INSERT INTO insurance_plan (id, carrier_id, name, annual_maximum, deductible, preventive_percent, basic_percent,
                    major_percent, active, frequency_limits)
                SELECT gen_random_uuid(), c.id,
                    format('Max %s, deductible %s, %s/%s/%s', b.annual_maximum, b.deductible, b.preventive_percent,
                        b.basic_percent, b.major_percent),
                    b.annual_maximum, b.deductible, b.preventive_percent, b.basic_percent, b.major_percent, true, '[]'::jsonb
                FROM (SELECT DISTINCT annual_maximum, deductible, preventive_percent, basic_percent, major_percent
                      FROM patient_benefit_plan) b
                CROSS JOIN (SELECT id FROM insurance_carrier WHERE name = 'Demo benefits') c;

                INSERT INTO patient_coverage (id, patient_id, plan_id, rank, relationship, subscriber_name, subscriber_birth_date,
                    member_id, used_this_year, deductible_met)
                SELECT gen_random_uuid(), b.patient_id, p.id, 'Primary', 'Self', pa.first_name || ' ' || pa.last_name,
                    pa.birth_date, 'MIGRATED', LEAST(b.used_this_year, b.annual_maximum), LEAST(b.deductible_met, b.deductible)
                FROM patient_benefit_plan b
                JOIN patient pa ON pa.id = b.patient_id
                JOIN insurance_carrier c ON c.name = 'Demo benefits'
                JOIN insurance_plan p ON p.carrier_id = c.id AND p.annual_maximum = b.annual_maximum
                    AND p.deductible = b.deductible AND p.preventive_percent = b.preventive_percent
                    AND p.basic_percent = b.basic_percent AND p.major_percent = b.major_percent;
                """);

            migrationBuilder.DropTable(
                name: "patient_benefit_plan");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "patient_coverage");

            migrationBuilder.DropTable(
                name: "insurance_plan");

            migrationBuilder.DropTable(
                name: "insurance_carrier");

            migrationBuilder.CreateTable(
                name: "patient_benefit_plan",
                columns: table => new
                {
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    annual_maximum = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    basic_percent = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    deductible = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    deductible_met = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    major_percent = table.Column<int>(type: "integer", nullable: false),
                    preventive_percent = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    used_this_year = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patient_benefit_plan", x => x.patient_id);
                    table.CheckConstraint("ck_benefit_amounts", "annual_maximum >= 0 AND used_this_year >= 0 AND deductible >= 0 AND deductible_met >= 0");
                    table.CheckConstraint("ck_benefit_percent", "preventive_percent BETWEEN 0 AND 100 AND basic_percent BETWEEN 0 AND 100 AND major_percent BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "FK_patient_benefit_plan_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_benefit_plan_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_benefit_plan_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_patient_benefit_plan_created_by_id",
                table: "patient_benefit_plan",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_benefit_plan_updated_by_id",
                table: "patient_benefit_plan",
                column: "updated_by_id");
        }
    }
}
