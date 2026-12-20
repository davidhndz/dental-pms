using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClinicalImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "image_id",
                table: "tooth_finding",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "clinical_image",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    teeth = table.Column<int[]>(type: "integer[]", nullable: false),
                    taken_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    content_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    pixel_spacing_mm = table.Column<decimal>(type: "numeric(8,5)", precision: 8, scale: 5, nullable: true),
                    uploaded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clinical_image", x => x.id);
                    table.ForeignKey(
                        name: "FK_clinical_image_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_image_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_image_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_image_staff_uploaded_by_id",
                        column: x => x.uploaded_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "clinical_image_annotation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    image_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    x1 = table.Column<double>(type: "double precision", nullable: false),
                    y1 = table.Column<double>(type: "double precision", nullable: false),
                    x2 = table.Column<double>(type: "double precision", nullable: true),
                    y2 = table.Column<double>(type: "double precision", nullable: true),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clinical_image_annotation", x => x.id);
                    table.ForeignKey(
                        name: "FK_clinical_image_annotation_clinical_image_image_id",
                        column: x => x.image_id,
                        principalTable: "clinical_image",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_clinical_image_annotation_staff_author_id",
                        column: x => x.author_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tooth_finding_image_id",
                table: "tooth_finding",
                column: "image_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_image_created_by_id",
                table: "clinical_image",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_image_patient_id_taken_at",
                table: "clinical_image",
                columns: new[] { "patient_id", "taken_at" });

            migrationBuilder.CreateIndex(
                name: "IX_clinical_image_updated_by_id",
                table: "clinical_image",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_image_uploaded_by_id",
                table: "clinical_image",
                column: "uploaded_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_image_annotation_author_id",
                table: "clinical_image_annotation",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_image_annotation_image_id",
                table: "clinical_image_annotation",
                column: "image_id");

            migrationBuilder.AddForeignKey(
                name: "FK_tooth_finding_clinical_image_image_id",
                table: "tooth_finding",
                column: "image_id",
                principalTable: "clinical_image",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tooth_finding_clinical_image_image_id",
                table: "tooth_finding");

            migrationBuilder.DropTable(
                name: "clinical_image_annotation");

            migrationBuilder.DropTable(
                name: "clinical_image");

            migrationBuilder.DropIndex(
                name: "IX_tooth_finding_image_id",
                table: "tooth_finding");

            migrationBuilder.DropColumn(
                name: "image_id",
                table: "tooth_finding");
        }
    }
}
