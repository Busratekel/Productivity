using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;
using System.Text.Json.Serialization;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class WorkerEventsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

    public WorkerEventsController(ProductivityDbContext context)
    {
        _context = context;
    }

    // GET: api/workerevents (Tüm WorkerEvents)
    [HttpGet]
    public async Task<ActionResult<IEnumerable<WorkerEvent>>> GetAll()
    {
        var events = await _context.WorkerEvents
            .Include(we => we.Employee)
            .OrderByDescending(we => we.StartTime)
            .ToListAsync();

        return Ok(events);
    }

    // Çalışan olayı başlat (mola, arıza vs.)
        [HttpPost("start")]
        public async Task<IActionResult> StartWorkerEvent([FromBody] StartWorkerEventRequest request)
        {
            try
            {
                // Çalışanın aktif iş oturumu var mı kontrol et
                var activeSession = await _context.WorkSessions
                    .FirstOrDefaultAsync(ws => ws.EmployeeId == request.EmployeeId && ws.IsActive && ws.EndTime == null);

                if (activeSession == null)
                {
                    return BadRequest("Çalışanın aktif iş oturumu bulunamadı");
                }

                // Aynı tipte açık olay var mı kontrol et
                var existingEvent = await _context.WorkerEvents
                    .FirstOrDefaultAsync(we => we.EmployeeId == request.EmployeeId && 
                                             we.EventType == request.EventType && 
                                             we.EndTime == null);

                if (existingEvent != null)
                {
                    return BadRequest("Bu tipte zaten açık bir olay var");
                }

                // ÖNEMLİ: WorkSession'ı kapat (makine mantığı gibi)
                // Çalışan molaya çıktı → çalışma durdu
                var now = DateTime.Now;
                activeSession.EndTime = now;
                activeSession.DurationHours = (now - activeSession.StartTime).TotalHours;
                activeSession.EndReason = request.Reason;
                activeSession.IsActive = false;
                _context.WorkSessions.Update(activeSession);

                var workerEvent = new WorkerEvent
                {
                    EmployeeId = request.EmployeeId,
                    WorkSessionId = activeSession.Id, // WorkSessionId ekle
                    EventType = request.EventType,
                    StartTime = now,
                    Description = request.Description,
                    Reason = request.Reason // Reason ekle
                };

                _context.WorkerEvents.Add(workerEvent);
                await _context.SaveChangesAsync();

                return Ok(new { message = "Çalışan olayı başlatıldı", eventId = workerEvent.Id });
            }
            catch (Exception ex)
            {
                var innerMsg = ex.InnerException?.Message ?? "No inner exception";
                return StatusCode(500, new { error = ex.Message, innerError = innerMsg });
            }
        }

        // Çalışan olayı bitir (EventId ile)
        [HttpPost("end")]
        public async Task<IActionResult> EndWorkerEvent([FromBody] EndWorkerEventRequest request)
        {
            try
            {
                WorkerEvent? workerEvent = null;
                
                // EventId varsa ona göre bul
                if (request.EventId.HasValue && request.EventId.Value > 0)
                {
                    workerEvent = await _context.WorkerEvents
                        .FirstOrDefaultAsync(we => we.Id == request.EventId.Value && we.EndTime == null);
                }
                // EmployeeId varsa, o çalışanın açık event'ini bul
                else if (request.EmployeeId.HasValue && request.EmployeeId.Value > 0)
                {
                    workerEvent = await _context.WorkerEvents
                        .Where(we => we.EmployeeId == request.EmployeeId.Value && we.EndTime == null)
                        .OrderByDescending(we => we.StartTime)
                        .FirstOrDefaultAsync();
                }

                if (workerEvent == null)
                {
                    return BadRequest("Açık çalışan olayı bulunamadı");
                }

                var now = DateTime.Now;
                workerEvent.EndTime = now;
                if (!string.IsNullOrEmpty(request.Reason))
                {
                    workerEvent.Reason = request.Reason;
                }

                _context.WorkerEvents.Update(workerEvent);

                // ÖNEMLİ: Yeni WorkSession aç (makine mantığı gibi)
                // Çalışan moladan döndü → yeni çalışma başladı
                // Eski WorkSession'dan bilgileri al
                var oldSession = await _context.WorkSessions
                    .FirstOrDefaultAsync(ws => ws.Id == workerEvent.WorkSessionId);

                if (oldSession != null)
                {
                    var newSession = new WorkSession
                    {
                        EmployeeId = workerEvent.EmployeeId,
                        MachineId = oldSession.MachineId,
                        TailoringStationId = oldSession.TailoringStationId,
                        PackagingStationId = oldSession.PackagingStationId,
                        WorkType = oldSession.WorkType,
                        ProductName = oldSession.ProductName,
                        PackagingType = oldSession.PackagingType,
                        ProductionOrderId = oldSession.ProductionOrderId,
                        StartTime = now,
                        IsActive = true
                    };

                    _context.WorkSessions.Add(newSession);
                }

                await _context.SaveChangesAsync();

                return Ok(new { message = "Çalışan moladan döndü, yeni WorkSession başlatıldı", eventId = workerEvent.Id });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = ex.Message });
            }
        }

        // Çalışanın aktif olaylarını getir
        [HttpGet("active/{employeeId}")]
        public async Task<IActionResult> GetActiveWorkerEvents(int employeeId)
        {
            try
            {
                var activeEvents = await _context.WorkerEvents
                    .Where(we => we.EmployeeId == employeeId && we.EndTime == null)
                    .Select(we => new
                    {
                        we.Id,
                        we.EventType,
                        we.StartTime,
                        we.Description
                    })
                    .ToListAsync();

                return Ok(activeEvents);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = ex.Message });
            }
        }

        // Çalışanın tüm olaylarını getir
        [HttpGet("employee/{employeeId}")]
        public async Task<IActionResult> GetWorkerEvents(int employeeId, [FromQuery] DateTime? startDate, [FromQuery] DateTime? endDate)
        {
            try
            {
                var query = _context.WorkerEvents
                    .Where(we => we.EmployeeId == employeeId);

                if (startDate.HasValue)
                    query = query.Where(we => we.StartTime >= startDate.Value);

                if (endDate.HasValue)
                    query = query.Where(we => we.StartTime <= endDate.Value);

                var events = await query
                    .OrderByDescending(we => we.StartTime)
                    .Select(we => new
                    {
                        we.Id,
                        we.WorkSessionId, // WorkSessionId ekle
                        we.EventType,
                        we.StartTime,
                        we.EndTime,
                        we.Description,
                        we.Reason,
                        Duration = we.EndTime.HasValue ? 
                            (we.EndTime.Value - we.StartTime).TotalMinutes : 
                            (DateTime.Now - we.StartTime).TotalMinutes
                    })
                    .ToListAsync();

                return Ok(events);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = ex.Message });
            }
        }
    }

    public class StartWorkerEventRequest
    {
        public int EmployeeId { get; set; }
        public WorkerEventType EventType { get; set; }
        public string? Description { get; set; }
        [JsonPropertyName("reason")]
        public string? Reason { get; set; } // Reason ekle
    }

    public class EndWorkerEventRequest
    {
        public int? EventId { get; set; }  // Opsiyonel
        public int? EmployeeId { get; set; }  // Opsiyonel - EventId yoksa kullan
        public string? Reason { get; set; }
    }
}