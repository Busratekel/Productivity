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

        public async Task HandleMachineEventAsync(int machineId, bool isRunning)
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ProductivityDbContext>();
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
                // Önce session'ı kapat
                openSession.EndTime = now;
                openSession.IsActive = false;
                openSession.EndReason = "Makine durdu (Aktif session kapandı, event açılacak)";
                db.MachineSessions.Update(openSession);
                await db.SaveChangesAsync();

                // --- Aktif WorkSession'ları kapat ve WorkerEvent aç ---
                var openWorkSessions = await db.WorkSessions
                    .Where(ws => ws.MachineId == machineId && ws.EndTime == null && ws.Status == WorkSessionStatus.Aktif)
                    .ToListAsync();
                foreach (var ws in openWorkSessions)
                {
                    ws.EndTime = now;
                    ws.IsActive = false;
                    ws.EndReason = "Makine durdu (Makine kaynaklı)";
                    ws.Status = WorkSessionStatus.Aktif;
                    db.WorkSessions.Update(ws);

                    // WorkerEvent oluştur
                    var workerEvent = new WorkerEvent
                    {
                        EmployeeId = ws.EmployeeId,
                        WorkSessionId = ws.Id,
                        StartTime = now,
                        Reason = "Makine Duruşu",
                        Description = "Makine kaynaklı duruş",
                    };
                    db.WorkerEvents.Add(workerEvent);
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
                    Console.WriteLine($"[EVENT] Makine {machineId} için tanımsız event açıldı (60 sn kuralı başlatıldı)");
                }
                // Popup hemen tetiklenmez, 1 dk beklenir. (Aşağıda kontrol edilecek)
                return;
            }

            // 2. Event varken sinyal gelirse: event kapanmadan yeni session açılmaz!
            if (isRunning)
            {
                if (openEvent != null)
                {
                    // --- KİLİT KONTROLÜ: Event açık ve reason boşsa session açılmaz ---
                    if (string.IsNullOrWhiteSpace(openEvent.Reason))
                    {
                        Console.WriteLine($"[KİLİT] Makine {machineId} için event açık ve sebep seçilmemiş. Session açılmaz.");
                        return;
                    }
                    var eventDuration = (now - openEvent.StartTime).TotalSeconds;
                    if (eventDuration < 60)
                    {
                        // 1 dk dolmadan sinyal gelirse event otomatik kapanır, popup açılmaz
                        openEvent.EndTime = now;
                        openEvent.Description = "<1dk kısa duruş, popup açılmadı";
                        openEvent.EventType = MachineEventType.Tanımsız;
                        db.MachineEvents.Update(openEvent);
                        await db.SaveChangesAsync();
                        Console.WriteLine($"[AUTO CLOSE] Makine {machineId} için event <60sn sürdü, popup açılmadı, event otomatik kapandı");
                        await _hubContext.Clients.All.SendAsync("MachineEventEnded", openEvent.Id, machineId, openEvent.EventType.ToString(), openEvent.EndTime);
                        // --- PLC KİLİDİNİ KALDIR ---
                        var plcService = scope.ServiceProvider.GetRequiredService<PLCService>();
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
                            await db.SaveChangesAsync();
                        }
                        return;
                    }
                    else
                    {
                        // 1 dk dolduysa ve event hâlâ açık, popup tetiklenir, event hemen kapanır, sonra yeni session açılır
                        await _hubContext.Clients.All.SendAsync("MachineEventStarted", openEvent.Id, machineId, openEvent.EventType.ToString(), openEvent.StartTime);
                        Console.WriteLine($"[POPUP] Makine {machineId} için event 1 dk doldu, popup tetiklendi, sebep bekleniyor.");
                        // Eventi kapat
                        openEvent.EndTime = now;
                        openEvent.Description = ">=1dk duruş, popup açıldı, event kapandı";
                        db.MachineEvents.Update(openEvent);
                        await db.SaveChangesAsync();
                        await _hubContext.Clients.All.SendAsync("MachineEventEnded", openEvent.Id, machineId, openEvent.EventType.ToString(), openEvent.EndTime);
                        // --- PLC KİLİDİNİ KALDIR ---
                        var plcService = scope.ServiceProvider.GetRequiredService<PLCService>();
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
                            await db.SaveChangesAsync();
                        }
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
                    await db.SaveChangesAsync();
                }
                return;
            }
            // 3. Statü 0'dan 1'e geçişte sadece session açılır, event açılmaz
            if (openSession != null && openSession.Status == MachineSessionStatus.MakineBaşlatılmadı && isRunning)
            {
                // Statü 0 session varsa kapat
                if (openSession != null && openSession.Status == MachineSessionStatus.MakineBaşlatılmadı)
                {
                    openSession.EndTime = now;
                    openSession.IsActive = false;
                    openSession.EndReason = "Makine çalışmaya başladı (statü 0'dan 1'e geçiş)";
                    db.MachineSessions.Update(openSession);
                    await db.SaveChangesAsync();
                }

                // --- WorkSession statü 0'dan 1'e geçiş ---
                var openWorkSessions = await db.WorkSessions
                    .Where(ws => ws.MachineId == machineId && ws.EndTime == null && ws.Status == WorkSessionStatus.MakineBaşlatılmadı)
                    .ToListAsync();
                foreach (var ws in openWorkSessions)
                {
                    ws.EndTime = now;
                    ws.IsActive = false;
                    ws.EndReason = "Makine çalışmaya başladı (statü 0'dan 1'e geçiş)";
                    ws.Status = WorkSessionStatus.Aktif;
                    db.WorkSessions.Update(ws);
                }
                // Her çalışan için yeni Aktif WorkSession aç
                foreach (var ws in openWorkSessions)
                {
                    var newWs = new WorkSession
                    {
                        EmployeeId = ws.EmployeeId,
                        MachineId = ws.MachineId,
                        StartTime = now,
                        IsActive = true,
                        Status = WorkSessionStatus.Aktif,
                        WorkType = ws.WorkType,
                        ProductName = ws.ProductName,
                        PackagingType = ws.PackagingType,
                        ProductionOrderId = ws.ProductionOrderId
                    };
                    db.WorkSessions.Add(newWs);
                }
                await db.SaveChangesAsync();
                // Statü 1 session yoksa aç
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
                    await db.SaveChangesAsync();
                }
                Console.WriteLine($"[SESSION] Makine {machineId} için statü 1 (Aktif) session açıldı: {now:yyyy-MM-dd HH:mm:ss}");
                return;
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)             
        {
            _logger.LogInformation("🚀🚀🚀 [PLCMonitoringService] PLC Monitoring Service BAŞLADI! (Tarih: {Time})", DateTime.Now);
            Console.WriteLine($"[PLCMonitoringService] 🚀🚀🚀 PLC Monitoring Service BAŞLADI! (Tarih: {DateTime.Now:yyyy-MM-dd HH:mm:ss})");

            while (!stoppingToken.IsCancellationRequested)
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
                            await db.SaveChangesAsync();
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
                                    await db.SaveChangesAsync();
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

                            // Eğer statü 0 session açıksa kapat
                            if (openSession != null && openSession.Status == MachineSessionStatus.MakineBaşlatılmadı)
                            {
                                openSession.EndTime = now;
                                openSession.IsActive = false;
                                openSession.EndReason = "Makine çalışmaya başladı (statü 0'dan 1'e geçiş)";
                                db.MachineSessions.Update(openSession);
                                await db.SaveChangesAsync();
                                openSession = null;
                            }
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
                                await db.SaveChangesAsync();
                                Console.WriteLine($"[STATU1] Makine {machine.Id} için statü 1 session açıldı (Makine çalışıyor)");
                            }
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
                            await HandleMachineEventAsync(machine.Id, isRunning);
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
                }
                await Task.Delay(2000, stoppingToken);
            }
        }
        
    }
}


