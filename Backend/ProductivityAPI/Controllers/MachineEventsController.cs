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

        public MachineEventsController(
            ProductivityDbContext context,
            IHubContext<ProductivityHub> hubContext,
            IPLCService plcService)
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
            // Event ve session açma işlemleri kaldırıldı. Sadece PLCMonitoringService handle fonksiyonunda yapılacak.
            return BadRequest("Event açma işlemi bu endpoint üzerinden desteklenmiyor. Lütfen sistem yöneticisine başvurun.");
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


            // Sadece manuel kapama: Event'i kapat, sebep varsa güncelle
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

            // // --- WorkerEvent'leri kapat ve yeni WorkSession aç ---
            // var openWorkerEvents = await _context.WorkerEvents
            //     .Include(we => we.WorkSession)
            //     .Where(we => we.WorkSession!.MachineId == request.MachineId && we.EndTime == null && we.EventType == WorkerEventType.MakineDuruşu)
            //     .ToListAsync();
            // var employeeIds = new List<int>();
            // foreach (var x in openWorkerEvents)
            // {
            //     x.EndTime = DateTime.Now;
            //     _context.WorkerEvents.Update(x);
            //     employeeIds.Add(x.WorkSession.EmployeeId);
            // }
            // await _context.SaveChangesAsync();
            // // Her çalışan için yeni WorkSession aç
            // foreach (var empId in employeeIds.Distinct())
            // {
            //     var newWs = new WorkSession
            //     {
            //         EmployeeId = empId,
            //         MachineId = request.MachineId,
            //         StartTime = DateTime.Now,
            //         IsActive = true,
            //         Status = WorkSessionStatus.Aktif
            //     };
            //     _context.WorkSessions.Add(newWs);
            // }
            // await _context.SaveChangesAsync();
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
                "Operatör Molası" => MachineEventType.OperatorMolasi,
                "Üretim Planı Değişikliği" => MachineEventType.UretimPlaniDegisikligi,
                "Tanımsız Duruş" => MachineEventType.Tanımsız,
                "Makine durdu" => MachineEventType.Tanımsız,
                "Ürün Değişimi" => MachineEventType.UrunDegisimi,
                "Tıkanma" => MachineEventType.Tikanma,
                "Elyaf Sarma" => MachineEventType.ElyafSarma,
                _ => MachineEventType.Tanımsız // Varsayılan olarak Tanımsız ata
            };

            _context.MachineEvents.Update(openEvent);
            await _context.SaveChangesAsync();

            // PLC kilidini kaldır
            await _plcService.UnlockMachineAsync(request.MachineId);

            // // --- WorkerEvent'leri kapat ve yeni WorkSession aç ---
            // var openWorkerEvents = await _context.WorkerEvents
            //     .Include(we => we.WorkSession)
            //     .Where(we => we.WorkSession!.MachineId == request.MachineId && we.EndTime == null && we.EventType == WorkerEventType.MakineDuruşu)
            //     .ToListAsync();
            // var employeeIds = new List<int>();
            // foreach (var x in openWorkerEvents)
            // {
            //     x.EndTime = DateTime.Now;
            //     x.Reason = $"Makine Durdu: {request.Reason}";
            //     _context.WorkerEvents.Update(x);
            //     employeeIds.Add(x.WorkSession.EmployeeId);
            // }
            // await _context.SaveChangesAsync();
            // // Her çalışan için yeni WorkSession aç
            // foreach (var empId in employeeIds.Distinct())
            // {
            //     var newWs = new WorkSession
            //     {
            //         EmployeeId = empId,
            //         MachineId = request.MachineId,
            //         StartTime = DateTime.Now,
            //         IsActive = true,
            //         Status = WorkSessionStatus.Aktif
            //     };
            //     _context.WorkSessions.Add(newWs);
            // }
            // await _context.SaveChangesAsync();
            return Ok(new { Message = $"MachineEvent kapatıldı, PLC kilidi kaldırıldı ve  yeni WorkSession açıldı: {request.Reason}" });
        }


        // GET: api/machineevents/open
        [HttpGet("open")]
        public async Task<ActionResult<IEnumerable<object>>> GetOpenMachineEvents()
        {
            var now = DateTime.Now;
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
            // Popup yalnızca 60sn dolmuş eventler için
            var popupEvents = openEvents
                .Where(me => (now - me.startTime).TotalSeconds >= 60)
                .ToList();
            return Ok(popupEvents);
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
