using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Hubs;
using ProductivityAPI.Models;
using ProductivityAPI.Services;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MachineEventsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly IHubContext<ProductivityHub> _hubContext;
        private readonly IPLCService _plcService;

        public MachineEventsController(ProductivityDbContext context, IHubContext<ProductivityHub> hubContext, IPLCService plcService)
        {
            _context = context;
            _hubContext = hubContext;
            _plcService = plcService;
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
            Console.WriteLine($"[MachineEventsController] Event açma isteği: MachineId={request.MachineId}, EventType={request.EventType}, Description={request.Description}");
            var machine = await _context.Machines.FirstOrDefaultAsync(m => m.Id == request.MachineId);
            var now = DateTime.Now;
            var activeShift = await _context.Shifts.FirstOrDefaultAsync(s => s.IsActive);

            if (machine == null || !machine.isPlannedToWork || !machine.scheduleStartDate.HasValue || !machine.scheduleEndDate.HasValue
                || now < machine.scheduleStartDate.Value || now > machine.scheduleEndDate.Value
                || activeShift == null || !ShiftHelper.IsInShift(now, activeShift))
            {
                Console.WriteLine($"[MachineEventsController] HATA: MachineId={request.MachineId} planlı değil veya mesai saatinde değil, event açılamaz!");
                return BadRequest("Makine planlı değil veya mesai saatinde değilken event açılamaz.");
            }
            using (var transaction = await _context.Database.BeginTransactionAsync())
            {
                
                // Önce aktif bir event var mı kontrol et (transaction içinde)
                var activeEvent = await _context.MachineEvents
                    .Where(me => me.MachineId == request.MachineId && me.EndTime == null)
                    .FirstOrDefaultAsync();

                if (activeEvent != null)
                {
                    Console.WriteLine($"[MachineEventsController] HATA: MachineId={request.MachineId} için zaten açık event var! (EventId={activeEvent.Id})");
                    return BadRequest("Bu makine için zaten aktif bir duruş kaydı var.");
                }

                // EventType zorunlu (duruş sebebi)
                if (!request.EventType.HasValue)
                {
                    Console.WriteLine($"[MachineEventsController] HATA: MachineId={request.MachineId} için EventType zorunlu!");
                    return BadRequest("Duruş sebebi (EventType) zorunludur.");
                }

                // --- YENİ: Event açılmadan önce açık MachineSession varsa kapat ---
                var openSession = await _context.MachineSessions
                    .Where(ms => ms.MachineId == request.MachineId && ms.EndTime == null)
                    .FirstOrDefaultAsync();
                if (openSession != null)
                {
                    openSession.EndTime = DateTime.Now;
                    openSession.IsActive = false;
                    openSession.EndReason = "Event Açıldı (Otomatik Kapatma)";
                    _context.MachineSessions.Update(openSession);
                    await _context.SaveChangesAsync();
                    // Kapatma işlemi tamamlandıktan sonra yeni session açılacaksa tekrar kontrol yapılmalı
                    Console.WriteLine($"[MachineEventsController] UYARI: MachineId={request.MachineId} için açık MachineSession kapatıldı (SessionId={openSession.Id})");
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

                // --- PLC KİLİDİ SETLE (Makineyi kilitle) ---
                await _plcService.LockMachineAsync(request.MachineId);

                await transaction.CommitAsync();

                Console.WriteLine($"[MachineEventsController] BAŞARILI: MachineId={request.MachineId} için event açıldı! EventId={machineEvent.Id}");

                // SignalR ile bildirim gönder
                await _hubContext.Clients.All.SendAsync("MachineEventStarted", 
                    machineEvent.Id, request.MachineId, machineEvent.EventType.ToString(), machineEvent.StartTime);

                return CreatedAtAction("GetMachineEvent", new { id = machineEvent.Id }, machineEvent);
            }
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


            // 1 dk kuralı: Eğer event süresi <= 60sn ise sebep her zaman "Tanımsız Duruş" olmalı
            var durationSeconds = (machineEvent.EndTime.Value - machineEvent.StartTime).TotalSeconds;
            if (durationSeconds <= 60)
            {
                machineEvent.Reason = "Tanımsız Duruş";
                machineEvent.EventType = MachineEventType.Tanımsız;
            }
            else if (!string.IsNullOrEmpty(request.Reason))
            {
                machineEvent.Reason = request.Reason;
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
                .Where(e => e.MachineId == request.MachineId && e.Id == request.EventId && e.EndTime == null)
                .FirstOrDefaultAsync();
            var isRunning = await _plcService.IsMachineRunningAsync(request.MachineId);

            if (openEvent == null)
            {
                return NotFound(new { Error = "Açık MachineEvent bulunamadı" });
            }

            openEvent.Reason = request.Reason;
            openEvent.Description = "Sebep Seçildi: " + openEvent.Reason;
            if(isRunning)
             {
                openEvent.EndTime = DateTime.Now;
             }
             else
             {
                openEvent.EndTime = null; // Makine hala duruyorsa EndTime null kalır
             }
            // EventType'ı Reason'a göre belirle
            openEvent.EventType = request.Reason switch
            {
                "Makine Arızası" => MachineEventType.Arıza,
                "İplik Değişimi" => MachineEventType.İplikDeğişimi,
                "Tanımsız Duruş" => MachineEventType.Tanımsız,
                "Makine durdu" => MachineEventType.Tanımsız,
                _ => MachineEventType.Tanımsız // Varsayılan olarak Tanımsız ata
            };

            _context.MachineEvents.Update(openEvent);
            await _context.SaveChangesAsync();

            // PLC kilidini kaldır
            await _plcService.UnlockMachineAsync(request.MachineId);

            // O makinedeki çalışanların WorkerEvent Reason'larını da güncelle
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

            // Event kapandıktan sonra makine çalışıyorsa session otomatik aç
            var machine = await _context.Machines.FirstOrDefaultAsync(m => m.Id == request.MachineId);
            if (machine != null && await _plcService.IsMachineRunningAsync(machine.Id))
            {
                var anyOpenSession = await _context.MachineSessions.AnyAsync(ms => ms.MachineId == request.MachineId && ms.EndTime == null);
                if (!anyOpenSession)
                {
                    var session = new MachineSession
                    {
                        MachineId = request.MachineId,
                        StartTime = DateTime.Now,
                        IsActive = true,
                        Status = MachineSessionStatus.Aktif
                    };
                    _context.MachineSessions.Add(session);
                    await _context.SaveChangesAsync();
                }
            }

            return Ok(new { Message = $"MachineEvent kapatıldı, PLC kilidi kaldırıldı ve {workerEvents.Count} WorkerEvent Reason güncellendi: {request.Reason}" });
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
    }

    public class StartMachineEventRequest
    {
        public int MachineId { get; set; }
        public MachineEventType? EventType { get; set; } // ZORUNLU: TopluMola, Arıza, İplikDeğişimi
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
        public int EventId { get; set; }
        public string Reason { get; set; } = string.Empty;
    }
}
