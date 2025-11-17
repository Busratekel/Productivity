using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;

namespace ProductivityAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DataMaintenanceController : ControllerBase
{
    private readonly ProductivityDbContext _context;
    private readonly ILogger<DataMaintenanceController> _logger;

    public DataMaintenanceController(ProductivityDbContext context, ILogger<DataMaintenanceController> logger)
    {
        _context = context;
        _logger = logger;
    }

    // POST: api/datamaintenance/clear
    [HttpPost("clear")]
    public async Task<IActionResult> ClearTables([FromBody] ClearTablesRequest request)
    {
        try
        {
            var result = new Dictionary<string, int>();

            // SIRALAMA ÖNEMLİ! Foreign key constraint'ler nedeniyle ters sırada sil
            // WorkerEvents -> WorkSessionId FK -> WorkSessions
            
            // 1. WorkerEvents (WorkSessions'a bağımlı - önce sil!)
            if (request.ClearWorkerEvents)
            {
                var events = await _context.WorkerEvents.ToListAsync();
                var count = events.Count;
                _context.WorkerEvents.RemoveRange(events);
                await _context.SaveChangesAsync();
                result["WorkerEvents"] = count;
                _logger.LogInformation($"✅ WorkerEvents temizlendi: {count} kayıt");
            }

            // 2. WorkSessions (artık güvenli)
            if (request.ClearWorkSessions)
            {
                var sessions = await _context.WorkSessions.ToListAsync();
                var count = sessions.Count;
                _context.WorkSessions.RemoveRange(sessions);
                await _context.SaveChangesAsync();
                result["WorkSessions"] = count;
                _logger.LogInformation($"✅ WorkSessions temizlendi: {count} kayıt");
            }

            // 3. MachineSessions (YENİ - makine çalışma kayıtları)
            if (request.ClearMachineSessions)
            {
                var sessions = await _context.MachineSessions.ToListAsync();
                var count = sessions.Count;
                _context.MachineSessions.RemoveRange(sessions);
                await _context.SaveChangesAsync();
                result["MachineSessions"] = count;
                _logger.LogInformation($"✅ MachineSessions temizlendi: {count} kayıt");
            }

            // 4. MachineEvents (makine duruş sebepleri)
            if (request.ClearMachineEvents)
            {
                var events = await _context.MachineEvents.ToListAsync();
                var count = events.Count;
                _context.MachineEvents.RemoveRange(events);
                await _context.SaveChangesAsync();
                result["MachineEvents"] = count;
                _logger.LogInformation($"✅ MachineEvents temizlendi: {count} kayıt");
            }

            // 5. ProductionOrders (bağımsız)
            if (request.ClearProductionOrders)
            {
                var orders = await _context.ProductionOrders.ToListAsync();
                var count = orders.Count;
                _context.ProductionOrders.RemoveRange(orders);
                await _context.SaveChangesAsync();
                result["ProductionOrders"] = count;
                _logger.LogInformation($"✅ ProductionOrders temizlendi: {count} kayıt");
            }

            return Ok(new { 
                message = "✅ Tablolar başarıyla temizlendi!", 
                deletedCounts = result,
                timestamp = DateTime.Now
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "❌ Tablo temizleme hatası");
            return StatusCode(500, new { 
                error = ex.Message,
                innerError = ex.InnerException?.Message 
            });
        }
    }
}

public class ClearTablesRequest
{
    public bool ClearWorkSessions { get; set; }
    public bool ClearWorkerEvents { get; set; }
    public bool ClearMachineSessions { get; set; } // YENİ
    public bool ClearMachineEvents { get; set; }
    public bool ClearProductionOrders { get; set; }
}

