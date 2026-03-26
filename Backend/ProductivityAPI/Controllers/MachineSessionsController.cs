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

            // PLC sinyali geldiğinde WorkSession.Status'u Aktif yap
            var sessions = await _context.WorkSessions
                .Where(ws => ws.MachineId == request.MachineId && ws.Status == WorkSessionStatus.MakineBaşlatılmadı && ws.EndTime == null)
                .ToListAsync();
            foreach (var ws in sessions)
            {
                ws.Status = WorkSessionStatus.Aktif;
                _context.WorkSessions.Update(ws);
            }

            await _context.SaveChangesAsync();

            return NoContent();
        }

        // POST: api/machinesessions/close
        [HttpPost("close")]
        public async Task<IActionResult> CloseMachineSession([FromBody] CloseMachineSessionRequest request)
        {
            var machineSession = await _context.MachineSessions
                .FirstOrDefaultAsync(ms => ms.MachineId == request.MachineId && ms.EndTime == null);

            var now = DateTime.Now;

            // MachineSession varsa kapat
            if (machineSession != null)
            {
                machineSession.EndTime = now;
                machineSession.IsActive = false;
                machineSession.EndReason = request.Reason ?? "Makine durdu";
                _context.MachineSessions.Update(machineSession);
                _logger.LogInformation($"🛑 MachineSession #{machineSession.Id} kapatıldı");
            }

            // ÖNEMLİ: MachineSession olmasa bile WorkSession'ları kapat!
            // Çünkü makine durdu ve çalışanlar molaya çıkmalı
            // NOT: IsActive kontrolü YOK - çünkü başka bir yer IsActive=false yapmış olabilir
            // Sadece EndTime=null kontrolü yeterli (henüz kapatılmamış)
            var activeSessions = await _context.WorkSessions
                .Where(ws => ws.MachineId == request.MachineId && ws.EndTime == null)
                .ToListAsync();

            _logger.LogInformation($"🔍 DEBUG: Makine {request.MachineId} için {activeSessions.Count} açık session bulundu (IsActive kontrolü YOK)");

            // ÖNCE WorkSession'ları kapat (SaveChanges ile kaydet)
            foreach (var session in activeSessions)
            {
                session.EndTime = now;
                session.DurationHours = (now - session.StartTime).TotalHours;
                session.EndReason = request.Reason;
                session.IsActive = false;
                _context.WorkSessions.Update(session);
                _logger.LogInformation($"🛑 Çalışan #{session.EmployeeId} - WorkSession kapatıldı (Sebep: {request.Reason})");
            }
            await _context.SaveChangesAsync();

            // SONRA her çalışan için WorkerEvent oluştur (direkt ekle, API çağırmadan)
            foreach (var session in activeSessions)
            {
                var workerEvent = new WorkerEvent
                {
                    EmployeeId = session.EmployeeId,
                    WorkSessionId = session.Id,
                    EventType= WorkerEventType.MakineArızası,
                    StartTime = now,
                    Reason = $"Makine Durdu: {request.Reason}",
                    CreatedAt = now
                };
                _context.WorkerEvents.Add(workerEvent);
                _logger.LogInformation($"✅ Çalışan #{session.EmployeeId} - WorkerEvent oluşturuldu (Reason: {workerEvent.Reason})");
            }
            await _context.SaveChangesAsync();

            var machineSessionInfo = machineSession != null ? $"MachineSession #{machineSession.Id} kapatıldı" : "MachineSession yoktu";
            _logger.LogInformation($"🛑 Makine {request.MachineId} durdu - {machineSessionInfo} - {activeSessions.Count} çalışan etkilendi");

            return NoContent();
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

