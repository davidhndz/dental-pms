using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AppointmentTypeColorAndGoal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "daily_production_goal",
                table: "practice",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "color",
                table: "appointment_type",
                type: "character varying(7)",
                maxLength: 7,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "daily_production_goal",
                table: "practice");

            migrationBuilder.DropColumn(
                name: "color",
                table: "appointment_type");
        }
    }
}
