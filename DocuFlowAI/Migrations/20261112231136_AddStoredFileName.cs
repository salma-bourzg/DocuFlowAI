using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DocuFlowAI.Migrations
{
    /// <inheritdoc />
    public partial class AddStoredFileName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StoredFileName",
                table: "Invoices",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StoredFileName",
                table: "Invoices");
        }
    }
}
