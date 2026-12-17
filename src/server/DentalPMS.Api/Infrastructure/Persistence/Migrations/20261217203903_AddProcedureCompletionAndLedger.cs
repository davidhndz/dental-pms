using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProcedureCompletionAndLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "completed_procedure",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    appointment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    treatment_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    catalog_id = table.Column<Guid>(type: "uuid", nullable: false),
                    procedure_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    fee_snapshot = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    tooth_number = table.Column<int>(type: "integer", nullable: true),
                    surfaces = table.Column<string[]>(type: "text[]", nullable: false),
                    chart_finding_id = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_completed_procedure", x => x.id);
                    table.CheckConstraint("ck_completed_fee", "fee_snapshot >= 0");
                    table.CheckConstraint("ck_completed_tooth", "tooth_number BETWEEN 1 AND 32");
                    table.ForeignKey(
                        name: "FK_completed_procedure_appointment_appointment_id",
                        column: x => x.appointment_id,
                        principalTable: "appointment",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_completed_procedure_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_completed_procedure_procedure_catalog_catalog_id",
                        column: x => x.catalog_id,
                        principalTable: "procedure_catalog",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_completed_procedure_provider_provider_id",
                        column: x => x.provider_id,
                        principalTable: "provider",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_completed_procedure_staff_recorded_by_id",
                        column: x => x.recorded_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_completed_procedure_tooth_finding_chart_finding_id",
                        column: x => x.chart_finding_id,
                        principalTable: "tooth_finding",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_completed_procedure_treatment_item_treatment_item_id",
                        column: x => x.treatment_item_id,
                        principalTable: "treatment_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ledger_transaction",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    procedure_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reference_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    payment_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    transaction_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ledger_transaction", x => x.id);
                    table.CheckConstraint("ck_ledger_amount", "amount > 0");
                    table.CheckConstraint("ck_ledger_source", "(procedure_id IS NOT NULL) = (type = 'ProcedureCharge') AND (reference_transaction_id IS NOT NULL) = (type = 'PaymentReversal') AND (payment_method IS NOT NULL) = (type = 'Payment')");
                    table.CheckConstraint("ck_ledger_type", "type IN ('ProcedureCharge','Payment','DebitAdjustment','CreditAdjustment','PaymentReversal')");
                    table.ForeignKey(
                        name: "FK_ledger_transaction_completed_procedure_procedure_id",
                        column: x => x.procedure_id,
                        principalTable: "completed_procedure",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ledger_transaction_ledger_transaction_reference_transaction~",
                        column: x => x.reference_transaction_id,
                        principalTable: "ledger_transaction",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ledger_transaction_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ledger_transaction_staff_recorded_by_id",
                        column: x => x.recorded_by_id,
                        principalTable: "staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                CREATE FUNCTION reject_ledger_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Posted ledger entries are immutable' USING ERRCODE = '23514';
                END $$;

                CREATE TRIGGER ledger_immutable BEFORE UPDATE OR DELETE ON ledger_transaction
                FOR EACH ROW EXECUTE FUNCTION reject_ledger_mutation();

                CREATE FUNCTION check_ledger_source() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.type = 'ProcedureCharge' AND NOT EXISTS (
                        SELECT 1 FROM completed_procedure
                        WHERE id = NEW.procedure_id AND patient_id = NEW.patient_id AND fee_snapshot = NEW.amount
                    ) THEN
                        RAISE EXCEPTION 'Charge must match the completed procedure' USING ERRCODE = '23514';
                    END IF;
                    IF NEW.type = 'PaymentReversal' AND NOT EXISTS (
                        SELECT 1 FROM ledger_transaction
                        WHERE id = NEW.reference_transaction_id AND patient_id = NEW.patient_id
                          AND type = 'Payment' AND amount = NEW.amount
                    ) THEN
                        RAISE EXCEPTION 'Reversal must match the original payment' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE TRIGGER ledger_source BEFORE INSERT ON ledger_transaction
                FOR EACH ROW EXECUTE FUNCTION check_ledger_source();
                """);

            migrationBuilder.CreateIndex(
                name: "IX_completed_procedure_appointment_id",
                table: "completed_procedure",
                column: "appointment_id");

            migrationBuilder.CreateIndex(
                name: "IX_completed_procedure_catalog_id",
                table: "completed_procedure",
                column: "catalog_id");

            migrationBuilder.CreateIndex(
                name: "IX_completed_procedure_chart_finding_id",
                table: "completed_procedure",
                column: "chart_finding_id");

            migrationBuilder.CreateIndex(
                name: "IX_completed_procedure_patient_id_completed_at",
                table: "completed_procedure",
                columns: new[] { "patient_id", "completed_at" });

            migrationBuilder.CreateIndex(
                name: "IX_completed_procedure_provider_id",
                table: "completed_procedure",
                column: "provider_id");

            migrationBuilder.CreateIndex(
                name: "IX_completed_procedure_recorded_by_id",
                table: "completed_procedure",
                column: "recorded_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_completed_procedure_request_id",
                table: "completed_procedure",
                column: "request_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_completed_procedure_treatment_item_id",
                table: "completed_procedure",
                column: "treatment_item_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ledger_transaction_patient_id_transaction_at",
                table: "ledger_transaction",
                columns: new[] { "patient_id", "transaction_at" });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_transaction_recorded_by_id",
                table: "ledger_transaction",
                column: "recorded_by_id");

            migrationBuilder.CreateIndex(
                name: "IX_ledger_transaction_request_id",
                table: "ledger_transaction",
                column: "request_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_ledger_payment_reversal",
                table: "ledger_transaction",
                column: "reference_transaction_id",
                unique: true,
                filter: "type = 'PaymentReversal'");

            migrationBuilder.CreateIndex(
                name: "ux_ledger_procedure_charge",
                table: "ledger_transaction",
                column: "procedure_id",
                unique: true,
                filter: "type = 'ProcedureCharge'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ledger_transaction");

            migrationBuilder.Sql("DROP FUNCTION check_ledger_source(); DROP FUNCTION reject_ledger_mutation();");

            migrationBuilder.DropTable(
                name: "completed_procedure");
        }
    }
}
