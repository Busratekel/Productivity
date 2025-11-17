using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddStatusToStations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "TailoringStations",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "PackagingStations",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Status",
                table: "TailoringStations");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "PackagingStations");
        }
    }
}
