using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DentalPMS.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FamiliesAndPaymentPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "guarantor_id",
                table: "patient",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "insurance_estimate",
                table: "ledger_transaction",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "payment_plan",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    months = table.Column<int>(type: "integer", nullable: false),
                    first_due = table.Column<DateOnly>(type: "date", nullable: false),
                    presentation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_plan", x => x.id);
                    table.CheckConstraint("ck_payment_plan_months", "months BETWEEN 1 AND 60");
                    table.CheckConstraint("ck_payment_plan_total", "total > 0");
                    table.ForeignKey(
                        name: "FK_payment_plan_patient_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patient",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_patient_guarantor_id",
                table: "patient",
                column: "guarantor_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_patient_guarantor_not_self",
                table: "patient",
                sql: "guarantor_id IS NULL OR guarantor_id <> id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_plan_patient_id",
                table: "payment_plan",
                column: "patient_id");

            migrationBuilder.AddForeignKey(
                name: "FK_patient_patient_guarantor_id",
                table: "patient",
                column: "guarantor_id",
                principalTable: "patient",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_patient_patient_guarantor_id",
                table: "patient");

            migrationBuilder.DropTable(
                name: "payment_plan");

            migrationBuilder.DropIndex(
                name: "IX_patient_guarantor_id",
                table: "patient");

            migrationBuilder.DropCheckConstraint(
                name: "ck_patient_guarantor_not_self",
                table: "patient");

            migrationBuilder.DropColumn(
                name: "guarantor_id",
                table: "patient");

            migrationBuilder.DropColumn(
                name: "insurance_estimate",
                table: "ledger_transaction");
        }
    }
}
