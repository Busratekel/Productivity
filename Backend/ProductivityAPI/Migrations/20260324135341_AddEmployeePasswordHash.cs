using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeePasswordHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "ScheduleStartDate",
                table: "Machines",
                newName: "scheduleStartDate");

            migrationBuilder.RenameColumn(
                name: "ScheduleEndDate",
                table: "Machines",
                newName: "scheduleEndDate");

            migrationBuilder.RenameColumn(
                name: "IsPlannedToWork",
                table: "Machines",
                newName: "isPlannedToWork");
            // PasswordHash column removed, use Password instead
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "scheduleStartDate",
                table: "Machines",
                newName: "ScheduleStartDate");

            migrationBuilder.RenameColumn(
                name: "scheduleEndDate",
                table: "Machines",
                newName: "ScheduleEndDate");

            migrationBuilder.RenameColumn(
                name: "isPlannedToWork",
                table: "Machines",
                newName: "IsPlannedToWork");
        }
    }
}
