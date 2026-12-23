// ShiftHelper merkezi vardiya kontrolü için eklendi
using ProductivityAPI.Services;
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
        Task<bool> LockMachineAsync(int machineId);
               
        Task DisconnectAsync();
    }

    public class PLCService : IPLCService, IDisposable
           
    {
        private readonly IServiceProvider _serviceProvider;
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

        public PLCService(IServiceProvider serviceProvider, ILogger<PLCService> logger, IConfiguration configuration, ProductivityDbContext db)
        {
            _serviceProvider = serviceProvider;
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
        // Donanım okuma: Makine çalışıyor mu?
        public async Task<bool> IsMachineRunningAsync(int machineId)
        {
            if (_mockEnabled)
            {
                // Mock: Çalışıyor gibi göster
                return _machineRunningState.ContainsKey(machineId) ? _machineRunningState[machineId] : false;
            }
            var machine = await _db.Machines.FindAsync(machineId);
            if (machine == null || string.IsNullOrEmpty(machine.PLCRunBitAddress))
                return false;
            var plc = await GetOrCreatePlcConnectionAsync(machine.PLCIpAddress, (short)(machine.PLCRack ?? 0), (short)(machine.PLCSlot ?? 1));
            if (plc == null || !plc.IsConnected)
                return false;
            try
            {
                var run = plc.Read(machine.PLCRunBitAddress);
                return run is bool b && b;
            }
            catch
            {
                return false;
            }
        }

        // Donanım okuma: Makine durumu
        public async Task<MachineStatus> GetMachineStatusAsync(int machineId)
        {
            var machine = await _db.Machines.FindAsync(machineId);
            if (machine == null)
            {
                return new MachineStatus { MachineId = machineId, IsRunning = false, IsConnected = false, Error = "Makine bulunamadı" };
            }
            var plc = await GetOrCreatePlcConnectionAsync(machine.PLCIpAddress, (short)(machine.PLCRack ?? 0), (short)(machine.PLCSlot ?? 1));
            if (plc == null || !plc.IsConnected)
            {
                return new MachineStatus { MachineId = machineId, IsRunning = false, IsConnected = false, Error = "PLC bağlantısı yok" };
            }
            bool isRunning = false;
            try
            {
                isRunning = plc.Read(machine.PLCRunBitAddress) as bool? ?? false;
            }
            catch { }
            string? plcMachineName = null;
            if (!string.IsNullOrWhiteSpace(machine.PLCMachineNameAddress))
            {
                try
                {
                    plcMachineName = plc.Read(machine.PLCMachineNameAddress) as string;
                }
                catch { }
            }
            return new MachineStatus
            {
                MachineId = machineId,
                IsRunning = isRunning,
                IsConnected = true,
                Speed = 0,
                ProductionCount = 0,
                Fault = false,
                MachineName = plcMachineName ?? machine.Name,
                LastUpdated = DateTime.Now
            };
        }

        private void InvalidatePlcConnection(string? ipAddress, short rack, short slot)
        {
            if (string.IsNullOrWhiteSpace(ipAddress))
                return;
            var key = $"{ipAddress}:{rack}:{slot}";
            if (!_plcConnections.TryGetValue(key, out var plc))
                return;
            _plcConnections.Remove(key);
            try { plc.Close(); } catch { /* ignore */ }
            _logger.LogWarning("PLC bağlantısı geçersiz kılındı (yeniden bağlanılacak): {Key}", key);
        }

        private async Task<bool> WritePlcBitWithReconnectAsync(Machine machine, string address, bool value, string operation)
        {
            var rack = (short)(machine.PLCRack ?? 0);
            var slot = (short)(machine.PLCSlot ?? 1);
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                var plc = await GetOrCreatePlcConnectionAsync(machine.PLCIpAddress, rack, slot);
                if (plc == null || !plc.IsConnected)
                {
                    _logger.LogError("❌ PLC bağlantısı yok - Makine {MachineId} ({Operation})", machine.Id, operation);
                    return false;
                }
                try
                {
                    plc.Write(address, value);
                    return true;
                }
                catch (Exception ex) when (attempt == 1)
                {
                    _logger.LogWarning(ex, "PLC {Operation} başarısız (deneme 1) - Makine {MachineId}, bağlantı yenileniyor", operation, machine.Id);
                    InvalidatePlcConnection(machine.PLCIpAddress, rack, slot);
                }
            }
            return false;
        }

        public async Task<bool> UnlockMachineAsync(int machineId)
        {
            try
            {
                var machine = await _db.Machines.FindAsync(machineId);
                if (machine == null || string.IsNullOrEmpty(machine.PLCIpAddress) || string.IsNullOrEmpty(machine.PLCFaultBitAddress))
                {
                    _logger.LogWarning($"Makine {machineId} PLC veya FaultBit bilgisi eksik");
                    return false;
                }
                var ok = await WritePlcBitWithReconnectAsync(machine, machine.PLCFaultBitAddress, false, "kilit açma");
                if (ok)
                    _logger.LogInformation($"🔓 PLC kilitleme bayrağı temizlendi - Makine {machineId} tekrar başlatılabilir");
                return ok;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"❌ PLC kilit açma hatası - Makine {machineId}");
                return false;
            }
        }
        public async Task<bool> LockMachineAsync(int machineId)
        {
            try
            {
                var machine = await _db.Machines.FindAsync(machineId);
                if (machine == null || string.IsNullOrEmpty(machine.PLCIpAddress) || string.IsNullOrEmpty(machine.PLCFaultBitAddress))
                {
                    _logger.LogWarning($"Makine {machineId} PLC veya FaultBit bilgisi eksik");
                    return false;
                }
                var ok = await WritePlcBitWithReconnectAsync(machine, machine.PLCFaultBitAddress, true, "kilitleme");
                if (ok)
                    _logger.LogInformation($"🔒 PLC kilitleme bayrağı SETLENDİ - Makine {machineId} KİLİTLENDİ");
                else
                    _logger.LogError($"❌ PLC kilitleme başarısız - Makine {machineId}");
                return ok;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"❌ PLC kilitleme hatası - Makine {machineId}");
                return false;
            }
        }

        public async Task<bool> IsMachineLockedAsync(int machineId)
        {
            var machine = await _db.Machines.FindAsync(machineId);
            if (machine == null || string.IsNullOrEmpty(machine.PLCFaultBitAddress))
                return false;
            var plc = await GetOrCreatePlcConnectionAsync(machine.PLCIpAddress, (short)(machine.PLCRack ?? 0), (short)(machine.PLCSlot ?? 1));
            if (plc == null || !plc.IsConnected)
                return false;
            try
            {
                var fault = plc.Read(machine.PLCFaultBitAddress);
                return fault is bool b && b; // true ise kilitli
            }
            catch
            {
                return false;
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

        private async Task<bool> RequiresMandatoryStopReasonAsync(int machineId)
        {
            var openEvent = await _db.MachineEvents
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.MachineId == machineId && e.EndTime == null);
            if (openEvent == null || !string.IsNullOrWhiteSpace(openEvent.Reason))
                return false;
            return (DateTime.Now - openEvent.StartTime).TotalSeconds >= 60;
        }

        public async Task<bool> StartMachineAsync(int machineId)
        {
            if (await RequiresMandatoryStopReasonAsync(machineId))
            {
                await LockMachineAsync(machineId);
                _logger.LogWarning("Makine {MachineId} başlatma reddedildi: 60sn üstü duruşta sebep seçilmedi", machineId);
                return false;
            }
            // Sadece PLC'ye START sinyali gönder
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
                    plc.Write(machine.PLCRunBitAddress, true);
                    _logger.LogInformation($"✅ PLC'ye START sinyali gönderildi - Makine {machineId} ({machine.PLCRunBitAddress})");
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
            
            // Sadece PLC'ye STOP sinyali gönder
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
                    plc.Write(machine.PLCRunBitAddress, false);
                    _logger.LogInformation($"🛑 PLC'ye STOP sinyali gönderildi - Makine {machineId} ({machine.PLCRunBitAddress})");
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
        public void Dispose()
        {
            // Static PLC bağlantılarını kapatma - diğer requestler kullanıyor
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
