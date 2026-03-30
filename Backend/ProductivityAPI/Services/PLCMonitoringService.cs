using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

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

        public PLCMonitoringService(
            IServiceProvider serviceProvider,
            ILogger<PLCMonitoringService> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("🚀🚀🚀 [PLCMonitoringService] PLC Monitoring Service BAŞLADI! (Tarih: {Time})", DateTime.Now);
            Console.WriteLine($"[PLCMonitoringService] 🚀🚀🚀 PLC Monitoring Service BAŞLADI! (Tarih: {DateTime.Now:yyyy-MM-dd HH:mm:ss})");

            // Proje açılırken 2 dakika bekle
            await Task.Delay(120000, stoppingToken);

            // 2 dakika sonunda planlanmış makinelere sinyal gelmeyenler için statü 0 session aç
            using (var scope = _serviceProvider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ProductivityDbContext>();
                var plcService = scope.ServiceProvider.GetRequiredService<PLCService>();
                var now = DateTime.Now;
                var machines = await db.Machines.Where(m => m.IsActive && m.isPlannedToWork && m.scheduleStartDate.HasValue && m.scheduleEndDate.HasValue && now >= m.scheduleStartDate.Value && now <= m.scheduleEndDate.Value).ToListAsync();
                foreach (var machine in machines)
                {
                    var isRunning = await plcService.IsMachineRunningAsync(machine.Id);
                    // Vardiya saat kontrolü: sadece vardiya saatindeyse statü 0 session aç
                    var activeShift = await db.Shifts.FirstOrDefaultAsync(s => s.IsActive);
                    if (activeShift != null)
                    {
                        int shiftStart = activeShift.StartTime.Hour;
                        int shiftEnd = activeShift.EndTime.Hour;
                        int hour = now.Hour;
                        bool isInShift = false;
                        if (shiftStart < shiftEnd)
                        {
                            isInShift = hour >= shiftStart && hour < shiftEnd;
                        }
                        else
                        {
                            isInShift = hour >= shiftStart || hour < shiftEnd;
                        }
                        if (!isInShift)
                        {
                            continue; // Vardiya saatinde değilse session açma
                        }
                    }
                    // Sinyal yoksa ve açık session yoksa statü 0 session aç
                    if (!isRunning)
                    {
                        var openSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machine.Id && ms.EndTime == null);
                        if (openSession == null)
                        {
                            // --- YENİ: Statü 0 session açmadan önce açık eventları kapat ---
                            // MachineEvents
                            var openMachineEvents = await db.MachineEvents.Where(e => e.MachineId == machine.Id && e.EndTime == null).ToListAsync();
                            foreach (var ev in openMachineEvents)
                            {
                                ev.EndTime = now;
                                // Reason'ı değiştirme, orijinal sebep kalsın
                                db.MachineEvents.Update(ev);
                            }
                            // WorkerEvents (makineye bağlı çalışanlar için)
                            var openWorkSessions = await db.WorkSessions.Where(ws => ws.MachineId == machine.Id && ws.EndTime == null).ToListAsync();
                            foreach (var ws in openWorkSessions)
                            {
                                var openWorkerEvents = await db.WorkerEvents.Where(we => we.EmployeeId == ws.EmployeeId && we.EndTime == null).ToListAsync();
                                foreach (var we in openWorkerEvents)
                                {
                                    we.EndTime = now;
                                    db.WorkerEvents.Update(we);
                                }
                            }
                            await db.SaveChangesAsync();
                            // --- Statü 0 session aç ---
                            var session = new MachineSession
                            {
                                MachineId = machine.Id,
                                StartTime = now,
                                IsActive = true,
                                Status = MachineSessionStatus.MakineBaşlatılmadı
                            };
                            db.MachineSessions.Add(session);
                            await db.SaveChangesAsync();
                            _logger.LogInformation($"Makine {machine.Id} için statü 0 session açıldı (MakineBaşlatılmadı)");
                        }
                    }
                }
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await MonitorAllMachinesAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "❌ PLC monitoring hatası");
                }

                // 2 saniye bekle
                await Task.Delay(2000, stoppingToken);
            }

            _logger.LogInformation("🛑 PLC Monitoring Service durdu");
        }

        private async Task MonitorAllMachinesAsync()
        {
            using var scope = _serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ProductivityDbContext>();
            var plcService = scope.ServiceProvider.GetRequiredService<PLCService>();

            // Tüm aktif makineleri al
            var machines = await db.Machines
                .Where(m => m.IsActive)
                .ToListAsync();

            // SADECE: Eğer saat vardiya saatini geçtiyse, o anda çalışan tüm makine ve ona bağlı çalışanların sessionunu kapat, başka hiçbir şey yapma
            var now = DateTime.Now;
            var activeShift = await db.Shifts.FirstOrDefaultAsync(s => s.IsActive);
            if (activeShift != null)
            {
                int shiftStart = activeShift.StartTime.Hour;
                int shiftEnd = activeShift.EndTime.Hour;
                int hour = now.Hour;
                bool isInShift = false;
                if (shiftStart < shiftEnd)
                {
                    isInShift = hour >= shiftStart && hour < shiftEnd;
                }
                else
                {
                    // Gece vardiyası (örn. 22:00-06:00)
                    isInShift = hour >= shiftStart || hour < shiftEnd;
                }
                if (!isInShift)
                {
                    // Vardiya bitti, sadece açık MachineSession ve ona bağlı WorkSession'ları kapat
                    var openMachineSessions = await db.MachineSessions.Where(ms => ms.EndTime == null).ToListAsync();
                    foreach (var ms in openMachineSessions)
                    {
                        ms.EndTime = now;
                        ms.IsActive = false;
                        ms.EndReason = "Mesai Bitti";
                        ms.Status = MachineSessionStatus.MesaiBitti;
                        db.MachineSessions.Update(ms);
                        // Bağlı tüm aktif WorkSession'ları kapat
                        var openWorkSessions = await db.WorkSessions.Where(ws => ws.MachineId == ms.MachineId && ws.EndTime == null).ToListAsync();
                        foreach (var ws in openWorkSessions)
                        {
                            ws.EndTime = now;
                            ws.IsActive = false;
                            ws.EndReason = "Mesai Bitti";
                            ws.Status = WorkSessionStatus.MesaiBitti;
                            db.WorkSessions.Update(ws);
                        }
                    }
                    await db.SaveChangesAsync();
                    _logger.LogInformation($"Vardiya bitiminde tüm açık MachineSession ve bağlı WorkSession'lar kapatıldı.");
                    return;
                }
            }

            foreach (var machine in machines)
            {
                try
                {
                    // PLAN BİTİŞİ: Plan tarihi bittiyse makine ve work sessionları kapat, event oluşturma
                    if (machine.scheduleEndDate.HasValue && now > machine.scheduleEndDate.Value && machine.isPlannedToWork == false)
                    {
                        // Makine session kapat
                        var openMachineSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machine.Id && ms.EndTime == null);
                        if (openMachineSession != null)
                        {
                            openMachineSession.EndTime = now;
                            openMachineSession.IsActive = false;
                            openMachineSession.EndReason = "Planlama Bitti";
                            openMachineSession.Status = MachineSessionStatus.PlanBitti;
                            db.MachineSessions.Update(openMachineSession);
                            await db.SaveChangesAsync();
                            _logger.LogInformation($"Makine {machine.Id} için MachineSession plan bitişinde kapatıldı.");
                        }

                        // Bağlı tüm aktif WorkSession'ları kapat
                        var openWorkSessions = await db.WorkSessions.Where(ws => ws.MachineId == machine.Id && ws.EndTime == null).ToListAsync();
                        foreach (var ws in openWorkSessions)
                        {
                            ws.EndTime = now;
                            ws.IsActive = false;
                            ws.EndReason = "Planlama Bitti";
                            ws.Status = WorkSessionStatus.PlanBitti;
                            db.WorkSessions.Update(ws);
                        }
                        if (openWorkSessions.Count > 0)
                        {
                            await db.SaveChangesAsync();
                            _logger.LogInformation($"Makine {machine.Id} için {openWorkSessions.Count} WorkSession plan bitişinde kapatıldı.");
                        }
                        // Hiçbir şekilde MachineEvent veya WorkerEvent oluşturma
                        continue;
                    }
                    // Planlı çalışma aralığında ve isPlannedToWork ise
                    if (machine.scheduleStartDate.HasValue && machine.scheduleEndDate.HasValue && machine.isPlannedToWork)
                    {
                        if (now >= machine.scheduleStartDate.Value && now <= machine.scheduleEndDate.Value)
                        {
                            var status = await plcService.GetMachineStatusAsync(machine.Id);
                            if (status == null) continue;
                            var isRunning = status.IsRunning;
                            var openSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machine.Id && ms.EndTime == null);
                            // --- YENİ KURAL: Eğer makinede açık WorkSession yoksa (çalışan moladaysa), statü 0 session açılmaz ---
                            var openWorkSession = await db.WorkSessions.FirstOrDefaultAsync(ws => ws.MachineId == machine.Id && ws.EndTime == null);
                            if (!isRunning && openSession == null && openWorkSession != null)
                            {
                                // Sadece çalışan aktif çalışıyorsa statü 0 session açılır
                                var session = new MachineSession
                                {
                                    MachineId = machine.Id,
                                    StartTime = now,
                                    IsActive = true,
                                    Status = MachineSessionStatus.MakineBaşlatılmadı
                                };
                                db.MachineSessions.Add(session);
                                await db.SaveChangesAsync();
                                _logger.LogInformation($"Makine {machine.Id} için statü 0 session açıldı (MakineBaşlatılmadı) - Çalışan aktifti");
                            }
                            // Statü 0 session varsa kapat, statü 1 session açma mantığı
                            if (isRunning && openSession != null && openSession.Status == MachineSessionStatus.MakineBaşlatılmadı)
                            {
                                openSession.EndTime = now;
                                openSession.IsActive = false;
                                openSession.EndReason = "PLC sinyali geldi, session kapatıldı";
                                db.MachineSessions.Update(openSession);
                                await db.SaveChangesAsync();
                                _logger.LogInformation($"Makine {machine.Id} için statü 0 session kapatıldı, PLC sinyali geldi.");
                                // Statü 1 session yoksa aç - YALNIZCA PLC SİNYALİ GERÇEKTEN VARSA
                                var latestStatus = await plcService.GetMachineStatusAsync(machine.Id);
                                if (latestStatus != null && latestStatus.IsRunning)
                                {
                                    var activeSession = await db.MachineSessions.FirstOrDefaultAsync(ms => ms.MachineId == machine.Id && ms.EndTime == null && ms.Status == MachineSessionStatus.Aktif);
                                    if (activeSession == null)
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
                                        _logger.LogInformation($"Makine {machine.Id} için statü 1 session açıldı (Aktif)");
                                    }
                                }
                            }
                        }
                    }

                    // Eski mantık: Durum değişimi event
                    var status2 = await plcService.GetMachineStatusAsync(machine.Id);
                    if (status2 == null) continue;
                    if (!_previousStates.ContainsKey(machine.Id))
                    {
                        _previousStates[machine.Id] = status2.IsRunning;
                        continue;
                    }
                    var previousState = _previousStates[machine.Id];
                    var currentState = status2.IsRunning;
                    if (previousState != currentState)
                    {
                        _logger.LogInformation($"🔄 Makine {machine.Id} ({machine.Name}) durum değişti: {(previousState ? "ÇALIŞIYOR" : "DURDU")} → {(currentState ? "ÇALIŞIYOR" : "DURDU")}");
                        await plcService.HandleMachineEventAsync(machine.Id, currentState);
                        _previousStates[machine.Id] = currentState;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"❌ Makine {machine.Id} monitoring hatası");
                }
            }
        }
    }
}

