using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MachineStartWarningsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        public MachineStartWarningsController(ProductivityDbContext context)
        {
            _context = context;
        }

        // GET: api/machinestartwarnings
        // 5 dakikadan uzun "MakineBaşlatılmadı" sessionları döner
        [HttpGet]
        public async Task<ActionResult<IEnumerable<object>>> GetWarnings()
        {
            var now = DateTime.Now;
            var machineSessions = await _context.MachineSessions
                .Include(ms => ms.Machine)
                .Where(ms => ms.Status == Models.MachineSessionStatus.MakineBaşlatılmadı && ms.EndTime == null)
                .ToListAsync();

            var warnings = new List<object>();
            foreach (var ms in machineSessions)
            {
                var durationMinutes = (now - ms.StartTime).TotalMinutes;
                if (durationMinutes >= 5)
                {
                    // O makinede açık WorkSession varsa, çalışanı bul
                    var employeeName = _context.WorkSessions
                        .Include(ws => ws.Employee)
                        .Where(ws => ws.MachineId == ms.MachineId && ws.Status == ProductivityAPI.Models.WorkSessionStatus.MakineBaşlatılmadı && ws.EndTime == null)
                        .OrderBy(ws => ws.StartTime)
                        .Select(ws => ws.Employee.Name)
                        .FirstOrDefault();
                    warnings.Add(new {
                        machineName = ms.Machine.Name,
                        machineId = ms.MachineId,
                        durationMinutes,
                        employee = employeeName
                    });
                }
            }
            return Ok(warnings);
        }
    }
}
