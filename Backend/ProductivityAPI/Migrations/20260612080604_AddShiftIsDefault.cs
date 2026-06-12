using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddShiftIsDefault : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDefault",
                table: "Shifts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(@"
                UPDATE s SET IsDefault = 1
                FROM Shifts s
                WHERE s.Id = (
                    SELECT TOP 1 Id FROM Shifts
                    WHERE IsActive = 1
                    ORDER BY StartTime, Id
                )
                AND NOT EXISTS (SELECT 1 FROM Shifts WHERE IsDefault = 1);
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsDefault",
                table: "Shifts");
        }
    }
}
