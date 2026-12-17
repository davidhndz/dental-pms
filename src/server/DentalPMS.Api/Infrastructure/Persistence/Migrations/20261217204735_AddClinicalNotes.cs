using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClinicalNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "clinical_note",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subjective = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    objective = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    assessment = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    plan = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    signed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    signed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clinical_note", x => x.id);
                    table.CheckConstraint("ck_clinical_note_signature", "(signed_at IS NULL) = (signed_by_id IS NULL) AND (signed_by_id IS NULL OR signed_by_id = author_id)");
                    table.ForeignKey(
                        name: "FK_clinical_note_appointment_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_note_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_note_staff_author_id",
                        column: x => x.author_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_note_staff_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_note_staff_signed_by_id",
                        column: x => x.signed_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_note_staff_updated_by_id",
                        column: x => x.updated_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "clinical_note_addendum",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    note_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    content = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clinical_note_addendum", x => x.id);
                    table.ForeignKey(
                        name: "FK_clinical_note_addendum_clinical_note_note_id",
                        column: x => x.note_id,
                        principalTable: "clinical_note",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_clinical_note_addendum_staff_author_id",
                        column: x => x.author_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                CREATE FUNCTION preserve_signed_clinical_note() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        IF OLD.signed_at IS NOT NULL THEN
                            RAISE EXCEPTION 'Signed clinical notes are immutable' USING ERRCODE = '23514';
                        END IF;
                        RETURN OLD;
                    END IF;
                    IF OLD.signed_at IS NOT NULL AND NEW IS DISTINCT FROM OLD THEN
                        RAISE EXCEPTION 'Signed clinical notes are immutable' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER signed_clinical_note_immutable BEFORE UPDATE OR DELETE ON clinical_note
                FOR EACH ROW EXECUTE FUNCTION preserve_signed_clinical_note();

                CREATE FUNCTION preserve_clinical_note_addendum() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Clinical note addenda are append-only' USING ERRCODE = '23514';
                END $$;
                CREATE TRIGGER clinical_note_addendum_immutable BEFORE UPDATE OR DELETE ON clinical_note_addendum
                FOR EACH ROW EXECUTE FUNCTION preserve_clinical_note_addendum();
                """);

            migrationBuilder.CreateIndex(
                name: "IX_clinical_note_appointment_id",
                table: "clinical_note",
                column: "appointment_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_clinical_note_author_id",
                table: "clinical_note",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_note_created_by_id",
                table: "clinical_note",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_note_patient_id_created_at",
                table: "clinical_note",
                columns: new[] { "patient_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_clinical_note_signed_by_id",
                table: "clinical_note",
                column: "signed_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_note_updated_by_id",
                table: "clinical_note",
                column: "updated_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_note_addendum_author_id",
                table: "clinical_note_addendum",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "IX_clinical_note_addendum_note_id_created_at",
                table: "clinical_note_addendum",
                columns: new[] { "note_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "clinical_note_addendum");

            migrationBuilder.DropTable(
                name: "clinical_note");

            migrationBuilder.Sql("DROP FUNCTION preserve_clinical_note_addendum(); DROP FUNCTION preserve_signed_clinical_note();");
        }
    }
}
