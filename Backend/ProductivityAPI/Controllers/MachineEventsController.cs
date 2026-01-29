using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Hubs;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MachineEventsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly IHubContext<ProductivityHub> _hubContext;

        public MachineEventsController(ProductivityDbContext context, IHubContext<ProductivityHub> hubContext)
        {
            _context = context;
            _hubContext = hubContext;
        }

        // GET: api/machineevents
        [HttpGet]
        public async Task<ActionResult<IEnumerable<MachineEvent>>> GetMachineEvents()
        {
            return await _context.MachineEvents
                .Include(me => me.Machine)
                .OrderByDescending(me => me.StartTime)
                .ToListAsync();
        }

        // GET: api/machineevents/machine/5
        [HttpGet("machine/{machineId}")]
        public async Task<ActionResult<IEnumerable<MachineEvent>>> GetMachineEvents(int machineId)
        {
            return await _context.MachineEvents
                .Include(me => me.Machine)
                .Where(me => me.MachineId == machineId)
                .OrderByDescending(me => me.StartTime)
                .ToListAsync();
        }

        // POST: api/machineevents/start
        // YENİ MANTIK: Makine durdu, duruş sebebi kaydı başlatılıyor
        [HttpPost("start")]
        public async Task<ActionResult<MachineEvent>> StartMachineEvent([FromBody] StartMachineEventRequest request)
        {
            // Önce aktif bir event var mı kontrol et
            var activeEvent = await _context.MachineEvents
                .FirstOrDefaultAsync(me => me.MachineId == request.MachineId && me.EndTime == null);

            if (activeEvent != null)
            {
                return BadRequest("Bu makine için zaten aktif bir duruş kaydı var.");
            }

            // EventType zorunlu (duruş sebebi)
            if (!request.EventType.HasValue)
            {
                return BadRequest("Duruş sebebi (EventType) zorunludur.");
            }
            
            // Yeni duruş kaydı başlat
            var machineEvent = new MachineEvent
            {
                MachineId = request.MachineId,
                EventType = request.EventType.Value,
                StartTime = DateTime.Now,
                Description = request.Description,
                Reason = null // Sebep başta null, sadece kullanıcı seçerse veya otomatik atama yapılırsa dolacak
            };

            _context.MachineEvents.Add(machineEvent);
            await _context.SaveChangesAsync();

            // SignalR ile bildirim gönder
            await _hubContext.Clients.All.SendAsync("MachineEventStarted", 
                machineEvent.Id, request.MachineId, machineEvent.EventType.ToString(), machineEvent.StartTime);

            return CreatedAtAction("GetMachineEvent", new { id = machineEvent.Id }, machineEvent);
        }

        // POST: api/machineevents/end
        // Duruş kaydını kapat
        [HttpPost("end")]
        public async Task<IActionResult> EndMachineEvent([FromBody] EndMachineEventRequest request)
        {
            var machineEvent = await _context.MachineEvents
                .FirstOrDefaultAsync(me => me.MachineId == request.MachineId && me.EndTime == null);

            if (machineEvent == null)
            {
                return NotFound("Aktif duruş kaydı bulunamadı.");
            }

            machineEvent.EndTime = DateTime.Now;

            // Sebep kontrolü: Eğer sebep yoksa ve event süresi > 60sn ise 'Sebep Seçilemedi' ata
            var durationSeconds = (machineEvent.EndTime.Value - machineEvent.StartTime).TotalSeconds;
            if (string.IsNullOrEmpty(request.Reason) && string.IsNullOrEmpty(machineEvent.Reason) && durationSeconds >= 60)
            {
                machineEvent.Reason = "Sebep Seçilemedi";
            }
            else if (!string.IsNullOrEmpty(request.Reason))
            {
                machineEvent.Reason = request.Reason; // Ek açıklama varsa güncelle
            }

            _context.MachineEvents.Update(machineEvent);
            await _context.SaveChangesAsync();

            // SignalR ile bildirim gönder
            await _hubContext.Clients.All.SendAsync("MachineEventEnded", 
                machineEvent.Id, request.MachineId, machineEvent.EventType.ToString(), machineEvent.EndTime);

            return NoContent();
        }

        // GET: api/machineevents/5
        [HttpGet("{id}")]
        public async Task<ActionResult<MachineEvent>> GetMachineEvent(int id)
        {
            var machineEvent = await _context.MachineEvents
                .Include(me => me.Machine)
                .FirstOrDefaultAsync(me => me.Id == id);

            if (machineEvent == null)
            {
                return NotFound();
            }

            return machineEvent;
        }

        // POST: api/machineevents/update-reason
        // YENİ: Açık MachineEvent'in Reason'ını güncelle (1dk altı duruşlar için)
        [HttpPost("update-reason")]
        public async Task<IActionResult> UpdateReason([FromBody] UpdateReasonRequest request)
        {
            var openEvent = await _context.MachineEvents
                .Where(e => e.MachineId == request.MachineId && e.EndTime == null)
                .FirstOrDefaultAsync();

            if (openEvent == null)
            {
                return NotFound(new { Error = "Açık MachineEvent bulunamadı" });
            }

            openEvent.Reason = request.Reason;
            
            // EventType'ı Reason'a göre belirle
            openEvent.EventType = request.Reason switch
            {
                "Makine Arızası" => MachineEventType.Arıza,
                "İplik Değişimi" => MachineEventType.İplikDeğişimi,
                "Tanımsız Duruş" => MachineEventType.Tanımsız,
                _ => MachineEventType.Diğer
            };
            
            _context.MachineEvents.Update(openEvent);
            await _context.SaveChangesAsync();
            
            // ÖNEMLİ: O makinedeki çalışanların WorkerEvent Reason'larını da güncelle
            var workerEvents = await _context.WorkerEvents
                .Include(we => we.WorkSession)
                .Where(we => we.WorkSession!.MachineId == request.MachineId 
                          && we.EndTime == null 
                          && we.Reason == "Makine Durdu")
                .ToListAsync();
            
            foreach (var workerEvent in workerEvents)
            {
                workerEvent.Reason = $"Makine Durdu: {request.Reason}";
                _context.WorkerEvents.Update(workerEvent);
            }
            await _context.SaveChangesAsync();

            return Ok(new { Message = $"MachineEvent ve {workerEvents.Count} WorkerEvent Reason güncellendi: {request.Reason}" });
        }


        // GET: api/machineevents/open
        [HttpGet("open")]
        public async Task<ActionResult<IEnumerable<object>>> GetOpenMachineEvents()
        {
            var openEvents = await _context.MachineEvents
                .Where(me => me.EndTime == null && (me.Reason == null || me.Reason == ""))
                .Select(me => new {
                    eventId = me.Id,
                    machineId = me.MachineId,
                    startTime = me.StartTime,
                    eventType = me.EventType,
                    description = me.Description
                })
                .ToListAsync();
            return Ok(openEvents);
        }
        private string GetEventReason(MachineEventType eventType)
        {
            return eventType switch
            {
                // TopluMola KALDIRILDI
                MachineEventType.Arıza => "Arıza",
                MachineEventType.İplikDeğişimi => "İplik değişimi",
                MachineEventType.Diğer => "Diğer",
                MachineEventType.Tanımsız => "Tanımsız Duruş",
                _ => "Bilinmeyen"
            };
        }
    }

    public class StartMachineEventRequest
    {
        public int MachineId { get; set; }
        public MachineEventType? EventType { get; set; } // ZORUNLU: TopluMola, Arıza, İplikDeğişimi, Diğer
        public string? Description { get; set; }
    }

    public class EndMachineEventRequest
    {
        public int MachineId { get; set; }
        public string? Reason { get; set; } // Ek açıklama (opsiyonel)
    }

    public class UpdateReasonRequest
    {
        public int MachineId { get; set; }
        public string Reason { get; set; } = string.Empty;
    }
}
