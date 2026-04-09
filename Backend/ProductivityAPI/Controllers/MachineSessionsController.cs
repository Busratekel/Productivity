using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MachineSessionsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly ILogger<MachineSessionsController> _logger;

        public MachineSessionsController(ProductivityDbContext context, ILogger<MachineSessionsController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // GET: api/machinesessions
        [HttpGet]
        public async Task<ActionResult<IEnumerable<MachineSession>>> GetMachineSessions(
            [FromQuery] DateTime? start = null,
            [FromQuery] DateTime? end = null,
            [FromQuery] int? machineId = null)
        {
            var query = _context.MachineSessions
                .Include(ms => ms.Machine)
                .Include(ms => ms.ProductionOrder)
                .AsQueryable();

            if (start.HasValue)
            {
                query = query.Where(ms => ms.StartTime >= start.Value);
            }

            if (end.HasValue)
            {
                query = query.Where(ms => ms.StartTime <= end.Value);
            }

            if (machineId.HasValue)
            {
                query = query.Where(ms => ms.MachineId == machineId.Value);
            }

            return await query
                .OrderByDescending(ms => ms.StartTime)
                .ToListAsync();
        }

        // GET: api/machinesessions/5
        [HttpGet("{id}")]
        public async Task<ActionResult<MachineSession>> GetMachineSession(int id)
        {
            var machineSession = await _context.MachineSessions
                .Include(ms => ms.Machine)
                .Include(ms => ms.ProductionOrder)
                .FirstOrDefaultAsync(ms => ms.Id == id);

            if (machineSession == null)
            {
                return NotFound();
            }

            return machineSession;
        }

        // GET: api/machinesessions/machine/7
        [HttpGet("machine/{machineId}")]
        public async Task<ActionResult<IEnumerable<MachineSession>>> GetByMachine(int machineId)
        {
            return await _context.MachineSessions
                .Include(ms => ms.Machine)
                .Include(ms => ms.ProductionOrder)
                .Where(ms => ms.MachineId == machineId)
                .OrderByDescending(ms => ms.StartTime)
                .ToListAsync();
        }

        // GET: api/machinesessions/active/{machineId}
        [HttpGet("active/{machineId}")]
        public async Task<ActionResult<MachineSession>> GetActiveMachineSession(int machineId)
        {
            var activeSession = await _context.MachineSessions
                .Include(ms => ms.Machine)
                .Include(ms => ms.ProductionOrder)
                .FirstOrDefaultAsync(ms => ms.MachineId == machineId && ms.EndTime == null);

            if (activeSession == null)
            {
                return NotFound("Aktif makine seansı bulunamadı.");
            }

            return activeSession;
        }

        // POST: api/machinesessions/update-production
        [HttpPost("update-production")]
        public async Task<IActionResult> UpdateProduction([FromBody] UpdateMachineProductionRequest request)
        {
            var machineSession = await _context.MachineSessions
                .FirstOrDefaultAsync(ms => ms.MachineId == request.MachineId && ms.EndTime == null);

            if (machineSession == null)
            {
                return NotFound("Aktif makine seansı bulunamadı.");
            }

            machineSession.ProductionCount = request.ProductionCount;
            _context.MachineSessions.Update(machineSession);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        // POST: api/machinesessions/close
        [HttpPost("close")]
        public async Task<IActionResult> CloseMachineSession([FromBody] CloseMachineSessionRequest request)
        {
            // MachineSession ve event açma/kapama işlemleri kaldırıldı. Sadece PLCMonitoringService handle fonksiyonunda yapılacak.
            return BadRequest("Session/event açma veya kapama işlemi bu endpoint üzerinden desteklenmiyor. Lütfen sistem yöneticisine başvurun.");
        }
    }

    public class UpdateMachineProductionRequest
    {
        public int MachineId { get; set; }
        public int ProductionCount { get; set; }
    }

    public class CloseMachineSessionRequest
    {
        public int MachineId { get; set; }
        public string? Reason { get; set; }
    }
}

