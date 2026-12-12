using DocuFlowAI.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DocuFlowAI.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261209120000_AddBusinessInvoiceControls")]
public partial class AddBusinessInvoiceControls : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "DueDate", table: "Invoices", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "CurrencyCode", table: "Invoices", type: "nvarchar(3)", maxLength: 3, nullable: false, defaultValue: "EUR");
        migrationBuilder.AddColumn<bool>(
            name: "DuplicateReviewConfirmed", table: "Invoices", type: "bit", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<int>(
            name: "PossibleDuplicateInvoiceId", table: "Invoices", type: "int", nullable: true);
        migrationBuilder.AddColumn<DateTime>(
            name: "DuplicateReviewedAtUtc", table: "Invoices", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DiscrepancyApprovedBy", table: "Invoices", type: "nvarchar(200)", maxLength: 200, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DiscrepancyReason", table: "Invoices", type: "nvarchar(1000)", maxLength: 1000, nullable: true);
        migrationBuilder.AddColumn<DateTime>(
            name: "DiscrepancyApprovedAtUtc", table: "Invoices", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "CurrencyCode", table: "PurchaseOrders", type: "nvarchar(3)", maxLength: 3, nullable: false, defaultValue: "EUR");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "DueDate", table: "Invoices");
        migrationBuilder.DropColumn(name: "CurrencyCode", table: "Invoices");
        migrationBuilder.DropColumn(name: "DuplicateReviewConfirmed", table: "Invoices");
        migrationBuilder.DropColumn(name: "PossibleDuplicateInvoiceId", table: "Invoices");
        migrationBuilder.DropColumn(name: "DuplicateReviewedAtUtc", table: "Invoices");
        migrationBuilder.DropColumn(name: "DiscrepancyApprovedBy", table: "Invoices");
        migrationBuilder.DropColumn(name: "DiscrepancyReason", table: "Invoices");
        migrationBuilder.DropColumn(name: "DiscrepancyApprovedAtUtc", table: "Invoices");
        migrationBuilder.DropColumn(name: "CurrencyCode", table: "PurchaseOrders");
    }
}
