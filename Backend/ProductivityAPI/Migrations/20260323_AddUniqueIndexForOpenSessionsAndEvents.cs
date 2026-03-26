using Microsoft.EntityFrameworkCore.Migrations;

namespace ProductivityAPI.Migrations
{
    public partial class AddUniqueIndexForOpenSessionsAndEvents : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                CREATE UNIQUE INDEX IX_MachineEvents_MachineId_OpenEvent
                ON MachineEvents (MachineId)
                WHERE EndTime IS NULL;
            ");

            migrationBuilder.Sql(@"
                CREATE UNIQUE INDEX IX_MachineSessions_MachineId_OpenSession
                ON MachineSessions (MachineId)
                WHERE EndTime IS NULL;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS IX_MachineEvents_MachineId_OpenEvent ON MachineEvents;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS IX_MachineSessions_MachineId_OpenSession ON MachineSessions;");
        }
    }
}
