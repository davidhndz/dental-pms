using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecallAndExamBlocks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "exam_end",
                table: "appointment",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "exam_provider_id",
                table: "appointment",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "exam_start",
                table: "appointment",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "recall_type",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    interval_months = table.Column<int>(type: "integer", nullable: false),
                    codes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    appointment_type_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recall_type", x => x.id);
                    table.CheckConstraint("ck_recall_interval", "interval_months BETWEEN 1 AND 120");
                    table.ForeignKey(
                        name: "FK_recall_type_appointment_type_appointment_type_id",
                        column: x => x.appointment_type_id,
                        principalTable: "appointment_type",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_recall_type_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_recall_type_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "patient_recall",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recall_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    last_done_on = table.Column<DateOnly>(type: "date", nullable: true),
                    paused = table.Column<bool>(type: "boolean", nullable: false),
                    note = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patient_recall", x => x.id);
                    table.ForeignKey(
                        name: "FK_patient_recall_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_patient_recall_recall_type_recall_type_id",
                        column: x => x.recall_type_id,
                        principalTable: "recall_type",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_recall_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patient_recall_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_patient_recall_created_by_id",
                table: "patient_recall",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_recall_due_on",
                table: "patient_recall",
                column: "due_on");

            migrationBuilder.CreateIndex(
                name: "IX_patient_recall_patient_id_recall_type_id",
                table: "patient_recall",
                columns: new[] { "patient_id", "recall_type_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_patient_recall_recall_type_id",
                table: "patient_recall",
                column: "recall_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_patient_recall_updated_by_id",
                table: "patient_recall",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_recall_type_appointment_type_id",
                table: "recall_type",
                column: "appointment_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_recall_type_created_by_id",
                table: "recall_type",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_recall_type_name",
                table: "recall_type",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_recall_type_updated_by_id",
                table: "recall_type",
                column: "updated_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "patient_recall");

            migrationBuilder.DropTable(
                name: "recall_type");

            migrationBuilder.DropColumn(
                name: "exam_end",
                table: "appointment");

            migrationBuilder.DropColumn(
                name: "exam_provider_id",
                table: "appointment");

            migrationBuilder.DropColumn(
                name: "exam_start",
                table: "appointment");
        }
    }
}
