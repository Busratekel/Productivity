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
            var activeShift = await db.Shifts.FirstOrDefaultAsync(s => s.IsActive);
            var nowInSchedule = machine != null && machine.isPlannedToWork && machine.scheduleStartDate.HasValue && machine.scheduleEndDate.HasValue &&
                DateTime.Now >= machine.scheduleStartDate.Value && DateTime.Now <= machine.scheduleEndDate.Value && ShiftHelper.IsInShift(DateTime.Now, activeShift);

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
                // 3. Statü 0'dan 1'e geçişte sadece session açılır, event açılmaz
                if (openSession != null && openSession.Status == MachineSessionStatus.MakineBaşlatılmadı && isRunning)
                {
                    // Statü 0 MachineSession'ı kapat
                    openSession.EndTime = now;
                    openSession.IsActive = false;
                    openSession.EndReason = "Makine çalışmaya başladı (statü 0'dan 1'e geçiş)";
                    db.MachineSessions.Update(openSession);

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
                        var openWorkerEvents = await db.WorkerEvents
                            .Where(we => we.EndTime == null && we.EventType == WorkerEventType.MakineDuruşu)
                            .Join(db.WorkSessions,
                                we => we.WorkSessionId,
                                ws => ws.Id,
                                (we, ws) => new { WorkerEvent = we, WorkSession = ws })
                            .Where(x => x.WorkSession.MachineId == machineId)
                            .ToListAsync();
                        var employeeIds = new List<int>();
                        foreach (var x in openWorkerEvents)
                        {
                            x.WorkerEvent.EndTime = now;
                            db.WorkerEvents.Update(x.WorkerEvent);
                            employeeIds.Add(x.WorkSession.EmployeeId);
                            Console.WriteLine($"[AUTO WORKEREVENT] Çalışan {x.WorkSession.EmployeeId} için makine {machineId} tekrar çalıştı, WorkerEvent kapatıldı.");
                        }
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
                        // 4. Yeni WorkSession aç (her çalışan için)
                        var lastWorkSessions = new Dictionary<int, WorkSession>();
                        foreach (var x in openWorkerEvents)
                        {
                            lastWorkSessions[x.WorkSession.EmployeeId] = x.WorkSession;
                        }
                        foreach (var empId in employeeIds.Distinct())
                        {
                            string workType = lastWorkSessions.ContainsKey(empId) ? lastWorkSessions[empId].WorkType ?? string.Empty : string.Empty;
                            var newWs = new WorkSession
                            {
                                EmployeeId = empId,
                                MachineId = machineId,
                                StartTime = now,
                                IsActive = true,
                                Status = WorkSessionStatus.Aktif,
                                WorkType = workType
                            };
                            db.WorkSessions.Add(newWs);
                            Console.WriteLine($"[AUTO WORKSESSION] Çalışan {empId} için makine {machineId} tekrar çalıştı, yeni WorkSession başlatıldı.");
                        }
                        await db.SaveChangesAsync();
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
                        // 2. WorkerEvent'leri kapat
                        var openWorkerEvents = await db.WorkerEvents
                            .Where(we => we.EndTime == null && we.EventType == WorkerEventType.MakineDuruşu)
                            .Join(db.WorkSessions,
                                we => we.WorkSessionId,
                                ws => ws.Id,
                                (we, ws) => new { WorkerEvent = we, WorkSession = ws })
                            .Where(x => x.WorkSession.MachineId == machineId)
                            .ToListAsync();
                        var employeeIds = new List<int>();
                        foreach (var x in openWorkerEvents)
                        {
                            x.WorkerEvent.EndTime = now;
                            db.WorkerEvents.Update(x.WorkerEvent);
                            employeeIds.Add(x.WorkSession.EmployeeId);
                            Console.WriteLine($"[AUTO WORKEREVENT] Çalışan {x.WorkSession.EmployeeId} için makine {machineId} tekrar çalıştı, WorkerEvent kapatıldı.");
                        }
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
                        // 4. Yeni WorkSession aç (her çalışan için)
                        var lastWorkSessions = new Dictionary<int, WorkSession>();
                        foreach (var x in openWorkerEvents)
                        {
                            lastWorkSessions[x.WorkSession.EmployeeId] = x.WorkSession;
                        }
                        foreach (var empId in employeeIds.Distinct())
                        {
                            string workType = lastWorkSessions.ContainsKey(empId) ? lastWorkSessions[empId].WorkType ?? string.Empty : string.Empty;
                            var newWs = new WorkSession
                            {
                                EmployeeId = empId,
                                MachineId = machineId,
                                StartTime = now,
                                IsActive = true,
                                Status = WorkSessionStatus.Aktif,
                                WorkType = workType
                            };
                            db.WorkSessions.Add(newWs);
                            Console.WriteLine($"[AUTO WORKSESSION] Çalışan {empId} için makine {machineId} tekrar çalıştı, yeni WorkSession başlatıldı.");
                        }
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
                        var activeShift = await db.Shifts.FirstOrDefaultAsync(s => s.IsActive);
                        var machines = await db.Machines.Where(m => m.IsActive && m.isPlannedToWork && m.scheduleStartDate.HasValue && m.scheduleEndDate.HasValue).ToListAsync();

                        // MESAI BITISI: Vardiya bittiğinde tüm açık session/event'ları kapat
                        if (activeShift == null || !ShiftHelper.IsInShift(now, activeShift))
                        {
                            var openMachineSessions = await db.MachineSessions.Where(ms => ms.EndTime == null).ToListAsync();
                            foreach (var ms in openMachineSessions)
                            {
                                ms.EndTime = now;
                                ms.IsActive = false;
                                ms.EndReason = "Mesai Bitti";
                                db.MachineSessions.Update(ms);
                            }
                            var openWorkSessions = await db.WorkSessions.Where(ws => ws.EndTime == null).ToListAsync();
                            foreach (var ws in openWorkSessions)
                            {
                                ws.EndTime = now;
                                ws.IsActive = false;
                                ws.EndReason = "Mesai Bitti";
                                db.WorkSessions.Update(ws);
                            }
                            var openMachineEvents = await db.MachineEvents.Where(e => e.EndTime == null).ToListAsync();
                            foreach (var ev in openMachineEvents)
                            {
                                ev.EndTime = now;
                                ev.Description = (ev.Description ?? "") + " (Mesai Bitti)";
                                // EventType mevcut değerini değiştirme (koru)
                                db.MachineEvents.Update(ev);
                            }
                            var openWorkerEvents = await db.WorkerEvents.Where(e => e.EndTime == null).ToListAsync();
                            foreach (var ev in openWorkerEvents)
                            {
                                ev.EndTime = now;
                                db.WorkerEvents.Update(ev);
                            }
                            await db.SaveChangesAsync();
                            Console.WriteLine($"[MESAI BITTI] Tüm açık session ve event'lar kapatıldı.");
                            await Task.Delay(2000, stoppingToken);
                            continue;
                        }

                        foreach (var machine in machines)
                        {
                            if (machine == null || !machine.scheduleStartDate.HasValue || !machine.scheduleEndDate.HasValue)
                                continue;

                            // PLAN BITISI: Plan bitiş tarihi geçtiyse ilgili makinenin session/event'larını kapat
                            if (now > machine.scheduleEndDate.Value)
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

                            // STATÜ 0: 2 dakika sinyal yoksa ve hiç session yoksa statü 0 session aç

                            var isRunning = await plcService.IsMachineRunningAsync(machine.Id);
                            var openSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machine.Id && ms.EndTime == null);
                            var openEvent = await db.MachineEvents.FirstOrDefaultAsync(e => e.MachineId == machine.Id && e.EndTime == null);

                            // STATÜ 0: 2 dakika sinyal yoksa ve hiç session yoksa statü 0 session aç
                            if (!isRunning && openSession == null && openEvent == null)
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
                                        var session = new MachineSession
                                        {
                                            MachineId = machine.Id,
                                            StartTime = now,
                                            IsActive = true,
                                            Status = MachineSessionStatus.MakineBaşlatılmadı
                                        };
                                        db.MachineSessions.Add(session);
                                        // SaveChanges burada yapılmıyor, döngü sonunda yapılacak
                                        Console.WriteLine($"[STATU0] Makine {machine.Id} için statü 0 session açıldı (MakineBaşlatılmadı, 2 dk)");
                                        _noSignalSince.Remove(machine.Id);
                                    }
                                    else
                                    {
                                        Console.WriteLine($"[WAIT] Makine {machine.Id} için statü 0 session bekliyor: {minutesPassed:F1} dakika geçti, 2 dk dolmadı.");
                                    }
                                }
                            }
                            // MAKİNE ÇALIŞIYORSA: HEMEN statü 1 session aç
                            else if (isRunning)
                            {
                                if (_noSignalSince.ContainsKey(machine.Id))
                                    _noSignalSince.Remove(machine.Id);

                                // Eğer açık session yoksa statü 1 aç
                                if (openSession == null && openEvent == null)
                                {
                                    var session = new MachineSession
                                    {
                                        MachineId = machine.Id,
                                        StartTime = now,
                                        IsActive = true,
                                        Status = MachineSessionStatus.Aktif
                                    };
                                    db.MachineSessions.Add(session);
                                }
                                // Makine çalışıyorsa her döngüde logla
                                Console.WriteLine($"[STATU1] Makine {machine.Id} için statü 1 session açıldı (Makine çalışıyor)");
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


