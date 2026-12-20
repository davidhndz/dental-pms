using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FindingImagePoint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "image_x",
                table: "tooth_finding",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "image_y",
                table: "tooth_finding",
                type: "double precision",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "image_x",
                table: "tooth_finding");

            migrationBuilder.DropColumn(
                name: "image_y",
                table: "tooth_finding");
        }
    }
}
