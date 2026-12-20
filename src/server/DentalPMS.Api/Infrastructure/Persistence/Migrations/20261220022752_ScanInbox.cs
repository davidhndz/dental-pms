using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScanInbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "appointment_id",
                table: "patient_scan",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "scan_inbox_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    external_id = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    scanner_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    typed_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    typed_birth_date = table.Column<DateOnly>(type: "date", nullable: true),
                    arch = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    format = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    compressed = table.Column<bool>(type: "boolean", nullable: false),
                    tooth_map = table.Column<byte[]>(type: "bytea", nullable: true),
                    scanned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    suggested_patient_id = table.Column<Guid>(type: "uuid", nullable: true),
                    suggested_appointment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    confidence = table.Column<int>(type: "integer", nullable: false),
                    duplicate_of_scan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    filed_scan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    filed_patient_id = table.Column<Guid>(type: "uuid", nullable: true),
                    filed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    filed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    auto_filed = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_scan_inbox_item", x => x.id);
                    table.ForeignKey(
                        name: "FK_scan_inbox_item_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_scan_inbox_item_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_scan_inbox_item_created_by_id",
                table: "scan_inbox_item",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_scan_inbox_item_external_id",
                table: "scan_inbox_item",
                column: "external_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_scan_inbox_item_sha256",
                table: "scan_inbox_item",
                column: "sha256");

            migrationBuilder.CreateIndex(
                name: "IX_scan_inbox_item_status",
                table: "scan_inbox_item",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "IX_scan_inbox_item_updated_by_id",
                table: "scan_inbox_item",
                column: "updated_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "scan_inbox_item");

            migrationBuilder.DropColumn(
                name: "appointment_id",
                table: "patient_scan");
        }
    }
}
