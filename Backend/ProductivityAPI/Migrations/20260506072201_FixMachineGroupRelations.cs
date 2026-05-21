using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductivityAPI.Migrations
{
    /// <inheritdoc />
    public partial class FixMachineGroupRelations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MachineGroups_MachineGroups_MachineGroupId",
                table: "MachineGroups");

            migrationBuilder.DropForeignKey(
                name: "FK_Machines_MachineGroups_MachineGroupId",
                table: "Machines");

            migrationBuilder.DropIndex(
                name: "IX_Machines_MachineGroupId",
                table: "Machines");

            migrationBuilder.DropIndex(
                name: "IX_MachineGroups_MachineGroupId",
                table: "MachineGroups");

            migrationBuilder.DropColumn(
                name: "MachineGroupId",
                table: "Machines");

            migrationBuilder.DropColumn(
                name: "MachineGroupId",
                table: "MachineGroups");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "MachineGroups",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.CreateIndex(
                name: "IX_Machines_GroupId",
                table: "Machines",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_MachineGroups_ParentGroupId",
                table: "MachineGroups",
                column: "ParentGroupId");

            migrationBuilder.AddForeignKey(
                name: "FK_MachineGroups_MachineGroups_ParentGroupId",
                table: "MachineGroups",
                column: "ParentGroupId",
                principalTable: "MachineGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Machines_MachineGroups_GroupId",
                table: "Machines",
                column: "GroupId",
                principalTable: "MachineGroups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MachineGroups_MachineGroups_ParentGroupId",
                table: "MachineGroups");

            migrationBuilder.DropForeignKey(
                name: "FK_Machines_MachineGroups_GroupId",
                table: "Machines");

            migrationBuilder.DropIndex(
                name: "IX_Machines_GroupId",
                table: "Machines");

            migrationBuilder.DropIndex(
                name: "IX_MachineGroups_ParentGroupId",
                table: "MachineGroups");

            migrationBuilder.AddColumn<int>(
                name: "MachineGroupId",
                table: "Machines",
                type: "int",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "MachineGroups",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.AddColumn<int>(
                name: "MachineGroupId",
                table: "MachineGroups",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Machines_MachineGroupId",
                table: "Machines",
                column: "MachineGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_MachineGroups_MachineGroupId",
                table: "MachineGroups",
                column: "MachineGroupId");

            migrationBuilder.AddForeignKey(
                name: "FK_MachineGroups_MachineGroups_MachineGroupId",
                table: "MachineGroups",
                column: "MachineGroupId",
                principalTable: "MachineGroups",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Machines_MachineGroups_MachineGroupId",
                table: "Machines",
                column: "MachineGroupId",
                principalTable: "MachineGroups",
                principalColumn: "Id");
        }
    }
}
