using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;
using Microsoft.AspNetCore.SignalR;
using ProductivityAPI.Hubs;

namespace ProductivityAPI.Services
{
    /// <summary>
    /// PLC'leri sürekli dinleyen background service
    /// Her 2 saniyede bir tüm makinelerin durumunu kontrol eder
    /// </summary>
    public class PLCMonitoringService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<PLCMonitoringService> _logger;
        private readonly Dictionary<int, bool> _previousStates = new();
        // Her makine için sinyal yoksa zamanı tut
        private readonly Dictionary<int, DateTime> _noSignalSince = new();
        // Makinenin içinde bulunduğu aktif vardiya penceresi (çoklu vardiya geçişi için)
        private readonly Dictionary<int, string> _machineActiveShiftKey = new();
        // Vardiya sınırında kapanan sebepli duruşu yeni vardiyaya taşımak için
        private readonly Dictionary<int, (string Reason, MachineEventType EventType)> _pendingDowntimeContinuation = new();
        private readonly IHubContext<ProductivityHub> _hubContext;

        public PLCMonitoringService(
            IServiceProvider serviceProvider,
            ILogger<PLCMonitoringService> logger,
            IHubContext<ProductivityHub> hubContext)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
            _hubContext = hubContext;
        }

        // plcService parametreli yeni versiyon
        private async Task HandleMachineEventAsyncWithPlc(ProductivityDbContext db, PLCService plcService, int machineId, bool isRunning)
        {
            if (await plcService.IsMachineLockedAsync(machineId) && isRunning)
            {
                _logger.LogWarning($"[ANOMALY] Makine {machineId} kitliyken PLC'den isRunning/statü 1 sinyali geldi! Bu donanım/PLC tarafında bir hata olabilir.");
                // İstersen burada alarm, popup veya başka bir aksiyon da tetikleyebilirsin.
            }
            var now = DateTime.Now;
            // Makinenin mevcut ve önceki durumunu bulmak için _previousStates kullanılabilir
            // 1. Makine çalışıyorken sinyal giderse (Aktif->Durdu): session kapat, event aç
            var openSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machineId && ms.EndTime == null);
            var openEvent = await db.MachineEvents.FirstOrDefaultAsync(e => e.MachineId == machineId && e.EndTime == null);
            // Makine planlı, schedule ve vardiya kontrolü
            var machine = await db.Machines.FirstOrDefaultAsync(m => m.Id == machineId);
            var inAssignedShift = await IsMachineInAssignedShiftAsync(db, machineId, now);
            var nowInSchedule = machine != null
                && IsMachineInScheduleWindow(machine, now)
                && inAssignedShift;

            // 1. Statü 1 (Aktif) session varken sinyal giderse: Önce Aktif session kapanır, sonra event açılır, yeni session açılmaz!
            if (openSession != null && openSession.Status == MachineSessionStatus.Aktif && !isRunning)
            {
                // Önce MachineSession'ı kapat
                openSession.EndTime = now;
                openSession.IsActive = false;
                openSession.EndReason = "Makine durdu (Aktif session kapandı, event açılacak)";
                db.MachineSessions.Update(openSession);
                await db.SaveChangesAsync();
                // Makine durdu: aktif WorkSession'ları kapat, WorkerEvent (MakineDuruşu) oluştur
                var activeWorkSessions = await db.WorkSessions
                    .Where(ws => ws.MachineId == machineId && ws.IsActive && ws.EndTime == null && ws.Status == WorkSessionStatus.Aktif)
                    .ToListAsync();
                foreach (var ws in activeWorkSessions)
                {
                    ws.EndTime = now;
                    ws.IsActive = false;
                    ws.EndReason = "Makine durdu (MakineDuruşu)";
                    db.WorkSessions.Update(ws);
                    var workerEvent = new WorkerEvent
                    {
                        EmployeeId = ws.EmployeeId,
                        WorkSessionId = ws.Id,
                        EventType = WorkerEventType.MakineDuruşu,
                        StartTime = now,
                        Description = "Makine durdu, çalışan beklemede.",
                        Reason = "Makine Durdu"
                    };
                    db.WorkerEvents.Add(workerEvent);
                    Console.WriteLine($"[WORKER EVENT] Çalışan {ws.EmployeeId} için MakineDuruşu event açıldı.");
                }
                await db.SaveChangesAsync();
                // Sonra event aç (eğer açık event yoksa) ve sadece planlı, schedule ve vardiya uygunsa
                if (openEvent == null && nowInSchedule)
                {
                    var ev = new MachineEvent
                    {
                        MachineId = machineId,
                        EventType = MachineEventType.Tanımsız,
                        StartTime = now,
                        Reason = null,
                        Description = "Makine durdu, sebep bekleniyor"
                    };
                    db.MachineEvents.Add(ev);
                    await db.SaveChangesAsync();
                    Console.WriteLine($"[EVENT] Makine {machineId} için Tanımsız duruş event açıldı (60 sn kuralı başlatıldı)");
                }
                // Popup hemen tetiklenmez, 1 dk beklenir. (Aşağıda kontrol edilecek)
                return;
            }

            // 2. Event varken sinyal gelirse: event kapanmadan yeni session açılmaz!
            if (isRunning)
            {
                // Statü 0 WorkSession'ları kapat
                    var statu0WorkSessions = await db.WorkSessions
                        .Where(ws => ws.MachineId == machineId && ws.Status == WorkSessionStatus.MakineBaşlatılmadı && ws.IsActive && ws.EndTime == null)
                        .ToListAsync();
                        Console.WriteLine(statu0WorkSessions );
                    foreach (var ws in statu0WorkSessions)
                    {
                        ws.EndTime = now;
                        ws.IsActive = false;
                        ws.EndReason = "Makine çalışmaya başladı (statü 0'dan 1'e geçiş)";
                        db.WorkSessions.Update(ws);
                    }

                    // --- Statü 0'dan 1'e geçişte açık WorkerEvent'leri de kapat ve yeni WorkSession aç ---
                    var openWorkerEvents = await db.WorkerEvents
                        .Where(we => we.EndTime == null && we.EventType == WorkerEventType.MakineDuruşu)
                        .Join(db.WorkSessions,
                            we => we.WorkSessionId,
                            ws => ws.Id,
                            (we, ws) => new { WorkerEvent = we, WorkSession = ws })
                        .Where(x => x.WorkSession.MachineId == machineId)
                        .ToListAsync();
                    var employees = statu0WorkSessions.Select(ws => ws.EmployeeId).ToList();
                    foreach (var x in openWorkerEvents)
                    {
                        x.WorkerEvent.EndTime = now;
                        db.WorkerEvents.Update(x.WorkerEvent);
                        // Eğer çalışan statü0 listesinde yoksa, yine de yeni WorkSession aç
                        if (!employees.Contains(x.WorkSession.EmployeeId))
                            employees.Add(x.WorkSession.EmployeeId);
                    }

                    // Her çalışan için yeni aktif WorkSession aç
                    foreach (var empId in employees.Distinct())
                    {
                        var workType = statu0WorkSessions.FirstOrDefault(ws => ws.EmployeeId == empId)?.WorkType ?? string.Empty;
                        var newWs = new WorkSession
                        {
                            EmployeeId = empId,
                            MachineId = machineId,
                            StartTime = now,
                            IsActive = true,
                            Status = WorkSessionStatus.Aktif,
                            WorkType = workType,
                        };
                        db.WorkSessions.Add(newWs);
                        Console.WriteLine($"[SESSION] Statü0->1: Makine {machineId} için çalışan {empId} adına yeni aktif WorkSession açıldı.");
                    }
                    await db.SaveChangesAsync();
                // 3. Statü 0'dan 1'e geçişte sadece session açılır, event açılmaz
                if (openSession != null && openSession.Status == MachineSessionStatus.MakineBaşlatılmadı && isRunning)
                {
                    // Statü 0 MachineSession'ı kapat
                    openSession.EndTime = now;
                    openSession.IsActive = false;
                    openSession.EndReason = "Makine çalışmaya başladı (statü 0'dan 1'e geçiş)";
                    db.MachineSessions.Update(openSession);

                    // Yeni aktif MachineSession aç
                    var anyOpenSession = await db.MachineSessions.AnyAsync(ms => ms.MachineId == machineId && ms.EndTime == null);
                    if (!anyOpenSession)
                    {
                        var session = new MachineSession
                        {
                            MachineId = machineId,
                            StartTime = now,
                            IsActive = true,
                            Status = MachineSessionStatus.Aktif
                        };
                        db.MachineSessions.Add(session);
                    }
                    await db.SaveChangesAsync();
                    Console.WriteLine($"[SESSION] Makine {machineId} için statü 1 (Aktif) session açıldı: {now:yyyy-MM-dd HH:mm:ss}");
                    return;
                }
                if (openEvent != null)
                {
                    var eventDuration = (now - openEvent.StartTime).TotalSeconds;
                    if (eventDuration < 60)
                    {
                        Console.WriteLine($"[DEBUG] eventDuration={eventDuration}, openEvent.Id={openEvent.Id}, StartTime={openEvent.StartTime:HH:mm:ss}, now={now:HH:mm:ss}");
                        // 1 dk dolmadan sinyal gelirse event otomatik kapanır, popup açılmaz
                        openEvent.EndTime = now;
                        openEvent.Description = "<1dk kısa duruş, popup açılmadı";
                        openEvent.EventType = MachineEventType.Tanımsız;
                        openEvent.Reason = "Tanımsız Duruş";
                        db.MachineEvents.Update(openEvent);
                        Console.WriteLine($"[AUTO CLOSE] Makine {machineId} için event <60sn sürdü, popup açılmadı, event otomatik kapandı");
                        // 2. WorkerEvent'leri kapat
                        // var employeeIds = new List<int>();
                        // foreach (var x in openWorkerEvents)
                        // {
                        //     x.WorkerEvent.EndTime = now;
                        //     db.WorkerEvents.Update(x.WorkerEvent);
                        //     employeeIds.Add(x.WorkSession.EmployeeId);
                        //     Console.WriteLine($"[AUTO WORKEREVENT] Çalışan {x.WorkSession.EmployeeId} için makine {machineId} tekrar çalıştı, WorkerEvent kapatıldı.");
                        // }
                        await db.SaveChangesAsync();
                        Console.WriteLine($"[DEBUG] SaveChanges sonrası: openEvent.Id={openEvent.Id}, EndTime={openEvent.EndTime:HH:mm:ss}");
                        await _hubContext.Clients.All.SendAsync("MachineEventEnded", openEvent.Id, machineId, openEvent.EventType.ToString(), openEvent.EndTime);
                        // Event kapandıktan sonra yeni session açılır
                        var anyOpenSession = await db.MachineSessions.AnyAsync(ms => ms.MachineId == machineId && ms.EndTime == null);
                        if (!anyOpenSession) {
                            var session = new MachineSession
                            {
                                MachineId = machineId,
                                StartTime = now,
                                IsActive = true,
                                Status = MachineSessionStatus.Aktif
                            };
                            db.MachineSessions.Add(session);
                        }
                        // // 4. Yeni WorkSession aç (her çalışan için)
                        // var lastWorkSessions = new Dictionary<int, WorkSession>();
                        // foreach (var x in openWorkerEvents)
                        // {
                        //     lastWorkSessions[x.WorkSession.EmployeeId] = x.WorkSession;
                        // }
                        // foreach (var empId in employeeIds.Distinct())
                        // {
                        //     string workType = lastWorkSessions.ContainsKey(empId) ? lastWorkSessions[empId].WorkType ?? string.Empty : string.Empty;
                        //     var newWs = new WorkSession
                        //     {
                        //         EmployeeId = empId,
                        //         MachineId = machineId,
                        //         StartTime = now,
                        //         IsActive = true,
                        //         Status = WorkSessionStatus.Aktif,
                        //         WorkType = workType
                        //     };
                        //     db.WorkSessions.Add(newWs);
                        //     Console.WriteLine($"[AUTO WORKSESSION] Çalışan {empId} için makine {machineId} tekrar çalıştı, yeni WorkSession başlatıldı.");
                        // }
                        // await db.SaveChangesAsync();
                        return;
                    }
                    else
                    {
                        // --- KİLİT KONTROLÜ: Event açık ve reason boşsa session açılmaz ---
                        if (string.IsNullOrWhiteSpace(openEvent.Reason))
                        {
                            Console.WriteLine($"[KİLİT] Makine {machineId} için event açık ve sebep seçilmemiş. Session açılmaz. Makine kilitli kalacak.");
                            // Makineyi kilitli tut (role/fault bit = 0)
                            await plcService.LockMachineAsync(machineId);
                            return;
                        }
                        // 1 dk dolduysa ve event hâlâ açık, popup tetiklenir, event hemen kapanır, sonra yeni session açılır
                        await _hubContext.Clients.All.SendAsync("MachineEventStarted", openEvent.Id, machineId, openEvent.EventType.ToString(), openEvent.StartTime);
                        Console.WriteLine($"[POPUP] Makine {machineId} için event 1 dk doldu, popup tetiklendi, sebep bekleniyor.");
                        // Eventi kapat
                        openEvent.EndTime = now;
                        openEvent.Description = ">=1dk duruş, popup açıldı, event kapandı";
                        db.MachineEvents.Update(openEvent);
                        // // 2. WorkerEvent'leri kapat
                        // var employeeIds = new List<int>();
                        // foreach (var x in openWorkerEvents)
                        // {
                        //     x.WorkerEvent.EndTime = now;
                        //     db.WorkerEvents.Update(x.WorkerEvent);
                        //     employeeIds.Add(x.WorkSession.EmployeeId);
                        //     Console.WriteLine($"[AUTO WORKEREVENT] Çalışan {x.WorkSession.EmployeeId} için makine {machineId} tekrar çalıştı, WorkerEvent kapatıldı.");
                        // }
                        await db.SaveChangesAsync();
                        await _hubContext.Clients.All.SendAsync("MachineEventEnded", openEvent.Id, machineId, openEvent.EventType.ToString(), openEvent.EndTime);
                        // Makineyi aç (role/fault bit = 1)
                        await plcService.UnlockMachineAsync(machineId);
                        // Event kapandıktan sonra yeni session açılır
                        var anyOpenSession = await db.MachineSessions.AnyAsync(ms => ms.MachineId == machineId && ms.EndTime == null);
                        if (!anyOpenSession) {
                            var session = new MachineSession
                            {
                                MachineId = machineId,
                                StartTime = now,
                                IsActive = true,
                                Status = MachineSessionStatus.Aktif
                            };
                            db.MachineSessions.Add(session);
                        }
                        // // 4. Yeni WorkSession aç (her çalışan için)
                        // var lastWorkSessions = new Dictionary<int, WorkSession>();
                        // foreach (var x in openWorkerEvents)
                        // {
                        //     lastWorkSessions[x.WorkSession.EmployeeId] = x.WorkSession;
                        // }
                        // foreach (var empId in employeeIds.Distinct())
                        // {
                        //     string workType = lastWorkSessions.ContainsKey(empId) ? lastWorkSessions[empId].WorkType ?? string.Empty : string.Empty;
                        //     var newWs = new WorkSession
                        //     {
                        //         EmployeeId = empId,
                        //         MachineId = machineId,
                        //         StartTime = now,
                        //         IsActive = true,
                        //         Status = WorkSessionStatus.Aktif,
                        //         WorkType = workType
                        //     };
                        //     db.WorkSessions.Add(newWs);
                        //     Console.WriteLine($"[AUTO WORKSESSION] Çalışan {empId} için makine {machineId} tekrar çalıştı, yeni WorkSession başlatıldı.");
                        // }
                        await db.SaveChangesAsync();
                        return;
                    }
                }
                    // Event yoksa normal session açılır
                    var anyOpenSession2 = await db.MachineSessions.AnyAsync(ms => ms.MachineId == machineId && ms.EndTime == null);
                    if (!anyOpenSession2) {
                        var session = new MachineSession
                        {
                            MachineId = machineId,
                            StartTime = now,
                            IsActive = true,
                            Status = MachineSessionStatus.Aktif
                        };
                        db.MachineSessions.Add(session);
                    }
                    await db.SaveChangesAsync();
                }
        }

        private static bool IsMachineInScheduleWindow(Machine machine, DateTime now)
        {
            if (!machine.isPlannedToWork
                || !machine.scheduleStartDate.HasValue
                || !machine.scheduleEndDate.HasValue)
            {
                return false;
            }

            var day = now.Date;
            return day >= machine.scheduleStartDate.Value.Date
                && day <= machine.scheduleEndDate.Value.Date;
        }

        // Raporlarla aynı mantık: atama yoksa sistem varsayılan vardiyası
        private static async Task<Shift?> ResolveDefaultShiftForDayAsync(ProductivityDbContext db, DateTime day)
        {
            var dayDate = day.Date;
            var shiftsInRange = await db.Shifts
                .AsNoTracking()
                .Where(s => s.StartDate.Date <= dayDate && s.EndDate.Date >= dayDate)
                .ToListAsync();

            if (shiftsInRange.Count == 0)
            {
                shiftsInRange = await db.Shifts
                    .AsNoTracking()
                    .Where(s => s.IsActive)
                    .ToListAsync();
            }

            return ShiftHelper.ResolveDefaultShift(shiftsInRange, dayDate);
        }

        private async Task<List<Shift>> GetMachineAssignedShiftsAsync(ProductivityDbContext db, int machineId, DateTime now)
        {
            var assignments = await db.MachineShiftAssignments
                .AsNoTracking()
                .Where(msa => msa.MachineId == machineId && msa.IsActive &&
                              msa.StartDate <= now.Date && msa.EndDate >= now.Date)
                .Include(msa => msa.Shift)
                .ToListAsync();

            var shifts = assignments
                .Where(a => a.Shift != null)
                .Select(a => a.Shift!)
                .GroupBy(s => s.Id)
                .Select(g => g.First())
                .ToList();

            if (shifts.Count > 0)
            {
                return ShiftHelper.OrderShiftsByStart(shifts);
            }

            var fallback = await ResolveDefaultShiftForDayAsync(db, now);
            if (fallback != null)
            {
                Console.WriteLine($"[VARSAYILAN VARDIYA] Makine {machineId}: atama yok, {fallback.Name} kullanılıyor.");
                return new List<Shift> { fallback };
            }

            return new List<Shift>();
        }

        private static async Task<ShiftRevisionLookup> BuildRevisionLookupForDayAsync(
            ProductivityDbContext db,
            IEnumerable<Shift> shifts,
            DateTime day)
        {
            var shiftIds = shifts.Select(s => s.Id).Distinct().ToList();
            if (shiftIds.Count == 0)
            {
                return ShiftRevisionLookup.Empty;
            }

            var revisions = await db.ShiftRevisions
                .AsNoTracking()
                .Include(r => r.Breaks)
                .Where(r => shiftIds.Contains(r.ShiftId)
                            && r.ValidFrom <= day
                            && (r.ValidTo == null || r.ValidTo >= day))
                .ToListAsync();

            return ShiftRevisionLookup.FromRevisions(revisions, day, day);
        }

        private async Task<bool> IsMachineInAssignedShiftAsync(ProductivityDbContext db, int machineId, DateTime now)
        {
            var shifts = await GetMachineAssignedShiftsAsync(db, machineId, now);
            var revisionLookup = await BuildRevisionLookupForDayAsync(db, shifts, now.Date);
            return ShiftHelper.ResolveShiftAt(now, shifts, revisionLookup) != null;
        }

        private async Task<int> CloseOpenMachineActivityAsync(
            ProductivityDbContext db,
            int machineId,
            DateTime endTime,
            string reason)
        {
            var closed = 0;

            var machineSessions = await db.MachineSessions
                .Where(ms => ms.MachineId == machineId && ms.EndTime == null)
                .ToListAsync();
            foreach (var session in machineSessions)
            {
                session.EndTime = endTime;
                session.IsActive = false;
                session.EndReason = reason;
                closed++;
            }

            var workSessions = await db.WorkSessions
                .Where(ws => ws.MachineId == machineId && ws.EndTime == null)
                .ToListAsync();
            foreach (var session in workSessions)
            {
                session.EndTime = endTime;
                session.IsActive = false;
                session.EndReason = reason;
                closed++;
            }

            var machineEvents = await db.MachineEvents
                .Where(ev => ev.MachineId == machineId && ev.EndTime == null)
                .ToListAsync();
            foreach (var ev in machineEvents)
            {
                ev.EndTime = endTime;
                ev.Description = (ev.Description ?? "") + $" ({reason})";
                closed++;
            }

            var machineWorkSessionIds = await db.WorkSessions
                .Where(ws => ws.MachineId == machineId)
                .Select(ws => ws.Id)
                .ToListAsync();
            var workerEvents = await db.WorkerEvents
                .Where(ev => ev.EndTime == null &&
                             ev.WorkSessionId.HasValue &&
                             machineWorkSessionIds.Contains(ev.WorkSessionId.Value))
                .ToListAsync();
            foreach (var ev in workerEvents)
            {
                ev.EndTime = endTime;
                closed++;
            }

            return closed;
        }

        private static string BuildShiftWindowKey(int shiftId, DateTime windowStart)
            => $"{shiftId}:{windowStart:yyyyMMddHHmmss}";

        private static bool HasKnownDowntimeReason(MachineEvent? ev)
            => ev != null && !string.IsNullOrWhiteSpace(ev.Reason);

        // MakineBaşlatılmadı yalnızca vardiya başında hiç çalışmamış makine için; açık duruş event'i varken sayılmaz.
        private static bool ShouldTrackMakineBaslatilmadi(
            bool isRunning,
            MachineSession? openSession,
            MachineEvent? openEvent)
        {
            if (isRunning || openSession != null)
                return false;
            if (openEvent != null)
                return false;
            return true;
        }

        private async Task<(string Reason, MachineEventType EventType)?> CaptureReasonedDowntimeForContinuationAsync(
            ProductivityDbContext db,
            int machineId,
            bool isRunning)
        {
            if (isRunning)
                return null;

            var ev = await db.MachineEvents
                .FirstOrDefaultAsync(e => e.MachineId == machineId && e.EndTime == null);
            if (!HasKnownDowntimeReason(ev))
                return null;

            return (ev!.Reason!, ev.EventType);
        }

        private void RememberDowntimeContinuation(int machineId, (string Reason, MachineEventType EventType) info)
            => _pendingDowntimeContinuation[machineId] = info;

        private MachineEvent? TryCreateContinuedMachineEvent(
            ProductivityDbContext db,
            int machineId,
            DateTime startTime,
            string shiftNote)
        {
            if (!_pendingDowntimeContinuation.TryGetValue(machineId, out var info))
                return null;

            var continued = new MachineEvent
            {
                MachineId = machineId,
                EventType = info.EventType,
                Reason = info.Reason,
                StartTime = startTime,
                Description = $"Sebep devam ediyor: {info.Reason} ({shiftNote})"
            };
            db.MachineEvents.Add(continued);
            _pendingDowntimeContinuation.Remove(machineId);
            Console.WriteLine($"[DURUŞ DEVAM] Makine {machineId}: {info.Reason} yeni vardiyada devam ediyor ({startTime:HH:mm:ss}).");
            return continued;
        }

        // Biten vardiyanın açık kayıtlarını sınır saatinde kapatır (yeni vardiya başlamadan önce/aynı anda).
        private async Task<int> CloseMachineActivityAtShiftBoundaryAsync(
            ProductivityDbContext db,
            int machineId,
            DateTime boundaryTime,
            string reason)
        {
            var closed = 0;

            var machineSessions = await db.MachineSessions
                .Where(ms => ms.MachineId == machineId && ms.EndTime == null && ms.StartTime < boundaryTime)
                .ToListAsync();
            foreach (var session in machineSessions)
            {
                session.EndTime = boundaryTime;
                session.IsActive = false;
                session.EndReason = reason;
                closed++;
            }

            var workSessions = await db.WorkSessions
                .Where(ws => ws.MachineId == machineId && ws.EndTime == null && ws.StartTime < boundaryTime)
                .ToListAsync();
            foreach (var session in workSessions)
            {
                session.EndTime = boundaryTime;
                session.IsActive = false;
                session.EndReason = reason;
                closed++;
            }

            var machineEvents = await db.MachineEvents
                .Where(ev => ev.MachineId == machineId && ev.EndTime == null && ev.StartTime < boundaryTime)
                .ToListAsync();
            foreach (var ev in machineEvents)
            {
                ev.EndTime = boundaryTime;
                ev.Description = (ev.Description ?? "") + $" ({reason})";
                closed++;
            }

            var workSessionIds = await db.WorkSessions
                .Where(ws => ws.MachineId == machineId)
                .Select(ws => ws.Id)
                .ToListAsync();
            var workerEvents = await db.WorkerEvents
                .Where(ev => ev.EndTime == null &&
                             ev.WorkSessionId.HasValue &&
                             workSessionIds.Contains(ev.WorkSessionId.Value) &&
                             ev.StartTime < boundaryTime)
                .ToListAsync();
            foreach (var ev in workerEvents)
            {
                ev.EndTime = boundaryTime;
                closed++;
            }

            return closed;
        }

        private void ResetMachineShiftRuntimeState(int machineId)
        {
            _noSignalSince.Remove(machineId);
            _previousStates.Remove(machineId);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)             
        {
            _logger.LogInformation("🚀🚀🚀 [PLCMonitoringService] PLC Monitoring Service BAŞLADI! (Tarih: {Time})", DateTime.Now);
            Console.WriteLine($"[PLCMonitoringService] 🚀🚀🚀 PLC Monitoring Service BAŞLADI! (Tarih: {DateTime.Now:yyyy-MM-dd HH:mm:ss})");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using (var scope = _serviceProvider.CreateScope())
                    {
                        var db = scope.ServiceProvider.GetRequiredService<ProductivityDbContext>();
                        var plcService = scope.ServiceProvider.GetRequiredService<PLCService>();
                        var now = DateTime.Now;
                        var machines = await db.Machines.Where(m => m.IsActive && m.isPlannedToWork && m.scheduleStartDate.HasValue && m.scheduleEndDate.HasValue).ToListAsync();

                        foreach (var machine in machines)
                        {
                            if (machine == null || !machine.scheduleStartDate.HasValue || !machine.scheduleEndDate.HasValue)
                                continue;

                            if (!IsMachineInScheduleWindow(machine, now))
                            {
                                if (_machineActiveShiftKey.Remove(machine.Id))
                                {
                                    ResetMachineShiftRuntimeState(machine.Id);
                                }

                                var closedOutsidePlan = await CloseOpenMachineActivityAsync(db, machine.Id, now, "Planlama Dışı");
                                if (closedOutsidePlan > 0)
                                {
                                    Console.WriteLine($"[PLAN DIŞI] Makine {machine.Id}: {closedOutsidePlan} kayıt kapatıldı (schedule aralığı dışı).");
                                }

                                continue;
                            }

                            var assignedShifts = await GetMachineAssignedShiftsAsync(db, machine.Id, now);
                            if (assignedShifts.Count == 0)
                            {
                                Console.WriteLine($"[UYARI] Makine {machine.Id}: vardiya ataması yok ve varsayılan vardiya bulunamadı, PLC atlanıyor.");
                                continue;
                            }
                            var revisionLookup = await BuildRevisionLookupForDayAsync(db, assignedShifts, now.Date);
                            var currentShift = ShiftHelper.ResolveShiftAt(now, assignedShifts, revisionLookup);
                            ShiftRevision? currentRevision = currentShift != null
                                ? revisionLookup.Get(currentShift.Id, now.Date)
                                : null;
                            var currentWindow = currentRevision != null
                                ? ShiftHelper.GetContainingShiftWindow(now, currentRevision)
                                : currentShift != null
                                    ? ShiftHelper.GetContainingShiftWindow(now, currentShift)
                                    : null;

                            if (currentWindow == null)
                            {
                                if (_machineActiveShiftKey.TryGetValue(machine.Id, out _))
                                {
                                    // Atanmış vardiyalardan biri bitti; sonraki vardiya henüz başlamadı (kısa boşluk olabilir).
                                    var isRunningAtShiftEnd = await plcService.IsMachineRunningAsync(machine.Id);
                                    var continuationAtShiftEnd = await CaptureReasonedDowntimeForContinuationAsync(
                                        db, machine.Id, isRunningAtShiftEnd);
                                    if (continuationAtShiftEnd != null)
                                        RememberDowntimeContinuation(machine.Id, continuationAtShiftEnd.Value);

                                    var closedShiftEnd = await CloseOpenMachineActivityAsync(db, machine.Id, now, "Vardiya Bitti");
                                    if (closedShiftEnd > 0)
                                    {
                                        Console.WriteLine($"[VARDIYA BITTI] Makine {machine.Id}: {closedShiftEnd} kayıt kapatıldı (vardiya sonu).");
                                    }
                                    _machineActiveShiftKey.Remove(machine.Id);
                                    ResetMachineShiftRuntimeState(machine.Id);
                                }
                                else
                                {
                                    // Hiçbir atanmış vardiya penceresinde değil (gerçek mesai dışı).
                                    var closedOutsideShift = await CloseOpenMachineActivityAsync(db, machine.Id, now, "Mesai Bitti");
                                    if (closedOutsideShift > 0)
                                    {
                                        Console.WriteLine($"[MESAI BITTI] Makine {machine.Id}: {closedOutsideShift} kayıt kapatıldı (atanmış vardiya dışı).");
                                    }
                                }
                                continue;
                            }

                            var shiftKey = BuildShiftWindowKey(currentShift!.Id, currentWindow.Value.Start);
                            var crossedShiftBoundary = false;
                            string? lastBoundaryReason = null;
                            if (!_machineActiveShiftKey.TryGetValue(machine.Id, out var previousShiftKey) || previousShiftKey != shiftKey)
                            {
                                crossedShiftBoundary = true;
                                var boundaryReason = _machineActiveShiftKey.ContainsKey(machine.Id)
                                    ? "Vardiya Bitti"
                                    : "Vardiya Değişti";
                                lastBoundaryReason = boundaryReason;

                                var isRunningAtBoundary = await plcService.IsMachineRunningAsync(machine.Id);
                                var continuationAtBoundary = await CaptureReasonedDowntimeForContinuationAsync(
                                    db, machine.Id, isRunningAtBoundary);
                                if (continuationAtBoundary != null)
                                    RememberDowntimeContinuation(machine.Id, continuationAtBoundary.Value);

                                var closedBoundary = await CloseMachineActivityAtShiftBoundaryAsync(
                                    db,
                                    machine.Id,
                                    currentWindow.Value.Start,
                                    boundaryReason);
                                if (closedBoundary > 0)
                                {
                                    var logTag = boundaryReason == "Vardiya Bitti" ? "VARDIYA BITTI" : "VARDIYA DEĞİŞTİ";
                                    Console.WriteLine($"[{logTag}] Makine {machine.Id}: {closedBoundary} kayıt kapatıldı → {currentShift.Name}.");
                                }
                                if (boundaryReason == "Vardiya Bitti")
                                {
                                    ResetMachineShiftRuntimeState(machine.Id);
                                }
                                _machineActiveShiftKey[machine.Id] = shiftKey;
                            }

                            // PLAN BITISI: Plan bitiş günü geçtiyse ilgili makinenin session/event'larını kapat
                            if (now.Date > machine.scheduleEndDate.Value.Date)
                            {
                                var openMachineSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machine.Id && ms.EndTime == null);
                                if (openMachineSession != null)
                                {
                                    openMachineSession.EndTime = now;
                                    openMachineSession.IsActive = false;
                                    openMachineSession.EndReason = "Planlama Bitti";
                                    db.MachineSessions.Update(openMachineSession);
                                }
                                var openWorkSessions = await db.WorkSessions.Where(ws => ws.MachineId == machine.Id && ws.EndTime == null).ToListAsync();
                                foreach (var ws in openWorkSessions)
                                {
                                    ws.EndTime = now;
                                    ws.IsActive = false;
                                    ws.EndReason = "Planlama Bitti";
                                    // Status mevcut değerini değiştirme (koru)
                                    db.WorkSessions.Update(ws);
                                }
                                var openMachineEvents = await db.MachineEvents.Where(e => e.MachineId == machine.Id && e.EndTime == null).ToListAsync();
                                foreach (var ev in openMachineEvents)
                                {
                                    ev.EndTime = now;
                                    ev.Description = (ev.Description ?? "") + " (Planlama Bitti)";
                                    db.MachineEvents.Update(ev);
                                }
                                var openWorkerEvents = await db.WorkerEvents.Where(e => e.EndTime == null).ToListAsync();
                                foreach (var ev in openWorkerEvents)
                                {
                                    ev.EndTime = now;
                                    db.WorkerEvents.Update(ev);
                                }
                                // SaveChanges burada yapılmıyor, döngü sonunda yapılacak
                                Console.WriteLine($"[PLAN BITTI] Makine {machine.Id} için tüm session ve event'lar kapatıldı.");
                                continue;
                            }

                            var isRunning = await plcService.IsMachineRunningAsync(machine.Id);
                            if (isRunning)
                                _pendingDowntimeContinuation.Remove(machine.Id);

                            var openSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machine.Id && ms.EndTime == null);
                            var openEvent = await db.MachineEvents.FirstOrDefaultAsync(e => e.MachineId == machine.Id && e.EndTime == null);

                            if (crossedShiftBoundary && openSession == null && openEvent == null)
                            {
                                if (isRunning)
                                {
                                    db.MachineSessions.Add(new MachineSession
                                    {
                                        MachineId = machine.Id,
                                        StartTime = currentWindow!.Value.Start,
                                        IsActive = true,
                                        Status = MachineSessionStatus.Aktif
                                    });
                                    openSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machine.Id && ms.EndTime == null);
                                    Console.WriteLine($"[VARDIYA BAŞI] Makine {machine.Id} için vardiya başında statü 1 session açıldı.");
                                }
                                else
                                {
                                    var continued = TryCreateContinuedMachineEvent(
                                        db,
                                        machine.Id,
                                        currentWindow!.Value.Start,
                                        lastBoundaryReason ?? "Vardiya Değişti");
                                    if (continued != null)
                                        openEvent = continued;
                                    else if (ShouldTrackMakineBaslatilmadi(isRunning, openSession, openEvent))
                                        _noSignalSince[machine.Id] = currentWindow!.Value.Start;
                                }
                            }

                            if (openEvent != null && _noSignalSince.ContainsKey(machine.Id))
                                _noSignalSince.Remove(machine.Id);

                            // STATÜ 0: vardiya başında makine hiç çalışmadıysa, 2 dk sinyal yok → MakineBaşlatılmadı
                            if (ShouldTrackMakineBaslatilmadi(isRunning, openSession, openEvent))
                            {
                                if (!_noSignalSince.ContainsKey(machine.Id))
                                {
                                    _noSignalSince[machine.Id] = now;
                                    Console.WriteLine($"[WAIT] Makine {machine.Id} için sinyal yok, bekleme BAŞLADI: {now:HH:mm:ss}");
                                }
                                else
                                {
                                    var noSignalStart = _noSignalSince[machine.Id];
                                    var minutesPassed = (now - noSignalStart).TotalMinutes;
                                    if (minutesPassed >= 2)
                                    {
                                        var sessionStart = noSignalStart.AddMinutes(2);
                                        var session = new MachineSession
                                        {
                                            MachineId = machine.Id,
                                            StartTime = sessionStart,
                                            IsActive = true,
                                            Status = MachineSessionStatus.MakineBaşlatılmadı
                                        };
                                        db.MachineSessions.Add(session);
                                        Console.WriteLine($"[STATU0] Makine {machine.Id} için statü 0 session açıldı (MakineBaşlatılmadı, 2 dk)");
                                        _noSignalSince.Remove(machine.Id);
                                    }
                                    else
                                    {
                                        Console.WriteLine($"[WAIT] Makine {machine.Id} için statü 0 session bekliyor: {minutesPassed:F1} dakika geçti, 2 dk dolmadı.");
                                    }
                                }
                            }
                            // MAKİNE ÇALIŞIYORSA: açık duruş event'i varken session açılmaz (sebep seçilmemiş veya makine hâlâ duruyor)
                            else if (isRunning && openEvent == null)
                            {
                                if (_noSignalSince.ContainsKey(machine.Id))
                                    _noSignalSince.Remove(machine.Id);

                                if (openSession == null)
                                {
                                    var session = new MachineSession
                                    {
                                        MachineId = machine.Id,
                                        StartTime = now,
                                        IsActive = true,
                                        Status = MachineSessionStatus.Aktif
                                    };
                                    db.MachineSessions.Add(session);
                                    Console.WriteLine($"[STATU1] Makine {machine.Id} için statü 1 session açıldı (Makine çalışıyor)");
                                }
                            }
                            else if (isRunning && openEvent != null)
                            {
                                // Açık event varken session yalnızca HandleMachineEventAsyncWithPlc ile açılır (sebep/kilit kuralları)
                                await HandleMachineEventAsyncWithPlc(db, plcService, machine.Id, isRunning);
                            }
                            else
                            {
                                if (_noSignalSince.ContainsKey(machine.Id))
                                    _noSignalSince.Remove(machine.Id);
                            }

                            if (!_previousStates.ContainsKey(machine.Id))
                            {
                                _previousStates[machine.Id] = isRunning;
                                continue;
                            }
                            var previousState = _previousStates[machine.Id];
                            if (previousState != isRunning)
                            {
                                await HandleMachineEventAsyncWithPlc(db, plcService, machine.Id, isRunning);
                                _previousStates[machine.Id] = isRunning;
                            }
                            // Popup tetikleme: event açıldıktan 60 sn geçerse ve reason boşsa tetikle
                            openEvent = await db.MachineEvents.FirstOrDefaultAsync(e => e.MachineId == machine.Id && e.EndTime == null);
                            if (openEvent != null && string.IsNullOrWhiteSpace(openEvent.Reason))
                            {
                                var eventDuration = (now - openEvent.StartTime).TotalSeconds;
                                if (eventDuration >= 60)
                                {
                                    await _hubContext.Clients.All.SendAsync("MachineEventStarted", openEvent.Id, machine.Id, openEvent.EventType.ToString(), openEvent.StartTime);
                                    Console.WriteLine($"[POPUP] Makine {machine.Id} için event 1 dk doldu, popup tetiklendi, sebep bekleniyor.");
                                }
                            }
                        }
                        // Tüm makineler için işlemler bitti, şimdi SaveChanges
                        await db.SaveChangesAsync();
                    }
                }
                catch(Exception ex)
                {
                    _logger.LogError(ex, "PLCMonitoringService hata aldı, servis devam ediyor.");
                    await Task.Delay(1000, stoppingToken);
                }
                
                await Task.Delay(2000, stoppingToken);
            }
        }
        
    }
}


