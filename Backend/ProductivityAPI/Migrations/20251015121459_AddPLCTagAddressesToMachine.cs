using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddPLCTagAddressesToMachine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PLCFaultBitAddress",
                table: "Machines",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PLCProductionDWordAddress",
                table: "Machines",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PLCRunBitAddress",
                table: "Machines",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PLCSpeedWordAddress",
                table: "Machines",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PLCFaultBitAddress",
                table: "Machines");

            migrationBuilder.DropColumn(
                name: "PLCProductionDWordAddress",
                table: "Machines");

            migrationBuilder.DropColumn(
                name: "PLCRunBitAddress",
                table: "Machines");

            migrationBuilder.DropColumn(
                name: "PLCSpeedWordAddress",
                table: "Machines");
        }
    }
}
