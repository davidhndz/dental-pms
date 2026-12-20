using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DayClose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "day_close",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    production = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    collections = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    adjustments = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    open_items = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    closed_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_day_close", x => x.id);
                    table.ForeignKey(
                        name: "FK_day_close_staff_closed_by_id",
                        column: x => x.closed_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_day_close_closed_by_id",
                table: "day_close",
                column: "closed_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_day_close_day",
                table: "day_close",
                column: "day",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "day_close");
        }
    }
}
