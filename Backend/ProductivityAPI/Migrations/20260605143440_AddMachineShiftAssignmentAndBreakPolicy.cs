using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddMachineShiftAssignmentAndBreakPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MachineBreakPolicies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MachineId = table.Column<int>(type: "int", nullable: false),
                    ShiftBreakId = table.Column<int>(type: "int", nullable: false),
                    IncludeInDenominator = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MachineBreakPolicies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MachineBreakPolicies_Machines_MachineId",
                        column: x => x.MachineId,
                        principalTable: "Machines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MachineBreakPolicies_ShiftBreaks_ShiftBreakId",
                        column: x => x.ShiftBreakId,
                        principalTable: "ShiftBreaks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MachineShiftAssignments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MachineId = table.Column<int>(type: "int", nullable: false),
                    ShiftId = table.Column<int>(type: "int", nullable: false),
                    StartDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MachineShiftAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MachineShiftAssignments_Machines_MachineId",
                        column: x => x.MachineId,
                        principalTable: "Machines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MachineShiftAssignments_Shifts_ShiftId",
                        column: x => x.ShiftId,
                        principalTable: "Shifts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MachineBreakPolicies_MachineId_ShiftBreakId",
                table: "MachineBreakPolicies",
                columns: new[] { "MachineId", "ShiftBreakId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MachineBreakPolicies_ShiftBreakId",
                table: "MachineBreakPolicies",
                column: "ShiftBreakId");

            migrationBuilder.CreateIndex(
                name: "IX_MachineShiftAssignments_MachineId_ShiftId_StartDate_EndDate",
                table: "MachineShiftAssignments",
                columns: new[] { "MachineId", "ShiftId", "StartDate", "EndDate" });

            migrationBuilder.CreateIndex(
                name: "IX_MachineShiftAssignments_ShiftId",
                table: "MachineShiftAssignments",
                column: "ShiftId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MachineBreakPolicies");

            migrationBuilder.DropTable(
                name: "MachineShiftAssignments");
        }
    }
}
