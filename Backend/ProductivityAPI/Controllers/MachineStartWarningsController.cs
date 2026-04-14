using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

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
                double makineBaslatilmadiHours = 0;

                // Vardiya saatlerini bul (örnek: 08:00-17:00, molasız)
                var shift = await _context.Shifts.AsNoTracking().Include(s => s.ShiftBreaks).FirstOrDefaultAsync(s => s.IsActive);
                TimeOnly? shiftStart = shift?.StartTime;
                TimeOnly? shiftEnd = shift?.EndTime;
                var shiftBreaks = (shift != null && shift.ShiftBreaks != null) ? shift.ShiftBreaks.ToList() : new List<ShiftBreak>();
                var sessionStart = ms.StartTime;
                var sessionEnd = now;
                if (shiftStart.HasValue && shiftEnd.HasValue)
                {
                    var dStart = sessionStart.Date;
                    var dEnd = sessionEnd.Date;
                    for (var d = dStart; d <= dEnd; d = d.AddDays(1))
                    {
                        var dayShiftStart = d.Add(shiftStart.Value.ToTimeSpan());
                        var dayShiftEnd = d.Add(shiftEnd.Value.ToTimeSpan());
                        if (dayShiftEnd <= dayShiftStart) dayShiftEnd = dayShiftEnd.AddDays(1);
                        var overlapStart = sessionStart > dayShiftStart ? sessionStart : dayShiftStart;
                        var overlapEnd = sessionEnd < dayShiftEnd ? sessionEnd : dayShiftEnd;
                        if (overlapEnd > overlapStart)
                        {
                            var overlapHours = (overlapEnd - overlapStart).TotalHours;
                            // Molaları çıkar
                            if (shiftBreaks.Any())
                            {
                                foreach (var sb in shiftBreaks.Where(b => b.IsActive))
                                {
                                    var breakStart = d.Add(sb.StartTime.ToTimeSpan());
                                    var breakEnd = d.Add(sb.EndTime.ToTimeSpan());
                                    if (breakEnd <= breakStart) breakEnd = breakEnd.AddDays(1);
                                    var breakOverlapStart = breakStart > overlapStart ? breakStart : overlapStart;
                                    var breakOverlapEnd = breakEnd < overlapEnd ? breakEnd : overlapEnd;
                                    if (breakOverlapEnd > breakOverlapStart)
                                        overlapHours -= (breakOverlapEnd - breakOverlapStart).TotalHours;
                                }
                            }
                            makineBaslatilmadiHours += Math.Max(0, overlapHours);
                        }
                    }
                }
                else
                {
                    makineBaslatilmadiHours = (sessionEnd - sessionStart).TotalHours;
                }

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
                        MakineBaslatilmadiHours = makineBaslatilmadiHours,
                        employee = employeeName
                    });
                }
            }
            return Ok(warnings);
        }
    }
}
