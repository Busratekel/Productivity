using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddTailoringAndPackagingStations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkSessions_Machines_MachineId",
                table: "WorkSessions");

            migrationBuilder.AlterColumn<int>(
                name: "MachineId",
                table: "WorkSessions",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<TimeSpan>(
                name: "Duration",
                table: "WorkSessions",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PackagingStationId",
                table: "WorkSessions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PackagingType",
                table: "WorkSessions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductName",
                table: "WorkSessions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TailoringStationId",
                table: "WorkSessions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkType",
                table: "WorkSessions",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "PackagingStations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PlannedEmployeeCount = table.Column<int>(type: "int", nullable: false),
                    PlannedQuantity = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    StartDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AvailablePackagingTypes = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PackagingStations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TailoringStations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ProductName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PlannedEmployeeCount = table.Column<int>(type: "int", nullable: false),
                    PlannedQuantity = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    StartDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TailoringStations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkSessions_PackagingStationId",
                table: "WorkSessions",
                column: "PackagingStationId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkSessions_TailoringStationId",
                table: "WorkSessions",
                column: "TailoringStationId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkSessions_Machines_MachineId",
                table: "WorkSessions",
                column: "MachineId",
                principalTable: "Machines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkSessions_PackagingStations_PackagingStationId",
                table: "WorkSessions",
                column: "PackagingStationId",
                principalTable: "PackagingStations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkSessions_TailoringStations_TailoringStationId",
                table: "WorkSessions",
                column: "TailoringStationId",
                principalTable: "TailoringStations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkSessions_Machines_MachineId",
                table: "WorkSessions");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkSessions_PackagingStations_PackagingStationId",
                table: "WorkSessions");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkSessions_TailoringStations_TailoringStationId",
                table: "WorkSessions");

            migrationBuilder.DropTable(
                name: "PackagingStations");

            migrationBuilder.DropTable(
                name: "TailoringStations");

            migrationBuilder.DropIndex(
                name: "IX_WorkSessions_PackagingStationId",
                table: "WorkSessions");

            migrationBuilder.DropIndex(
                name: "IX_WorkSessions_TailoringStationId",
                table: "WorkSessions");

            migrationBuilder.DropColumn(
                name: "Duration",
                table: "WorkSessions");

            migrationBuilder.DropColumn(
                name: "PackagingStationId",
                table: "WorkSessions");

            migrationBuilder.DropColumn(
                name: "PackagingType",
                table: "WorkSessions");

            migrationBuilder.DropColumn(
                name: "ProductName",
                table: "WorkSessions");

            migrationBuilder.DropColumn(
                name: "TailoringStationId",
                table: "WorkSessions");

            migrationBuilder.DropColumn(
                name: "WorkType",
                table: "WorkSessions");

            migrationBuilder.AlterColumn<int>(
                name: "MachineId",
                table: "WorkSessions",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkSessions_Machines_MachineId",
                table: "WorkSessions",
                column: "MachineId",
                principalTable: "Machines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
