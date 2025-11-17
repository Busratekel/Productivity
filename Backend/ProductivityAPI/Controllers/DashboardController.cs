using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class DashboardController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

        public DashboardController(ProductivityDbContext context)
        {
            _context = context;
        }

        // GET: api/dashboard/overview
        [HttpGet("overview")]
        public async Task<ActionResult<DashboardOverviewDto>> GetDashboardOverview()
        {
            var today = DateTime.Today;
            var now = DateTime.Now;

            // Aktif çalışan sayısı
            var activeWorkers = await _context.WorkSessions
                .Where(ws => ws.IsActive && ws.EndTime == null)
                .CountAsync();

            // Aktif makine sayısı
            var activeMachines = await _context.WorkSessions
                .Where(ws => ws.IsActive && ws.EndTime == null)
                .Select(ws => ws.MachineId)
                .Distinct()
                .CountAsync();

            // Bugünkü toplam çalışma saatleri
            var todayWorkSessions = await _context.WorkSessions
                .Where(ws => ws.StartTime.Date == today)
                .ToListAsync();

            var totalWorkHours = todayWorkSessions
                .Where(ws => ws.EndTime.HasValue)
                .Sum(ws => (ws.EndTime!.Value - ws.StartTime).TotalHours);

            // Aktif makine olayları
            var activeMachineEvents = await _context.MachineEvents
                .Include(me => me.Machine)
                .Where(me => me.EndTime == null)
                .ToListAsync();

            // Aktif çalışan olayları
            var activeWorkerEvents = await _context.WorkerEvents
                .Include(we => we.Employee)
                .Where(we => we.EndTime == null)
                .ToListAsync();

            return new DashboardOverviewDto
            {
                ActiveWorkers = activeWorkers,
                ActiveMachines = activeMachines,
                TotalWorkHoursToday = Math.Round(totalWorkHours, 2),
                ActiveMachineEvents = activeMachineEvents.Count,
                ActiveWorkerEvents = activeWorkerEvents.Count,
                CurrentTime = now
            };
        }

        // GET: api/dashboard/shift-status
        [HttpGet("shift-status")]
        public async Task<ActionResult<List<ShiftStatusDto>>> GetShiftStatus()
        {
            var today = DateTime.Today;
            var now = DateTime.Now;

            // ShiftAssignments kaldırıldı - Sadece aktif vardiyayı göster
            var activeShift = await _context.Shifts.FirstOrDefaultAsync(s => s.IsActive);
            
            var shiftGroups = activeShift != null 
                ? new List<ShiftStatusDto> 
                {
                    new ShiftStatusDto
                    {
                        ShiftId = activeShift.Id,
                        ShiftName = activeShift.Name,
                        StartTime = activeShift.StartTime,
                        EndTime = activeShift.EndTime,
                        AssignedEmployeeCount = 0, // Artık atama yok
                        IsCurrentlyActive = IsShiftCurrentlyActive(activeShift.StartTime, activeShift.EndTime, now),
                        Employees = new List<EmployeeDto>() // Artık atama yok
                    }
                }
                : new List<ShiftStatusDto>();

            return shiftGroups;
        }

        // GET: api/dashboard/machine-status
        [HttpGet("machine-status")]
        public async Task<ActionResult<List<MachineStatusDto>>> GetMachineStatus()
        {
            var machines = await _context.Machines
                .Where(m => m.IsActive)
                .ToListAsync();

            var machineStatusList = new List<MachineStatusDto>();

            foreach (var machine in machines)
            {
                // Aktif çalışan sayısı
                var activeWorkerCount = await _context.WorkSessions
                    .Where(ws => ws.MachineId == machine.Id && ws.IsActive && ws.EndTime == null)
                    .CountAsync();

                // Aktif makine olayı var mı
                var activeEvent = await _context.MachineEvents
                    .FirstOrDefaultAsync(me => me.MachineId == machine.Id && me.EndTime == null);

                // Son PLC verisi
                var lastPLCData = await _context.PLCData
                    .Where(pd => pd.MachineId == machine.Id)
                    .OrderByDescending(pd => pd.Timestamp)
                    .FirstOrDefaultAsync();

                machineStatusList.Add(new MachineStatusDto
                {
                    MachineId = machine.Id,
                    MachineName = machine.Name,
                    ActiveWorkerCount = activeWorkerCount,
                    IsRunning = lastPLCData?.IsRunning ?? false,
                    HasActiveEvent = activeEvent != null,
                    ActiveEventType = activeEvent?.EventType.ToString(),
                    LastUpdate = lastPLCData?.Timestamp
                });
            }

            return machineStatusList;
        }

        private bool IsShiftCurrentlyActive(TimeOnly startTime, TimeOnly endTime, DateTime now)
        {
            var currentTime = TimeOnly.FromDateTime(now);

            // Normal vardiya (08:00-18:00 gibi)
            if (startTime < endTime)
            {
                return currentTime >= startTime && currentTime <= endTime;
            }
            // Gece vardiyası (22:00-06:00 gibi)
            else
            {
                return currentTime >= startTime || currentTime <= endTime;
            }
        }
    }

    public class DashboardOverviewDto
    {
        public int ActiveWorkers { get; set; }
        public int ActiveMachines { get; set; }
        public double TotalWorkHoursToday { get; set; }
        public int ActiveMachineEvents { get; set; }
        public int ActiveWorkerEvents { get; set; }
        public DateTime CurrentTime { get; set; }
    }

    public class ShiftStatusDto
    {
        public int ShiftId { get; set; }
        public string ShiftName { get; set; } = string.Empty;
        public TimeOnly StartTime { get; set; }
        public TimeOnly EndTime { get; set; }
        public int AssignedEmployeeCount { get; set; }
        public bool IsCurrentlyActive { get; set; }
        public List<EmployeeDto> Employees { get; set; } = new List<EmployeeDto>();
    }

    public class MachineStatusDto
    {
        public int MachineId { get; set; }
        public string MachineName { get; set; } = string.Empty;
        public int ActiveWorkerCount { get; set; }
        public bool IsRunning { get; set; }
        public bool HasActiveEvent { get; set; }
        public string? ActiveEventType { get; set; }
        public DateTime? LastUpdate { get; set; }
    }

    public class EmployeeDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string CardNumber { get; set; } = string.Empty;
    }
}
