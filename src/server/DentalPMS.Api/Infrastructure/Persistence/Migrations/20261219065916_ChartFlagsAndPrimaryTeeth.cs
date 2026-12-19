using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChartFlagsAndPrimaryTeeth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_treatment_tooth",
                table: "treatment_item");

            migrationBuilder.DropCheckConstraint(
                name: "ck_finding_condition",
                table: "tooth_finding");

            migrationBuilder.DropCheckConstraint(
                name: "ck_finding_number",
                table: "tooth_finding");

            migrationBuilder.DropCheckConstraint(
                name: "ck_examination_number",
                table: "tooth_examination");

            migrationBuilder.DropCheckConstraint(
                name: "ck_scan_marker_tooth",
                table: "scan_marker");

            migrationBuilder.DropCheckConstraint(
                name: "ck_completed_tooth",
                table: "completed_procedure");

            migrationBuilder.AddColumn<string[]>(
                name: "chart_flags",
                table: "practice",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddCheckConstraint(
                name: "ck_treatment_tooth",
                table: "treatment_item",
                sql: "tooth_number BETWEEN 1 AND 32 OR tooth_number BETWEEN 101 AND 120");

            migrationBuilder.AddCheckConstraint(
                name: "ck_finding_condition",
                table: "tooth_finding",
                sql: "condition IN ('Decay','ExistingRestoration','Crown','Missing','Fracture','Wear','Watch','Implant','RootCanal','Sealant')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_finding_number",
                table: "tooth_finding",
                sql: "tooth_number BETWEEN 1 AND 32 OR tooth_number BETWEEN 101 AND 120");

            migrationBuilder.AddCheckConstraint(
                name: "ck_examination_number",
                table: "tooth_examination",
                sql: "tooth_number BETWEEN 1 AND 32 OR tooth_number BETWEEN 101 AND 120");

            migrationBuilder.AddCheckConstraint(
                name: "ck_scan_marker_tooth",
                table: "scan_marker",
                sql: "tooth_number BETWEEN 1 AND 32 OR tooth_number BETWEEN 101 AND 120");

            migrationBuilder.AddCheckConstraint(
                name: "ck_completed_tooth",
                table: "completed_procedure",
                sql: "tooth_number BETWEEN 1 AND 32 OR tooth_number BETWEEN 101 AND 120");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_treatment_tooth",
                table: "treatment_item");

            migrationBuilder.DropCheckConstraint(
                name: "ck_finding_condition",
                table: "tooth_finding");

            migrationBuilder.DropCheckConstraint(
                name: "ck_finding_number",
                table: "tooth_finding");

            migrationBuilder.DropCheckConstraint(
                name: "ck_examination_number",
                table: "tooth_examination");

            migrationBuilder.DropCheckConstraint(
                name: "ck_scan_marker_tooth",
                table: "scan_marker");

            migrationBuilder.DropCheckConstraint(
                name: "ck_completed_tooth",
                table: "completed_procedure");

            migrationBuilder.DropColumn(
                name: "chart_flags",
                table: "practice");

            migrationBuilder.AddCheckConstraint(
                name: "ck_treatment_tooth",
                table: "treatment_item",
                sql: "tooth_number BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "ck_finding_condition",
                table: "tooth_finding",
                sql: "condition IN ('Decay','ExistingRestoration','Crown','Missing')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_finding_number",
                table: "tooth_finding",
                sql: "tooth_number BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "ck_examination_number",
                table: "tooth_examination",
                sql: "tooth_number BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "ck_scan_marker_tooth",
                table: "scan_marker",
                sql: "tooth_number BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "ck_completed_tooth",
                table: "completed_procedure",
                sql: "tooth_number BETWEEN 1 AND 32");
        }
    }
}
