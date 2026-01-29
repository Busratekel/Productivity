using S7.Net;
using ProductivityAPI.Data;
using ProductivityAPI.Models;
using System.Net;
using Microsoft.EntityFrameworkCore;

namespace ProductivityAPI.Services
{
    public interface IPLCService
    {
        Task<bool> IsConnectedAsync();
        Task<bool> IsMachineRunningAsync(int machineId);
        Task<MachineStatus> GetMachineStatusAsync(int machineId);
        Task<List<MachineStatus>> GetAllMachinesStatusAsync();
        Task<bool> StartMachineAsync(int machineId);
        Task<bool> StopMachineAsync(int machineId);
        Task<bool> SetSpeedAsync(int machineId, int rpm);
        Task<bool> UnlockMachineAsync(int machineId);
        Task DisconnectAsync();
    }

    public class PLCService : IPLCService, IDisposable
    {
        private readonly ILogger<PLCService> _logger;
        private readonly IConfiguration _configuration;
        private readonly ProductivityDbContext _db;
        private bool _isConnected = false;
        private readonly bool _mockEnabled;
        private readonly int _pollingInterval;

        // PLC bağlantıları - her makine için ayrı bağlantı (singleton pattern)
        private static readonly Dictionary<string, Plc> _plcConnections = new Dictionary<string, Plc>();
        private static readonly SemaphoreSlim _connectionLock = new SemaphoreSlim(1, 1);

        // Mock çalışma durumları
        private readonly Dictionary<int, bool> _machineRunningState = new Dictionary<int, bool>();
        private readonly Dictionary<int, int> _machineSpeedState = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _machineProductionState = new Dictionary<int, int>();
        private readonly Dictionary<int, bool> _lastMachineState = new Dictionary<int, bool>(); // Önceki durumu hatırla

        public PLCService(ILogger<PLCService> logger, IConfiguration configuration, ProductivityDbContext db)
        {
            _logger = logger;
            _configuration = configuration;
            _db = db;
            _pollingInterval = int.Parse(_configuration["PLC:PollingInterval"] ?? "1000");
            _mockEnabled = bool.TryParse(_configuration["PLC:MockEnabled"], out var mock) ? mock : true;

            _ = Task.Run(ConnectAsync);
        }

        private Task ConnectAsync()
        {
            try
            {
                // Mock modda da hazır kabul et
                _isConnected = true;
                _logger.LogInformation(_mockEnabled ? "PLC servisi hazır (Mock Mode)" : "PLC servisi hazır (S7.NetPlus)");
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PLC servisi başlatılamadı");
                _isConnected = false;
                return Task.CompletedTask;
            }
        }

