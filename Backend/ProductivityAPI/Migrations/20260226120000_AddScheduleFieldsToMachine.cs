using System;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ProductivityAPI.Migrations
{
    public partial class AddScheduleFieldsToMachine : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ScheduleStartDate",
                table: "Machines",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScheduleEndDate",
                table: "Machines",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPlannedToWork",
                table: "Machines",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ScheduleStartDate",
                table: "Machines");

            migrationBuilder.DropColumn(
                name: "ScheduleEndDate",
                table: "Machines");

            migrationBuilder.DropColumn(
                name: "IsPlannedToWork",
                table: "Machines");
        }
    }
}
