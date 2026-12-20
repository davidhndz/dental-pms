using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScanSegmentation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "scan_segmentation",
                columns: table => new
                {
                    scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tooth_map = table.Column<byte[]>(type: "bytea", nullable: false),
                    model = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    seconds = table.Column<double>(type: "double precision", nullable: false),
                    inference_seconds = table.Column<double>(type: "double precision", nullable: false),
                    simplified_triangles = table.Column<int>(type: "integer", nullable: false),
                    held_out = table.Column<bool>(type: "boolean", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scan_segmentation", x => x.scan_id);
                    table.ForeignKey(
                        name: "FK_scan_segmentation_patient_scan_scan_id",
                        column: x => x.scan_id,
                        principalTable: "patient_scan",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "scan_segmentation");
        }
    }
}
