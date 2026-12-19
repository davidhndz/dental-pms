using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PerioCharting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "perio_exam",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    examiner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    examined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    teeth = table.Column<string>(type: "jsonb", nullable: false),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    finalized_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finalized_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_perio_exam", x => x.id);
                    table.CheckConstraint("ck_perio_exam_final", "(finalized_at IS NULL) = (finalized_by_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_perio_exam_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_perio_exam_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_perio_exam_staff_examiner_id",
                        column: x => x.examiner_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_perio_exam_staff_finalized_by_id",
                        column: x => x.finalized_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_perio_exam_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_perio_exam_created_by_id",
                table: "perio_exam",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_perio_exam_examiner_id",
                table: "perio_exam",
                column: "examiner_id");

            migrationBuilder.CreateIndex(
                name: "IX_perio_exam_finalized_by_id",
                table: "perio_exam",
                column: "finalized_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_perio_exam_patient_id_examined_at",
                table: "perio_exam",
                columns: new[] { "patient_id", "examined_at" });

            migrationBuilder.CreateIndex(
                name: "IX_perio_exam_updated_by_id",
                table: "perio_exam",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ux_perio_exam_one_draft",
                table: "perio_exam",
                column: "patient_id",
                unique: true,
                filter: "finalized_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "perio_exam");
        }
    }
}
