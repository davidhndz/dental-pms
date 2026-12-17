using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddChartAndTreatmentPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tooth_examination",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tooth_number = table.Column<int>(type: "integer", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    examined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tooth_examination", x => x.id);
                    table.CheckConstraint("ck_examination_number", "tooth_number BETWEEN 1 AND 32");
                    table.ForeignKey(
                        name: "FK_tooth_examination_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tooth_examination_provider_provider_id",
                        column: x => x.provider_id,
                        principalTable: "provider",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tooth_finding",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tooth_number = table.Column<int>(type: "integer", nullable: false),
                    condition = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    surfaces = table.Column<string[]>(type: "text[]", nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    supersedes_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tooth_finding", x => x.id);
                    table.CheckConstraint("ck_finding_condition", "condition IN ('Decay','ExistingRestoration','Crown','Missing')");
                    table.CheckConstraint("ck_finding_number", "tooth_number BETWEEN 1 AND 32");
                    table.ForeignKey(
                        name: "FK_tooth_finding_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tooth_finding_staff_author_id",
                        column: x => x.author_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tooth_finding_tooth_finding_supersedes_id",
                        column: x => x.supersedes_id,
                        principalTable: "tooth_finding",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "treatment_plan",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_treatment_plan", x => x.id);
                    table.ForeignKey(
                        name: "FK_treatment_plan_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_treatment_plan_provider_provider_id",
                        column: x => x.provider_id,
                        principalTable: "provider",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_treatment_plan_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_treatment_plan_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "treatment_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    catalog_id = table.Column<Guid>(type: "uuid", nullable: false),
                    procedure_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tooth_number = table.Column<int>(type: "integer", nullable: true),
                    surfaces = table.Column<string[]>(type: "text[]", nullable: false),
                    finding_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quoted_fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_treatment_item", x => x.id);
                    table.CheckConstraint("ck_treatment_quote", "quoted_fee >= 0 AND duration_minutes > 0");
                    table.CheckConstraint("ck_treatment_status", "status IN ('Proposed','Accepted','Scheduled','Completed','Declined','Cancelled')");
                    table.CheckConstraint("ck_treatment_tooth", "tooth_number BETWEEN 1 AND 32");
                    table.ForeignKey(
                        name: "FK_treatment_item_procedure_catalog_catalog_id",
                        column: x => x.catalog_id,
                        principalTable: "procedure_catalog",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_treatment_item_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_treatment_item_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_treatment_item_tooth_finding_finding_id",
                        column: x => x.finding_id,
                        principalTable: "tooth_finding",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_treatment_item_treatment_plan_plan_id",
                        column: x => x.plan_id,
                        principalTable: "treatment_plan",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "appointment_treatment",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    treatment_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    released_by_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_appointment_treatment", x => x.id);
                    table.ForeignKey(
                        name: "FK_appointment_treatment_appointment_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_treatment_staff_assigned_by_id",
                        column: x => x.assigned_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_treatment_staff_released_by_id",
                        column: x => x.released_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_appointment_treatment_treatment_item_treatment_item_id",
                        column: x => x.treatment_item_id,
                        principalTable: "treatment_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "treatment_decision",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    treatment_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    recorded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    quoted_fee_at_decision = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_treatment_decision", x => x.id);
                    table.ForeignKey(
                        name: "FK_treatment_decision_staff_recorded_by_id",
                        column: x => x.recorded_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_treatment_decision_treatment_item_treatment_item_id",
                        column: x => x.treatment_item_id,
                        principalTable: "treatment_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_appointment_treatment_appointment_id",
                table: "appointment_treatment",
                column: "appointment_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_treatment_assigned_by_id",
                table: "appointment_treatment",
                column: "assigned_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_appointment_treatment_released_by_id",
                table: "appointment_treatment",
                column: "released_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_active_appointment_treatment",
                table: "appointment_treatment",
                column: "treatment_item_id",
                unique: true,
                filter: "released_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_tooth_examination_patient_id_tooth_number_examined_at",
                table: "tooth_examination",
                columns: new[] { "patient_id", "tooth_number", "examined_at" });

            migrationBuilder.CreateIndex(
                name: "IX_tooth_examination_provider_id",
                table: "tooth_examination",
                column: "provider_id");

            migrationBuilder.CreateIndex(
                name: "IX_tooth_finding_author_id",
                table: "tooth_finding",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "IX_tooth_finding_patient_id_tooth_number_recorded_at",
                table: "tooth_finding",
                columns: new[] { "patient_id", "tooth_number", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "IX_tooth_finding_supersedes_id",
                table: "tooth_finding",
                column: "supersedes_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_treatment_decision_recorded_by_id",
                table: "treatment_decision",
                column: "recorded_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_decision_treatment_item_id",
                table: "treatment_decision",
                column: "treatment_item_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_item_catalog_id",
                table: "treatment_item",
                column: "catalog_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_item_created_by_id",
                table: "treatment_item",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_item_finding_id",
                table: "treatment_item",
                column: "finding_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_item_plan_id",
                table: "treatment_item",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_item_status",
                table: "treatment_item",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_item_updated_by_id",
                table: "treatment_item",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_plan_created_by_id",
                table: "treatment_plan",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_plan_patient_id",
                table: "treatment_plan",
                column: "patient_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_plan_provider_id",
                table: "treatment_plan",
                column: "provider_id");

            migrationBuilder.CreateIndex(
                name: "IX_treatment_plan_updated_by_id",
                table: "treatment_plan",
                column: "updated_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "appointment_treatment");

            migrationBuilder.DropTable(
                name: "tooth_examination");

            migrationBuilder.DropTable(
                name: "treatment_decision");

            migrationBuilder.DropTable(
                name: "treatment_item");

            migrationBuilder.DropTable(
                name: "tooth_finding");

            migrationBuilder.DropTable(
                name: "treatment_plan");
        }
    }
}
