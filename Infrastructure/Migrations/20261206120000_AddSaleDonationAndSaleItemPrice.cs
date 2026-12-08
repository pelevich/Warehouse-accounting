using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleDonationAndSaleItemPrice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DonationAmount",
                table: "Sales",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitPrice",
                table: "SaleItems",
                type: "TEXT",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.Sql(
                """
                UPDATE "SaleItems"
                SET "UnitPrice" = COALESCE(
                    (SELECT "Price" FROM "Products" WHERE "Products"."Id" = "SaleItems"."ProductId"),
                    '0'
                )
                WHERE COALESCE(CAST("UnitPrice" AS REAL), 0) = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DonationAmount",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "UnitPrice",
                table: "SaleItems");
        }
    }
}
