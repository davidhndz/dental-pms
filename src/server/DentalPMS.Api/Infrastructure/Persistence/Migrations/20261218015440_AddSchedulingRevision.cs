using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    public partial class AddSchedulingRevision : Migration
    {
        private static readonly string[] PlanningTables =
        [
            "appointment", "resource_reservation", "schedulable_resource", "resource_availability",
            "resource_unavailability", "practice", "practice_hours", "staff", "provider", "patient",
            "printer", "post_processing_station", "staff_qualification", "fabrication_requirement",
            "print_job", "production_task", "treatment_item", "treatment_plan"
        ];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE scheduling_revision (
                    id integer PRIMARY KEY CHECK (id = 1),
                    revision bigint NOT NULL
                );
                INSERT INTO scheduling_revision (id, revision) VALUES (1, 0);

                CREATE FUNCTION advance_scheduling_revision() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    UPDATE scheduling_revision SET revision = revision + 1 WHERE id = 1;
                    RETURN NULL;
                END $$;
                """);

            foreach (var table in PlanningTables)
            {
                migrationBuilder.Sql($"""
                    CREATE TRIGGER advance_scheduling_revision
                    BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON {table}
                    FOR EACH STATEMENT EXECUTE FUNCTION advance_scheduling_revision();
                    """);
            }
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in PlanningTables)
                migrationBuilder.Sql($"DROP TRIGGER advance_scheduling_revision ON {table};");

            migrationBuilder.Sql("""
                DROP FUNCTION advance_scheduling_revision();
                DROP TABLE scheduling_revision;
                """);
        }
    }
}
