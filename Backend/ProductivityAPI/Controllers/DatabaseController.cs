using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;

namespace ProductivityAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class DatabaseController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

        public DatabaseController(ProductivityDbContext context)
        {
            _context = context;
        }

        // POST: api/database/clear-all-data
        [HttpPost("clear-all-data")]
        public async Task<IActionResult> ClearAllData()
        {
            try
            {
                // Tüm verileri temizle (Machines ve Employees hariç)
                // Foreign key sırasına göre silme
                await _context.Database.ExecuteSqlRawAsync("DELETE FROM WorkerEvents");
                await _context.Database.ExecuteSqlRawAsync("DELETE FROM WorkSessions");
                await _context.Database.ExecuteSqlRawAsync("DELETE FROM MachineEvents");
                // ShiftAssignments tablosu kaldırıldı.
                await _context.Database.ExecuteSqlRawAsync("DELETE FROM PLCData");
                await _context.Database.ExecuteSqlRawAsync("DELETE FROM EfficiencyReports");
                await _context.Database.ExecuteSqlRawAsync("DELETE FROM ProductionOrders");
                await _context.Database.ExecuteSqlRawAsync("DELETE FROM Shifts");
                await _context.Database.ExecuteSqlRawAsync("DELETE FROM EmployeeClockIns"); // ClockIn kayıtlarını da temizle

                return Ok(new { message = "Tüm veriler temizlendi! (Machines ve Employees korundu)" });
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }
    }
}

