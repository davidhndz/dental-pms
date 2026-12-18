using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDesignStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "design_approved_at",
                table: "fabrication_requirement",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "design_approved_by_id",
                table: "fabrication_requirement",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "design_started_at",
                table: "fabrication_requirement",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "design_status",
                table: "fabrication_requirement",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "None");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "design_approved_at",
                table: "fabrication_requirement");

            migrationBuilder.DropColumn(
                name: "design_approved_by_id",
                table: "fabrication_requirement");

            migrationBuilder.DropColumn(
                name: "design_started_at",
                table: "fabrication_requirement");

            migrationBuilder.DropColumn(
                name: "design_status",
                table: "fabrication_requirement");
        }
    }
}
