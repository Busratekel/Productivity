using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;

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
            _logger.LogInformation("🚀 PLC Monitoring Service başlatıldı");

            // 5 saniye bekle (uygulama başlarken)
            await Task.Delay(5000, stoppingToken);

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

            foreach (var machine in machines)
            {
                try
                {
                    // PLC'den makine durumunu oku
                    var status = await plcService.GetMachineStatusAsync(machine.Id);
                    
                    if (status == null) continue;

                    // Önceki durumu kontrol et
                    if (!_previousStates.ContainsKey(machine.Id))
                    {
                        _previousStates[machine.Id] = status.IsRunning;
                        continue;
                    }

                    var previousState = _previousStates[machine.Id];
                    var currentState = status.IsRunning;

                    // Durum değişti mi?
                    if (previousState != currentState)
                    {
                        _logger.LogInformation($"🔄 Makine {machine.Id} ({machine.Name}) durum değişti: {(previousState ? "ÇALIŞIYOR" : "DURDU")} → {(currentState ? "ÇALIŞIYOR" : "DURDU")}");
                        
                        // HandleMachineEventAsync çağır
                        await plcService.HandleMachineEventAsync(machine.Id, currentState);
                        
                        // Durumu güncelle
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

