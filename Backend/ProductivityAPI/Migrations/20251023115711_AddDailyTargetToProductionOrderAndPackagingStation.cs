using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyTargetToProductionOrderAndPackagingStation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "TargetQuantity",
                table: "ProductionOrders",
                newName: "PlannedQuantity");

            migrationBuilder.RenameColumn(
                name: "PlannedStartDate",
                table: "ProductionOrders",
                newName: "StartDate");

            migrationBuilder.RenameColumn(
                name: "PlannedEndDate",
                table: "ProductionOrders",
                newName: "EndDate");

            migrationBuilder.AddColumn<int>(
                name: "DailyTargetQuantity",
                table: "ProductionOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AlterColumn<DateTime>(
                name: "EndDate",
                table: "PackagingStations",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified),
                oldClrType: typeof(DateTime),
                oldType: "datetime2",
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DailyTargetQuantity",
                table: "PackagingStations",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DailyTargetQuantity",
                table: "ProductionOrders");

            migrationBuilder.DropColumn(
                name: "DailyTargetQuantity",
                table: "PackagingStations");

            migrationBuilder.RenameColumn(
                name: "StartDate",
                table: "ProductionOrders",
                newName: "PlannedStartDate");

            migrationBuilder.RenameColumn(
                name: "PlannedQuantity",
                table: "ProductionOrders",
                newName: "TargetQuantity");

            migrationBuilder.RenameColumn(
                name: "EndDate",
                table: "ProductionOrders",
                newName: "PlannedEndDate");

            migrationBuilder.AlterColumn<DateTime>(
                name: "EndDate",
                table: "PackagingStations",
                type: "datetime2",
                nullable: true,
                oldClrType: typeof(DateTime),
                oldType: "datetime2");
        }
    }
}
