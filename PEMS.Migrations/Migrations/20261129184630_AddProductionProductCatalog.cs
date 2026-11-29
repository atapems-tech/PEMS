using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PEMS.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionProductCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProductionProductId",
                table: "ProductionRecipes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductionProductId",
                table: "ProductionOrders",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProductionProducts",
                columns: table => new
                {
                    ProductionProductId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Grade = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Category = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "FinishedGood"),
                    DefaultUnit = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false, defaultValue: "EA"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ModifiedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    TenantId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionProducts", x => x.ProductionProductId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionRecipes_ProductionProductId",
                table: "ProductionRecipes",
                column: "ProductionProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOrders_ProductionProductId",
                table: "ProductionOrders",
                column: "ProductionProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionProducts_Code",
                table: "ProductionProducts",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionOrders_ProductionProducts_ProductionProductId",
                table: "ProductionOrders",
                column: "ProductionProductId",
                principalTable: "ProductionProducts",
                principalColumn: "ProductionProductId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionRecipes_ProductionProducts_ProductionProductId",
                table: "ProductionRecipes",
                column: "ProductionProductId",
                principalTable: "ProductionProducts",
                principalColumn: "ProductionProductId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductionOrders_ProductionProducts_ProductionProductId",
                table: "ProductionOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionRecipes_ProductionProducts_ProductionProductId",
                table: "ProductionRecipes");

            migrationBuilder.DropTable(
                name: "ProductionProducts");

            migrationBuilder.DropIndex(
                name: "IX_ProductionRecipes_ProductionProductId",
                table: "ProductionRecipes");

            migrationBuilder.DropIndex(
                name: "IX_ProductionOrders_ProductionProductId",
                table: "ProductionOrders");

            migrationBuilder.DropColumn(
                name: "ProductionProductId",
                table: "ProductionRecipes");

            migrationBuilder.DropColumn(
                name: "ProductionProductId",
                table: "ProductionOrders");
        }
    }
}