        // PLC bağlantısını al veya yeni oluştur (singleton pattern)
        private async Task<Plc?> GetOrCreatePlcConnectionAsync(string? ipAddress, short rack, short slot)
        {
            await _connectionLock.WaitAsync();
            try
            {
                if (string.IsNullOrWhiteSpace(ipAddress))
                {
                    _logger.LogError("PLC bağlantısı için ipAddress null veya boş.");
                    return null;
                }
                var key = $"{ipAddress}:{rack}:{slot}";
                
                if (_plcConnections.TryGetValue(key, out var existingPlc))
                {
                    // Bağlantı varsa ve açıksa kullan
                    if (existingPlc.IsConnected)
                    {
                        return existingPlc;
                    }
                    else
                    {
                        // Bağlantı kopmuşsa yeniden aç
                        try
                        {
                            existingPlc.Open();
                            return existingPlc;
                        }
                        catch
                        {
                            // Açılamadıysa sil ve yenisini oluştur
                            _plcConnections.Remove(key);
                            existingPlc.Close();
                        }
                    }
                }
                
                // Yeni bağlantı oluştur
                var plc = new Plc(CpuType.S71200, ipAddress, rack, slot);
                plc.Open();
                _plcConnections[key] = plc;
                _logger.LogInformation($"PLC bağlantısı oluşturuldu: {key}");
                return plc;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"PLC bağlantısı oluşturulamadı: {ipAddress}");
                return null;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public Task<bool> IsConnectedAsync()
        {
            try
            {
                if (_mockEnabled) return Task.FromResult(true);
                return Task.FromResult(_isConnected);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PLC bağlantı kontrolü başarısız");
                _isConnected = false;
                return Task.FromResult(false);
            }
        }

        public async Task<bool> IsMachineRunningAsync(int machineId)
        {
            try
            {
                if (_mockEnabled)
                {
                    // Mock modda: sabit durum döndür (test için)
                    if (!_machineRunningState.ContainsKey(machineId)) 
                    {
                        _machineRunningState[machineId] = true; // Varsayılan: çalışıyor
                    }
                    return _machineRunningState[machineId];
                }

                var m = await _db.Machines.FindAsync(machineId);
                if (m == null || string.IsNullOrWhiteSpace(m.PLCIpAddress)) return false;
                var rack = (short)(m.PLCRack ?? 0);
                var slot = (short)(m.PLCSlot ?? 1);
                var runBitAddr = m.PLCRunBitAddress ?? "DB1.DBX0.0";
                // Singleton bağlantı kullan
                var plc = await GetOrCreatePlcConnectionAsync(m.PLCIpAddress, rack, slot);
                if (plc == null) return false;
                var run = plc.Read(runBitAddr);
                return run is bool b && b;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Makine {machineId} run biti okunamadı");
                if (_machineRunningState.TryGetValue(machineId, out var val)) return val;
                return false;
            }
        }

        public async Task<MachineStatus> GetMachineStatusAsync(int machineId)
        {
            try
            {
                if (_mockEnabled)
                {
                    // Mock modda: sabit durum döndür (test için)
                    if (!_machineRunningState.ContainsKey(machineId)) 
                    {
                        _machineRunningState[machineId] = true; // Varsayılan: çalışıyor
                    }
                    if (!_machineSpeedState.ContainsKey(machineId)) _machineSpeedState[machineId] = 1200;
                    if (!_machineProductionState.ContainsKey(machineId)) _machineProductionState[machineId] = 0;

                    // Basit simülasyon: çalışıyorsa hız +- küçük sapma, üretim artar
                    var running = _machineRunningState[machineId];
                    if (running)
                    {
                        _machineSpeedState[machineId] = Math.Max(0, _machineSpeedState[machineId] + Random.Shared.Next(-20, 21));
                        _machineProductionState[machineId] += Random.Shared.Next(0, 3);
                    }

                    // Mock modda da durum değişikliği algılaması - MachineEvent kaydetme
                    if (_lastMachineState.ContainsKey(machineId))
                    {
                        var lastState = _lastMachineState[machineId];
                        if (lastState != running)
                        {
                            // Durum değişti - MachineEvent kaydet
                            await HandleMachineEventAsync(machineId, running);
                            _lastMachineState[machineId] = running;
                        }
                    }
                    else
                    {
                        // İlk kez kontrol ediliyor - durumu kaydet ve START ise MachineEvent oluştur
                        _lastMachineState[machineId] = running;
                        if (running)
                        {
                            // İlk kez START sinyali geldi - MachineEvent oluştur
                            await HandleMachineEventAsync(machineId, running);
                        }
                    }

                    // Mock modda da makine durduğunda aktif WorkSession'ları otomatik kapat
                    if (!running)
                    {
                        var activeSessions = await _db.WorkSessions
                            .Where(ws => ws.MachineId == machineId && ws.IsActive && ws.EndTime == null)
                            .ToListAsync();
                        
                        foreach (var session in activeSessions)
                        {
                            session.EndTime = DateTime.Now;
                            session.IsActive = false;
                            session.EndReason = "Makine durdu";
                            _db.WorkSessions.Update(session);
                        }
                        
                        if (activeSessions.Any())
                        {
                            await _db.SaveChangesAsync();
                            _logger.LogInformation($"Mock modda makine {machineId} durduğunda {activeSessions.Count} aktif WorkSession kapatıldı");
                        }
                    }

                    return new MachineStatus
                    {
                        MachineId = machineId,
                        IsRunning = running,
                        IsConnected = true,
                        Speed = _machineSpeedState[machineId],
                        ProductionCount = _machineProductionState[machineId],
                        Fault = false,
                        LastUpdated = DateTime.Now
                    };
                }

                var m = await _db.Machines.FindAsync(machineId);
                if (m == null)
                {
                    return new MachineStatus { MachineId = machineId, IsRunning = false, IsConnected = false, Error = "Makine bulunamadı" };
                }
                if (string.IsNullOrWhiteSpace(m.PLCIpAddress))
                {
                    // PLC tanımlı değilse mock’a düş
                    var runMock = await IsMachineRunningAsync(machineId);
                    return new MachineStatus { MachineId = machineId, IsRunning = runMock, IsConnected = false, Speed = 0, ProductionCount = 0, LastUpdated = DateTime.Now };
                }

                var rack = (short)(m.PLCRack ?? 0);
                var slot = (short)(m.PLCSlot ?? 1);
                
                // Run Bit ve Makine İsmi okuyoruz
                var runBitAddr = m.PLCRunBitAddress ?? "DB1.DBX0.0";
                var machineNameAddr = m.PLCMachineNameAddress;
                
                // Singleton bağlantı kullan
                var plc = await GetOrCreatePlcConnectionAsync(m.PLCIpAddress, rack, slot);
                if (plc == null)
                {
                    return new MachineStatus { MachineId = machineId, IsRunning = false, IsConnected = false, Error = "PLC bağlantısı kurulamadı" };
                }
                if (plc == null)
                {
                    return new MachineStatus { MachineId = machineId, IsRunning = false, IsConnected = false, Error = "PLC bağlantısı kurulamadı" };
                }
                
                var run = plc.Read(runBitAddr) as bool? ?? false;
                
                // Durum değişikliği algılaması - MachineEvent kaydetme
                if (_lastMachineState.ContainsKey(machineId))
                {
                    var lastState = _lastMachineState[machineId];
                    if (lastState != run)
                    {
                        // Durum değişti - MachineEvent kaydet
                        await HandleMachineEventAsync(machineId, run);
                        _lastMachineState[machineId] = run;
                    }
                }
                else
                {
                    // İlk kez kontrol ediliyor - durumu kaydet ve START ise MachineEvent oluştur
                    _lastMachineState[machineId] = run;
                    if (run)
                    {
                        // İlk kez START sinyali geldi - MachineEvent oluştur
                        await HandleMachineEventAsync(machineId, run);
                    }
                }
                
                // Makine durduğunda aktif WorkSession'ları otomatik kapat
                if (!run)
                {
                    var activeSessions = await _db.WorkSessions
                        .Where(ws => ws.MachineId == machineId && ws.IsActive && ws.EndTime == null)
                        .ToListAsync();
                    
                    foreach (var session in activeSessions)
                    {
                        session.EndTime = DateTime.Now;
                        session.IsActive = false;
                        session.EndReason = "Makine durdu";
                        _db.WorkSessions.Update(session);
                    }
                    
                    if (activeSessions.Any())
                    {
                        await _db.SaveChangesAsync();
                        _logger.LogInformation($"Makine {machineId} durduğunda {activeSessions.Count} aktif WorkSession kapatıldı");
                    }
                }
                
                // Makine ismini PLC'den oku (eğer adres tanımlıysa)
                string? plcMachineName = null;
                if (!string.IsNullOrWhiteSpace(machineNameAddr))
                {
                    try
                    {
                        plcMachineName = plc.Read(machineNameAddr) as string;
                    }
                    catch
                    {
                        // Makine ismi okunamazsa log'la ama devam et
                        _logger.LogWarning($"Makine {machineId} ismi PLC'den okunamadı: {machineNameAddr}");
                    }
                }


                return new MachineStatus
                {
                    MachineId = machineId,
                    IsRunning = run,
                    IsConnected = true,
                    Speed = 0,
                    ProductionCount = 0,
                    Fault = false,
                    MachineName = plcMachineName ?? m.Name, // PLC'den gelen isim, yoksa DB'den
                    LastUpdated = DateTime.Now
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Makine {machineId} durumu alınamadı");
                return new MachineStatus
                {
                    MachineId = machineId,
                    IsRunning = false,
                    IsConnected = false,
                    Error = ex.Message
                };
            }
        }

        public async Task<List<MachineStatus>> GetAllMachinesStatusAsync()
        {
            var machines = new List<MachineStatus>();
            
            var list = _db.Machines.Where(x => x.IsActive).Select(x => x.Id).ToList();
            foreach (var id in list)
            {
                machines.Add(await GetMachineStatusAsync(id));
            }

            return machines;
        }

        public async Task<bool> StartMachineAsync(int machineId)
        {
            // ÖNEMLİ: Açık MachineEvent varsa (duruş sebebi seçilmemiş), makineyi başlatma!
            var openEvent = await _db.MachineEvents
                .Where(e => e.MachineId == machineId && e.EndTime == null)
                .FirstOrDefaultAsync();
            
            if (openEvent != null)
            {
                _logger.LogWarning($"❌ Makine {machineId} başlatılamaz! Açık MachineEvent var (ID: {openEvent.Id}, Reason: {openEvent.Reason}). Önce duruş sebebi seçilmeli!");
                return false;
            }
            
            // Mock modda simülasyon için kullanılabilir
            if (_mockEnabled)
            {
                _machineRunningState[machineId] = true;
                _logger.LogInformation($"✅ Makine {machineId} START (Mock)");
                
                // Machine Event kaydetme mantığı
                await HandleMachineEventAsync(machineId, true);
                
                return true;
            }
            
            // GERÇEK PLC KONTROLÜ: PLC'ye START sinyali gönder
            try
            {
                var machine = await _db.Machines.FindAsync(machineId);
                if (machine == null || string.IsNullOrEmpty(machine.PLCRunBitAddress))
                {
                    _logger.LogWarning($"Makine {machineId} PLC bilgisi eksik");
                    return false;
                }
                
                var plc = await GetOrCreatePlcConnectionAsync(machine.PLCIpAddress, (short)(machine.PLCRack ?? 0), (short)(machine.PLCSlot ?? 1));
                if (plc != null && plc.IsConnected)
                {
                    // PLC'de START biti 1 yap (örnek: DB1.DBX0.0 = true)
                    plc.Write(machine.PLCRunBitAddress, true);
                    _logger.LogInformation($"✅ PLC'ye START sinyali gönderildi - Makine {machineId} ({machine.PLCRunBitAddress})");
                    
                    // Machine Event kaydetme mantığı
                    await HandleMachineEventAsync(machineId, true);
                    
                    return true;
                }
                else
                {
                    _logger.LogError($"❌ PLC bağlantısı yok - Makine {machineId}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"❌ PLC START komutu hatası - Makine {machineId}");
                return false;
            }
        }

        public async Task<bool> StopMachineAsync(int machineId)
        {
            // Mock modda simülasyon
            if (_mockEnabled)
            {
                // Mock modda makine durumunu değiştir
                _machineRunningState[machineId] = false;
                _logger.LogInformation($"🛑 Makine {machineId} STOP (Mock)");
                
                // Machine Event kaydetme mantığı - açık event'i kapat
                await HandleMachineEventAsync(machineId, false);
                
                return true;
            }
            
            // GERÇEK PLC KONTROLÜ: PLC'ye STOP sinyali gönder
            try
            {
                var machine = await _db.Machines.FindAsync(machineId);
                if (machine == null || string.IsNullOrEmpty(machine.PLCRunBitAddress))
                {
                    _logger.LogWarning($"Makine {machineId} PLC bilgisi eksik");
                    return false;
                }
                
                var plc = await GetOrCreatePlcConnectionAsync(machine.PLCIpAddress, (short)(machine.PLCRack ?? 0), (short)(machine.PLCSlot ?? 1));
                if (plc != null && plc.IsConnected)
                {
                    // PLC'de START biti 0 yap (makineyi durdur)
                    plc.Write(machine.PLCRunBitAddress, false);
                    _logger.LogInformation($"🛑 PLC'ye STOP sinyali gönderildi - Makine {machineId} ({machine.PLCRunBitAddress})");
                    
                    // Machine Event kaydetme mantığı
                    await HandleMachineEventAsync(machineId, false);
                    
                    return true;
                }
                else
                {
                    _logger.LogError($"❌ PLC bağlantısı yok - Makine {machineId}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"❌ PLC STOP komutu hatası - Makine {machineId}");
                return false;
            }
        }

        public Task<bool> SetSpeedAsync(int machineId, int rpm)
        {
            // Hız PLC'ye yazılmıyor, sadece okuyoruz
            if (_mockEnabled)
            {
                _machineSpeedState[machineId] = Math.Max(0, rpm);
                _logger.LogInformation($"Makine {machineId} hız {rpm} rpm (Mock)");
                return Task.FromResult(true);
            }
            
            _logger.LogWarning("SetSpeedAsync çağrıldı ama PLC'ye yazma yapmıyoruz");
            return Task.FromResult(false);
        }

        public async Task DisconnectAsync()
        {
            try
            {
                await _connectionLock.WaitAsync();
                try
                {
                    foreach (var plc in _plcConnections.Values)
                    {
                        try
                        {
                            plc.Close();
                        }
                        catch { /* ignore */ }
                    }
                    _plcConnections.Clear();
                }
                finally
                {
                    _connectionLock.Release();
                }
                
                _isConnected = false;
                _logger.LogInformation("PLC servisi bağlantıları kapatıldı");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PLC bağlantıları kapatılamadı");
            }
        }

        public async Task<bool> UnlockMachineAsync(int machineId)
        {
            _logger.LogInformation($"🔓 Makine {machineId} kilidi açılıyor...");
            
            // Mock modda simülasyon
            if (_mockEnabled)
            {
                _logger.LogInformation($"🔓 Makine {machineId} kilidi açıldı (Mock)");
                return true;
            }
            
            // GERÇEK PLC: Kilitleme bayrağını temizle
            try
            {
                var machine = await _db.Machines.FindAsync(machineId);
                if (machine == null || string.IsNullOrEmpty(machine.PLCIpAddress))
                {
                    _logger.LogWarning($"Makine {machineId} PLC bilgisi eksik");
                    return false;
                }
                
                var plc = await GetOrCreatePlcConnectionAsync(machine.PLCIpAddress, (short)(machine.PLCRack ?? 0), (short)(machine.PLCSlot ?? 1));
                if (plc != null && plc.IsConnected)
                {
                    // PLC'deki kilitleme bayrağını temizle (DB1.DBX10.0 = false)
                    plc.Write("DB1.DBX10.0", false); // Kilitleme bayrağını temizle
                    _logger.LogInformation($"🔓 PLC kilitleme bayrağı temizlendi - Makine {machineId} tekrar başlatılabilir");
                    return true;
                }
                else
                {
                    _logger.LogError($"❌ PLC bağlantısı yok - Makine {machineId}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"❌ PLC kilit açma hatası - Makine {machineId}");
                return false;
            }
        }

        // Machine Event kaydetme mantığı - Doğru Start/Stop mantığı
        /// <summary>
        /// YENİ MANTIK: MachineSession oluştur/kapat (sadece çalışma start/stop)
        /// MachineEvent popup'tan gelecek (duruş sebepleri)
        /// </summary>
        public async Task HandleMachineEventAsync(int machineId, bool isRunning)
        {
            try
            {
                // Açık MachineSession kontrol et
                var openSession = await _db.MachineSessions
                    .Where(ms => ms.MachineId == machineId && ms.EndTime == null)
                    .FirstOrDefaultAsync();

                if (isRunning)
                {
                    var now = DateTime.Now;
                    
                    // 1. Açık MachineEvent varsa kontrol et
                    var openEvent = await _db.MachineEvents
                        .Where(e => e.MachineId == machineId && e.EndTime == null)
                        .FirstOrDefaultAsync();
                    
                    if (openEvent != null)
                    {
                        var elapsedSeconds = (now - openEvent.StartTime).TotalSeconds;
                        
                        // EĞER >60 saniye geçti VE Reason hala null → Makineyi DURDUR (sebep seçilmeli!)
                        if (elapsedSeconds >= 60 && string.IsNullOrEmpty(openEvent.Reason))
                        {
                            _logger.LogWarning($"❌ Makine {machineId} başlatılamaz! >1dk geçti ama duruş sebebi seçilmedi. Makineyi durduruyorum...");
                            try
                            {
                                var machine = await _db.Machines.FirstOrDefaultAsync(m => m.Id == machineId);
                                if (machine != null && !string.IsNullOrEmpty(machine.PLCIpAddress) && !string.IsNullOrEmpty(machine.PLCFaultBitAddress))
                                {
                                    var plc = new Plc(
                                        CpuType.S7300,
                                        machine.PLCIpAddress,
                                        (short)(machine.PLCRack ?? 0),
                                        (short)(machine.PLCSlot ?? 2)
                                    );
                                    plc.Open();
                                    plc.Write(machine.PLCFaultBitAddress, true); // Kilit: 1
                                    plc.Close();
                                    _logger.LogInformation($"🔒 PLC kilit bayrağı SET edildi - Makine {machineId} (Sebep seçilmedi)");
                                }
                                else
                                {
                                    _logger.LogWarning($"Makine {machineId} için PLC adres bilgileri eksik, kilit gönderilemedi.");
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger.LogError(ex, $"Makine {machineId} için PLC kilit yazma hatası");
                            }
                            if (_mockEnabled)
                            {
                                _machineRunningState[machineId] = false;
                            }
                            return; // Makine başlatılmasın!
                        }
                        
                        // EĞER <60 saniye VEYA Reason dolu → MachineEvent'i kapat, makine başlasın
                        openEvent.EndTime = now;
                        _db.MachineEvents.Update(openEvent);
                        await _db.SaveChangesAsync();
                        _logger.LogInformation($"✅ MachineEvent #{openEvent.Id} kapatıldı - Makine {machineId} başladı (Reason: {openEvent.Reason ?? "Tanımsız"}, Süre: {elapsedSeconds:F0}sn)");
                    }
                    
                    // 2. Makine START - Yeni MachineSession aç
                    if (openSession == null)
                    {
                        var newSession = new MachineSession
                        {
                            MachineId = machineId,
                            StartTime = now,
                            IsActive = true
                        };
                        _db.MachineSessions.Add(newSession);
                        await _db.SaveChangesAsync();
                        _logger.LogInformation($"✅ Yeni MachineSession #{newSession.Id} - Makine {machineId} çalışmaya başladı");

                        // ÖNEMLİ: WorkerEvent'leri KAPATMA!
                        // Çalışan hala boşta, istediği makineye gidebilir
                        // Kart okuttuğu anda WorkerEvent kapanacak (WorkSessionsController'da)
                        _logger.LogInformation($"ℹ️ Makine {machineId} başladı - Çalışanlar kart okutana kadar WorkerEvent'ler açık kalacak");
                    }
                    else
                    {
                        _logger.LogWarning($"⚠️ Makine {machineId} zaten çalışıyor (MachineSession #{openSession.Id})");
                    }
                }
                else
                {
                    var now = DateTime.Now;
                    
                    // Makine STOP - Açık MachineSession'ı kapat
                    if (openSession != null)
                    {
                        openSession.EndTime = now;
                        openSession.IsActive = false;
                        openSession.EndReason = "Makine durdu (PLC)";
                        _db.MachineSessions.Update(openSession);
                        await _db.SaveChangesAsync();
                        _logger.LogInformation($"🛑 MachineSession #{openSession.Id} kapatıldı - Makine {machineId} durdu");
                    }
                    else
                    {
                        _logger.LogWarning($"⚠️ Makine {machineId} durdu ama açık MachineSession yok");
                    }
                    
                    // ÖNEMLİ: O makinede çalışan TÜM çalışanların WorkSession'larını kapat ve WorkerEvent oluştur
                    // NOT: IsActive kontrolü YOK - çünkü WorkSession zaten kapanmış olabilir
                    var activeWorkSessions = await _db.WorkSessions
                        .Where(ws => ws.MachineId == machineId && ws.EndTime == null)
                        .ToListAsync();
                    
                    // EĞER WORKSESSION YOK AMA MAKINE DAHA ÖNCE ÇALIŞIYORDU:
                    // Son 10 saniye içinde kapanan WorkSession'ları al (makine durmadan hemen önce kapanmış olabilir)
                    if (activeWorkSessions.Count == 0)
                    {
                        var recentlyClosed = await _db.WorkSessions
                            .Where(ws => ws.MachineId == machineId 
                                      && ws.EndTime != null 
                                      && ws.EndTime.Value >= now.AddSeconds(-10))
                            .ToListAsync();
                        
                        if (recentlyClosed.Count > 0)
                        {
                            _logger.LogInformation($"🔍 Makine {machineId} - Son 10sn içinde {recentlyClosed.Count} WorkSession kapanmış, onlar için WorkerEvent oluşturulacak");
                            activeWorkSessions = recentlyClosed;
                        }
                    }
                    
                    _logger.LogInformation($"🔍 Makine {machineId} durdu - {activeWorkSessions.Count} aktif WorkSession bulundu");
                    
                    foreach (var workSession in activeWorkSessions)
                    {
                        // WorkSession'ı kapat (sadece açık olanları)
                        if (workSession.EndTime == null)
                        {
                            workSession.EndTime = now;
                            workSession.DurationHours = (now - workSession.StartTime).TotalHours;
                            workSession.EndReason = "Makine Durdu";
                            workSession.IsActive = false;
                            _db.WorkSessions.Update(workSession);
                            _logger.LogInformation($"🛑 WorkSession #{workSession.Id} kapatıldı - Çalışan #{workSession.EmployeeId}");
                        }
                    }
                    await _db.SaveChangesAsync();
                    
                    // WorkerEvent oluştur (makine duruşu molası)
                    foreach (var workSession in activeWorkSessions)
                    {
                        var workerEvent = new WorkerEvent
                        {
                            EmployeeId = workSession.EmployeeId,
                            WorkSessionId = workSession.Id,
                            EventType = WorkerEventType.Diğer, // Makine duruşu
                            StartTime = now,
                            Reason = "Makine Durdu", // Henüz sebep belli değil
                            CreatedAt = now
                        };
                        _db.WorkerEvents.Add(workerEvent);
                        _logger.LogInformation($"✅ WorkerEvent oluşturuldu - Çalışan #{workSession.EmployeeId} (Makine Durdu)");
                    }
                    await _db.SaveChangesAsync();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"MachineSession işleme hatası - Makine {machineId}");
            }
        }

        public void Dispose()
        {
            // Static PLC bağlantılarını kapatma - diğer requestler kullanıyor
            // DisconnectAsync().Wait();
            // _connectionLock.Dispose(); // Do not dispose static semaphore
        }

    }

    public class MachineStatus
    {
        public int MachineId { get; set; }
        public string? MachineName { get; set; } // PLC'den okunan makine ismi
        public bool IsRunning { get; set; }
        public bool IsConnected { get; set; }
        public int Speed { get; set; }
        public int ProductionCount { get; set; }
        public bool Fault { get; set; }
        public DateTime LastUpdated { get; set; }
        public string? Error { get; set; }
    }
}
