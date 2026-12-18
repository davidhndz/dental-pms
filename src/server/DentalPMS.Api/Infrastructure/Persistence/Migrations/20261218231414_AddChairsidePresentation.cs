using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddChairsidePresentation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "arch",
                table: "patient_scan",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "agent_run",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    purpose = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    provider = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    trace = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_run", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "case_presentation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    content = table.Column<string>(type: "jsonb", nullable: false),
                    choices = table.Column<string>(type: "jsonb", nullable: true),
                    signature_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    signature = table.Column<byte[]>(type: "bytea", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_case_presentation", x => x.id);
                    table.CheckConstraint("ck_case_presentation_status", "status IN ('Draft','Presented','Accepted','Declined')");
                    table.ForeignKey(
                        name: "FK_case_presentation_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_case_presentation_patient_scan_scan_id",
                        column: x => x.scan_id,
                        principalTable: "patient_scan",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_case_presentation_staff_author_id",
                        column: x => x.author_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_case_presentation_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_case_presentation_staff_decided_by_id",
                        column: x => x.decided_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_case_presentation_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "patient_benefit_plan",
                columns: table => new
                {
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    annual_maximum = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    used_this_year = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    deductible = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    deductible_met = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    preventive_percent = table.Column<int>(type: "integer", nullable: false),
                    basic_percent = table.Column<int>(type: "integer", nullable: false),
                    major_percent = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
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

            migrationBuilder.CreateTable(
                name: "scan_marker",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    finding_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tooth_number = table.Column<int>(type: "integer", nullable: false),
                    x = table.Column<double>(type: "double precision", nullable: false),
                    y = table.Column<double>(type: "double precision", nullable: false),
                    z = table.Column<double>(type: "double precision", nullable: false),
                    normal_x = table.Column<double>(type: "double precision", nullable: false),
                    normal_y = table.Column<double>(type: "double precision", nullable: false),
                    normal_z = table.Column<double>(type: "double precision", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scan_marker", x => x.id);
                    table.CheckConstraint("ck_scan_marker_tooth", "tooth_number BETWEEN 1 AND 32");
                    table.ForeignKey(
                        name: "FK_scan_marker_patient_scan_scan_id",
                        column: x => x.scan_id,
                        principalTable: "patient_scan",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_scan_marker_staff_author_id",
                        column: x => x.author_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_scan_marker_tooth_finding_finding_id",
                        column: x => x.finding_id,
                        principalTable: "tooth_finding",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_patient_scan_arch",
                table: "patient_scan",
                sql: "arch IS NULL OR arch IN ('upper', 'lower')");

            migrationBuilder.CreateIndex(
                name: "IX_agent_run_started_at",
                table: "agent_run",
                column: "started_at");

            migrationBuilder.CreateIndex(
                name: "IX_case_presentation_author_id",
                table: "case_presentation",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "IX_case_presentation_created_by_id",
                table: "case_presentation",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_case_presentation_decided_by_id",
                table: "case_presentation",
                column: "decided_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_case_presentation_patient_id",
                table: "case_presentation",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "IX_case_presentation_scan_id",
                table: "case_presentation",
                column: "scan_id");

            migrationBuilder.CreateIndex(
                name: "IX_case_presentation_updated_by_id",
                table: "case_presentation",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_benefit_plan_created_by_id",
                table: "patient_benefit_plan",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_benefit_plan_updated_by_id",
                table: "patient_benefit_plan",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_scan_marker_author_id",
                table: "scan_marker",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "IX_scan_marker_finding_id",
                table: "scan_marker",
                column: "finding_id");

            migrationBuilder.CreateIndex(
                name: "IX_scan_marker_scan_id",
                table: "scan_marker",
                column: "scan_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agent_run");

            migrationBuilder.DropTable(
                name: "case_presentation");

            migrationBuilder.DropTable(
                name: "patient_benefit_plan");

            migrationBuilder.DropTable(
                name: "scan_marker");

            migrationBuilder.DropCheckConstraint(
                name: "ck_patient_scan_arch",
                table: "patient_scan");

            migrationBuilder.DropColumn(
                name: "arch",
                table: "patient_scan");
        }
    }
}
