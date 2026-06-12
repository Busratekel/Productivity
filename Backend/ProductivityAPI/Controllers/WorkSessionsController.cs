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
    public class WorkSessionsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly IHubContext<ProductivityHub> _hubContext;

        private readonly PLCService _plcService;

        public WorkSessionsController(ProductivityDbContext context, IHubContext<ProductivityHub> hubContext, PLCService plcService)
        {
            _context = context;
            _hubContext = hubContext;
            _plcService = plcService;
        }

        // GET: api/worksessions
        [HttpGet]
        public async Task<ActionResult<IEnumerable<WorkSession>>> GetWorkSessions()
        {
            return await _context.WorkSessions
                .Include(ws => ws.Employee)
                .Include(ws => ws.Machine)
                .Where(ws => ws.IsActive)
                .ToListAsync();
        }

        // GET: api/worksessions/active
        [HttpGet("active")]
        public async Task<ActionResult<IEnumerable<WorkSession>>> GetActiveWorkSessions()
        {
            return await _context.WorkSessions
                .Include(ws => ws.Employee)
                .Include(ws => ws.Machine)
                .AsSplitQuery() // Perform split queries to avoid cartesian explosion if needed
                .Where(ws => ws.IsActive && ws.EndTime == null)
                .ToListAsync();
        }

        // GET: api/worksessions/active-for-machine?machineId=8 gibi makineye özel aktif çalışan
        [HttpGet("active-for-machine")]
        public async Task<ActionResult<object>> GetActiveWorkSessionForMachine([FromQuery] int machineId)
        {
            var session = await _context.WorkSessions
                .Include(ws => ws.Employee)
                .Where(ws => ws.IsActive && ws.EndTime == null && ws.MachineId == machineId)
                .OrderByDescending(ws => ws.StartTime)
                .FirstOrDefaultAsync();
            if (session == null)
                return Ok(new { employeeName = (string?)null });
            return Ok(new { employeeName = session.Employee != null ? session.Employee.Name : null });
        }

        // GET: api/worksessions/ended?start=2025-01-01&end=2025-01-31
        [HttpGet("ended")]
        public async Task<ActionResult<IEnumerable<WorkSession>>> GetEndedWorkSessions([FromQuery] DateTime? start, [FromQuery] DateTime? end)
        {
            var query = _context.WorkSessions
                .Include(ws => ws.Employee)
                .Include(ws => ws.Machine)
                .Where(ws => ws.EndTime != null)
                .AsQueryable();

            if (start.HasValue)
            {
                query = query.Where(ws => ws.EndTime! >= start.Value);
            }
            if (end.HasValue)
            {
                query = query.Where(ws => ws.EndTime! < end.Value);
            }

            return await query
                .OrderByDescending(ws => ws.EndTime)
                .ToListAsync();
        }

        // GET: api/worksessions/employee/5
        [HttpGet("employee/{employeeId}")]
        public async Task<ActionResult<IEnumerable<WorkSession>>> GetEmployeeWorkSessions(int employeeId)
        {
            return await _context.WorkSessions
                .Include(ws => ws.Employee)
                .Include(ws => ws.Machine)
                .Where(ws => ws.EmployeeId == employeeId)
                .OrderByDescending(ws => ws.StartTime)
                .ToListAsync();
        }

        // GET: api/worksessions/machine/5
        [HttpGet("machine/{machineId}")]
        public async Task<ActionResult<IEnumerable<WorkSession>>> GetMachineWorkSessions(int machineId)
        {
            return await _context.WorkSessions
                .Include(ws => ws.Employee)
                .Include(ws => ws.Machine)
                .Where(ws => ws.MachineId == machineId)
                .OrderByDescending(ws => ws.StartTime)
                .ToListAsync();
        }

        // POST: api/worksessions/start
        [HttpPost("start")]
        public async Task<ActionResult<WorkSession>> StartWorkSession([FromBody] StartWorkSessionRequest request)
         
        {
            var nowShiftCheck = DateTime.Now;
            if (!await IsWorkAllowedAtAsync(nowShiftCheck, request.MachineId))
            {
                return BadRequest("Şu anda vardiya saatleri dışında. Session açılamaz.");
            }
            // Önce çalışanın aktif oturumunu kontrol et
            var activeSession = await _context.WorkSessions
                .FirstOrDefaultAsync(ws => ws.EmployeeId == request.EmployeeId && ws.IsActive && ws.EndTime == null);

            if (activeSession != null)
            {
                // Önceki oturumu sonlandır (farklı istasyon/makineye geçiş)
                activeSession.EndTime = DateTime.Now;
                activeSession.DurationHours = (activeSession.EndTime.Value - activeSession.StartTime).TotalHours;
                activeSession.EndReason = $"{request.WorkType} değişimi";
                _context.WorkSessions.Update(activeSession);
            }

            // YALNIZCA yeni WorkSession başlatılırken açık WorkerEvent'leri kapat
            var openWorkerEvents = await _context.WorkerEvents
                .Where(we => we.EmployeeId == request.EmployeeId && we.EndTime == null)
                .ToListAsync();
            if (openWorkerEvents.Count > 0)
            {
                var now = DateTime.Now;
                foreach (var ev in openWorkerEvents) ev.EndTime = now;
                _context.WorkerEvents.UpdateRange(openWorkerEvents);
            }


            string? productNameToSet = request.ProductName;
            if (string.IsNullOrWhiteSpace(productNameToSet))
            {
                if (request.ProductionOrderId.HasValue)
                {
                    var productionOrder = await _context.ProductionOrders.FirstOrDefaultAsync(po => po.Id == request.ProductionOrderId.Value);
                    if (productionOrder != null)
                    {
                        productNameToSet = productionOrder.ProductName;
                        if (productionOrder.Status == "Planned")
                        {
                            productionOrder.Status = "InProgress";
                            productionOrder.ActualStartDate ??= DateTime.Now;
                        }
                        else if (!productionOrder.ActualStartDate.HasValue)
                        {
                            productionOrder.ActualStartDate = DateTime.Now;
                        }
                        productionOrder.UpdatedAt = DateTime.Now;
                        _context.ProductionOrders.Update(productionOrder);
                    }
                }
                else
                {
                    productNameToSet = "Emirsiz Çalışma";
                }
            }
            // PLC sinyali kontrolü (gerçek kontrol)
            bool plcIsRunning = false;
            if (request.MachineId.HasValue)
            {
                // PLC sinyali kontrolü
                plcIsRunning = await _plcService.IsMachineRunningAsync(request.MachineId.Value);
            }

            // Eğer sinyal yoksa statü 0 session açılır
            if (!plcIsRunning)
            {
                var openSession = await _context.WorkSessions.FirstOrDefaultAsync(ws => ws.MachineId == request.MachineId && ws.EmployeeId == request.EmployeeId && ws.IsActive && ws.EndTime == null && ws.Status == WorkSessionStatus.MakineBaşlatılmadı);
                if (openSession != null)
                {
                    // Aynı çalışan için zaten açık statü 0 session varsa tekrar açma
                    return BadRequest("Bu çalışan için zaten açık statü 0 WorkSession var!");
                }
                var workSessionInactive = new WorkSession
                {
                    EmployeeId = request.EmployeeId,
                    MachineId = request.MachineId,
                    TailoringStationId = request.TailoringStationId,
                    PackagingStationId = request.PackagingStationId,
                    WorkType = request.WorkType,
                    ProductName =productNameToSet,
                    PackagingType = request.PackagingType,
                    ProductionOrderId = request.ProductionOrderId,
                    StartTime = DateTime.Now,
                    IsActive = true,
                    Status = WorkSessionStatus.MakineBaşlatılmadı
                };
                _context.WorkSessions.Add(workSessionInactive);
                await _context.SaveChangesAsync();
                await _hubContext.Clients.All.SendAsync("WorkSessionStarted", workSessionInactive.Id, request.EmployeeId, request.WorkType);
                return CreatedAtAction("GetWorkSession", new { id = workSessionInactive.Id }, workSessionInactive);
            }
            else
            {
                // Eğer sinyal varsa statü 1 session açılır
                var workSessionActive = new WorkSession
                {
                    EmployeeId = request.EmployeeId,
                    MachineId = request.MachineId,
                    TailoringStationId = request.TailoringStationId,
                    PackagingStationId = request.PackagingStationId,
                    WorkType = request.WorkType,
                    ProductName = productNameToSet,
                    PackagingType = request.PackagingType,
                    ProductionOrderId = request.ProductionOrderId,
                    StartTime = DateTime.Now,
                    IsActive = true,
                    Status = WorkSessionStatus.Aktif
                };
                _context.WorkSessions.Add(workSessionActive);
                await _context.SaveChangesAsync();
                await _hubContext.Clients.All.SendAsync("WorkSessionStarted", workSessionActive.Id, request.EmployeeId, request.WorkType);
                return CreatedAtAction("GetWorkSession", new { id = workSessionActive.Id }, workSessionActive);
            }
        }
        // POST: api/worksessions/end
        [HttpPost("end")]
        public async Task<IActionResult> EndWorkSession([FromBody] EndWorkSessionRequest request)
        {
            var workSession = await _context.WorkSessions
                .FirstOrDefaultAsync(ws => ws.EmployeeId == request.EmployeeId && ws.IsActive && ws.EndTime == null);

            if (workSession == null)
            {
                return NotFound("Aktif çalışma oturumu bulunamadı.");
            }

            // Çalışanın açık (EndTime null) kişisel olaylarını (molaları) kapat
            var openWorkerEvents = await _context.WorkerEvents
                .Where(we => we.EmployeeId == request.EmployeeId && we.EndTime == null)
                .ToListAsync();
            if (openWorkerEvents.Count > 0)
            {
                var now = DateTime.Now;
                foreach (var ev in openWorkerEvents) ev.EndTime = now;
                _context.WorkerEvents.UpdateRange(openWorkerEvents);
            }

            // Manuel bitirme: sadece aktif session kapanır, statü 0 session açılmaz
            workSession.EndTime = DateTime.Now;
            workSession.DurationHours = (workSession.EndTime.Value - workSession.StartTime).TotalHours;
            workSession.EndReason = request.Reason;
            workSession.IsActive = false;
            workSession.ProductionCount = request.ProductionCount; // Üretim miktarını kaydet

            // Sadece statü 0 (MakineBaşlatılmadı) olan session kapanınca statü 0 kalır.
            // Diğer tüm kapanışlarda statü 1 (Aktif) olarak bırakılır.
            if (workSession.Status != WorkSessionStatus.MakineBaşlatılmadı)
            {
                workSession.Status = WorkSessionStatus.Aktif;
            }

            _context.WorkSessions.Update(workSession);

            // ProductionOrder'ın ActualQuantity'sini güncelle
            if (workSession.ProductionOrderId.HasValue && request.ProductionCount > 0)
            {
                var productionOrder = await _context.ProductionOrders
                    .FirstOrDefaultAsync(po => po.Id == workSession.ProductionOrderId.Value);
                
                if (productionOrder != null)
                {
                    productionOrder.ActualQuantity += request.ProductionCount.GetValueOrDefault();
                    
                    // OTOMATİK TAMAMLAMA: Hedef gerçekleşirse otomatik olarak "Completed" yap
                    if (productionOrder.ActualQuantity >= productionOrder.PlannedQuantity 
                        && productionOrder.Status != "Completed")
                    {
                        productionOrder.Status = "Completed";
                        productionOrder.ActualEndDate = DateTime.Now;
                        productionOrder.UpdatedAt = DateTime.Now;
                    }
                    
                    _context.ProductionOrders.Update(productionOrder);
                }
            }

            // TailoringStation için otomatik tamamlama
            if (workSession.TailoringStationId.HasValue && request.ProductionCount > 0)
            {
                var tailoringStation = await _context.TailoringStations
                    .FirstOrDefaultAsync(ts => ts.Id == workSession.TailoringStationId.Value);
                
                if (tailoringStation != null)
                {
                    tailoringStation.ActualQuantity += request.ProductionCount.GetValueOrDefault();
                    
                    // OTOMATİK TAMAMLAMA: Hedef gerçekleşirse otomatik olarak "Completed" yap
                    if (tailoringStation.ActualQuantity >= tailoringStation.PlannedQuantity 
                        && tailoringStation.Status != "Completed")
                    {
                        tailoringStation.Status = "Completed";
                        tailoringStation.IsActive = false;
                        tailoringStation.EndDate = DateTime.Now;
                    }
                    
                    _context.TailoringStations.Update(tailoringStation);
                }
            }

            // PackagingStation için otomatik tamamlama
            if (workSession.PackagingStationId.HasValue && request.ProductionCount > 0)
            {
                var packagingStation = await _context.PackagingStations
                    .FirstOrDefaultAsync(ps => ps.Id == workSession.PackagingStationId.Value);
                
                if (packagingStation != null)
                {
                    packagingStation.ActualQuantity += request.ProductionCount.GetValueOrDefault();
                    
                    // OTOMATİK TAMAMLAMA: Hedef gerçekleşirse otomatik olarak "Completed" yap
                    if (packagingStation.ActualQuantity >= packagingStation.PlannedQuantity 
                        && packagingStation.Status != "Completed")
                    {
                        packagingStation.Status = "Completed";
                        packagingStation.IsActive = false;
                        packagingStation.EndDate = DateTime.Now;
                    }
                    
                    _context.PackagingStations.Update(packagingStation);
                }
            }

            await _context.SaveChangesAsync();

            // SignalR ile bildirim gönder
            await _hubContext.Clients.All.SendAsync("WorkSessionEnded", workSession.Id, request.EmployeeId, workSession.WorkType, request.ProductionCount);

            return NoContent();
        }

        // PUT: api/worksessions/5/production
        [HttpPut("{id}/production")]
        public async Task<IActionResult> UpdateProductionCount(int id, [FromBody] UpdateProductionRequest request)
        {
            var workSession = await _context.WorkSessions.FindAsync(id);

            if (workSession == null)
            {
                return NotFound();
            }

            workSession.ProductionCount = request.ProductionCount;

            _context.WorkSessions.Update(workSession);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        // POST: api/worksessions/machine-stop-note
        // Makine durduğunda, o makinedeki TÜM aktif session'ları SONLANDIR
        // NOT: Bu endpoint KALDIRILDI
        // Makine durduğunda WorkSession kapatma ve WorkerEvent oluşturma işlemi
        // artık MachineSessionsController.CloseMachineSession metodunda yapılıyor

        // GET: api/worksessions/5
        [HttpGet("{id}")]
        public async Task<ActionResult<WorkSession>> GetWorkSession(int id)
        {
            var workSession = await _context.WorkSessions
                .Include(ws => ws.Employee)
                .Include(ws => ws.Machine)
                .FirstOrDefaultAsync(ws => ws.Id == id);

            if (workSession == null)
            {
                return NotFound();
            }

            return workSession;
        }

        // PUT: api/worksessions/5
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateWorkSession(int id, [FromBody] UpdateWorkSessionRequest request)
        {
            var workSession = await _context.WorkSessions.FindAsync(id);

            if (workSession == null)
            {
                return NotFound();
            }

            if (request.IsActive.HasValue)
            {
                workSession.IsActive = request.IsActive.Value;
            }

            _context.WorkSessions.Update(workSession);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        private async Task<bool> IsWorkAllowedAtAsync(DateTime now, int? machineId)
        {
            var todayShifts = await _context.Shifts
                .Where(s => s.IsActive && s.StartDate.Date <= now.Date && s.EndDate.Date >= now.Date)
                .ToListAsync();

            if (todayShifts.Count == 0)
            {
                return false;
            }

            IEnumerable<Shift> candidates = todayShifts;

            if (machineId.HasValue)
            {
                var assignedShiftIds = await _context.MachineShiftAssignments
                    .Where(a => a.MachineId == machineId.Value)
                    .Select(a => a.ShiftId)
                    .ToListAsync();

                if (assignedShiftIds.Count > 0)
                {
                    candidates = todayShifts.Where(s => assignedShiftIds.Contains(s.Id)).ToList();
                    if (!candidates.Any())
                    {
                        return false;
                    }
                }
                else
                {
                    var defaultShift = ShiftHelper.ResolveDefaultShift(todayShifts, now);
                    if (defaultShift == null || !ShiftHelper.IsMomentInShiftWindow(now, defaultShift))
                    {
                        return false;
                    }

                    candidates = new[] { defaultShift };
                }
            }

            var candidateList = candidates.ToList();
            var shiftIds = candidateList.Select(s => s.Id).ToList();
            var revisions = await _context.ShiftRevisions
                .Where(r => shiftIds.Contains(r.ShiftId)
                            && r.ValidFrom.Date <= now.Date
                            && (r.ValidTo == null || r.ValidTo.Value.Date >= now.Date))
                .ToListAsync();
            var revisionLookup = revisions.Count > 0
                ? ShiftRevisionLookup.FromRevisions(revisions, now.Date, now.Date)
                : ShiftRevisionLookup.Empty;

            return ShiftHelper.ResolveShiftAt(now, candidateList, revisionLookup) != null;
        }

        private bool WorkSessionExists(int id)
        {
            return _context.WorkSessions.Any(e => e.Id == id);
        }
    }

    public class StartWorkSessionRequest
    {
        public int EmployeeId { get; set; }
        public int? MachineId { get; set; }              // Dokuma için
        public int? TailoringStationId { get; set; }     // Terzilik için
        public int? PackagingStationId { get; set; }     // Paketleme için
        public string WorkType { get; set; } = string.Empty; // "Dokuma", "Terzilik", "Paketleme"
        public string? ProductName { get; set; }
        public string? PackagingType { get; set; }       // Sadece Paketleme için
        public int? ProductionOrderId { get; set; }
    }

    public class EndWorkSessionRequest
    {
        public int EmployeeId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public int? ProductionCount { get; set; } // Üretilen parça sayısı
    }

    public class UpdateProductionRequest
    {
        public int ProductionCount { get; set; }
    }


    public class UpdateWorkSessionRequest
    {
        public bool? IsActive { get; set; }
    }
}
