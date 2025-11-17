using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddMissingColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TargetProduction",
                table: "WorkSessions");

            migrationBuilder.DropColumn(
                name: "HourlyTargetProduction",
                table: "Machines");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TargetProduction",
                table: "WorkSessions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HourlyTargetProduction",
                table: "Machines",
                type: "int",
                nullable: true);
        }
    }
}
