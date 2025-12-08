using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class TailoringStationsController : ControllerBase
{
    private readonly ProductivityDbContext _context;
    private readonly ILogger<TailoringStationsController> _logger;

    public TailoringStationsController(ProductivityDbContext context, ILogger<TailoringStationsController> logger)
    {
        _context = context;
        _logger = logger;
    }

    // GET: api/TailoringStations
    [HttpGet]
    public async Task<ActionResult<IEnumerable<object>>> GetAll(
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null)
    {
        var query = _context.TailoringStations.AsQueryable();
        
        // Tarih filtresi: Rapor aralığı ile kesişen istasyonları al (StartDate <= endDate && EndDate >= startDate)
        if (startDate.HasValue && endDate.HasValue)
        {
            query = query.Where(ts => ts.StartDate <= endDate.Value && ts.EndDate >= startDate.Value);
        }
        else if (startDate.HasValue)
        {
            query = query.Where(ts => ts.EndDate >= startDate.Value);
        }
        else if (endDate.HasValue)
        {
            query = query.Where(ts => ts.StartDate <= endDate.Value);
        }

        var today = DateTime.Now.Date;
        
        // Eğer tarih filtresi yoksa, sadece tarih geçmemiş veya tamamlanmış istasyonları göster
        if (!startDate.HasValue && !endDate.HasValue)
        {
            query = query.Where(ts => ts.EndDate >= today || ts.Status == "Completed");
        }
        
        var stations = await query
            .OrderByDescending(ts => ts.CreatedAt)
            .ToListAsync();

        var result = new List<object>();
        
        foreach (var station in stations)
        {
            // Bugün bu istasyonda çalışan tüm çalışanlar (aktif + tamamlanmış)
            var currentEmployees = await _context.WorkSessions
                .Where(ws => ws.TailoringStationId == station.Id && ws.StartTime >= today)
                .Select(ws => ws.EmployeeId)
                .Distinct()
                .CountAsync();

            result.Add(new
            {
                id = station.Id,
                name = station.Name,
                productName = station.ProductName,
                plannedEmployeeCount = station.PlannedEmployeeCount,
                currentEmployees = currentEmployees,
                plannedQuantity = station.PlannedQuantity,
                currentQuantity = station.ActualQuantity, // ✅ ActualQuantity kullan
                dailyTargetQuantity = station.DailyTargetQuantity,
                status = station.Status,
                isActive = station.IsActive,
                startDate = station.StartDate,
                endDate = station.EndDate,
                createdAt = station.CreatedAt,
                utilizationPercent = station.PlannedEmployeeCount > 0 
                    ? (currentEmployees * 100.0 / station.PlannedEmployeeCount) 
                    : 0,
                completionPercent = station.PlannedQuantity > 0 
                    ? (station.ActualQuantity * 100.0 / station.PlannedQuantity) 
                    : 0
            });
        }

        return Ok(result);
    }

    // GET: api/TailoringStations/{id}
    [HttpGet("{id}")]
    public async Task<ActionResult<object>> GetById(int id)
    {
        var station = await _context.TailoringStations.FindAsync(id);
        
        if (station == null)
            return NotFound();

        // Bugün bu istasyonda çalışan tüm çalışanlar (aktif + tamamlanmış)
        var today = DateTime.Now.Date;
        var currentEmployees = await _context.WorkSessions
            .Where(ws => ws.TailoringStationId == id && ws.StartTime >= today)
            .Select(ws => ws.EmployeeId)
            .Distinct()
            .CountAsync();

        return Ok(new
        {
            id = station.Id,
            name = station.Name,
            productName = station.ProductName,
            plannedEmployeeCount = station.PlannedEmployeeCount,
            currentEmployees = currentEmployees,
            plannedQuantity = station.PlannedQuantity,
            currentQuantity = station.ActualQuantity, // ✅ ActualQuantity kullan
            dailyTargetQuantity = station.DailyTargetQuantity,
            isActive = station.IsActive,
            startDate = station.StartDate,
            endDate = station.EndDate,
            createdAt = station.CreatedAt
        });
    }

    // GET: api/TailoringStations/{id}/current-employees
    [HttpGet("{id}/current-employees")]
    public async Task<ActionResult<object>> GetCurrentEmployees(int id)
    {
        var station = await _context.TailoringStations.FindAsync(id);
        if (station == null)
            return NotFound();

        var today = DateTime.Now.Date;
        var currentEmployeeCount = await _context.WorkSessions
            .Where(ws => ws.TailoringStationId == id && ws.StartTime >= today)
            .Select(ws => ws.EmployeeId)
            .Distinct()
            .CountAsync();

        return Ok(new
        {
            stationId = id,
            stationName = station.Name,
            plannedEmployees = station.PlannedEmployeeCount,
            currentEmployees = currentEmployeeCount,
            plannedQuantity = station.PlannedQuantity,
            currentQuantity = station.ActualQuantity, // ✅ ActualQuantity kullan
            utilizationPercent = station.PlannedEmployeeCount > 0 
                ? (currentEmployeeCount * 100.0 / station.PlannedEmployeeCount) 
                : 0,
            completionPercent = station.PlannedQuantity > 0 
                ? (station.ActualQuantity * 100.0 / station.PlannedQuantity) 
                : 0
        });
    }

    // POST: api/TailoringStations
    [HttpPost]
    public async Task<ActionResult<TailoringStation>> Create([FromBody] TailoringStation station)
    {
        station.CreatedAt = DateTime.Now;
        station.StartDate = DateTime.Now;
        station.IsActive = true;

        // Günlük hedef hesapla: Toplam miktar / İş günü sayısı
        var workDays = (station.EndDate - station.StartDate).Days + 1;
        station.DailyTargetQuantity = workDays > 0 ? station.PlannedQuantity / workDays : station.PlannedQuantity;

        _context.TailoringStations.Add(station);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = station.Id }, station);
    }

    // PUT: api/TailoringStations/{id}
    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateTailoringStationDto dto)
    {
        var station = await _context.TailoringStations.FindAsync(id);
        if (station == null)
            return NotFound();

        // Sadece gönderilen alanları güncelle
        station.Name = dto.Name;
        station.ProductName = dto.ProductName;
        station.PlannedEmployeeCount = dto.PlannedEmployeeCount;
        station.PlannedQuantity = dto.PlannedQuantity;
        station.StartDate = dto.StartDate;
        station.EndDate = dto.EndDate;
        
        // Günlük hedef hesapla
        var workDays = (station.EndDate - station.StartDate).Days + 1;
        station.DailyTargetQuantity = workDays > 0 ? station.PlannedQuantity / workDays : station.PlannedQuantity;

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            if (!await StationExists(id))
                return NotFound();
            throw;
        }

        return NoContent();
    }

    // PUT: api/TailoringStations/{id}/status
    [HttpPut("{id}/status")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] UpdateStatusRequest request)
    {
        try
        {
            var station = await _context.TailoringStations.FindAsync(id);
            if (station == null)
            {
                return NotFound($"Terzilik istasyonu bulunamadı: {id}");
            }

            station.Status = request.Status;

            if (request.Status == "InProgress")
            {
                // Başlat
                station.IsActive = true;
            }
            else if (request.Status == "Completed")
            {
                // Tamamla
                station.IsActive = false;
                station.EndDate = DateTime.Now;
            }

            await _context.SaveChangesAsync();

            return Ok(new { message = "Status güncellendi", stationId = id, newStatus = request.Status });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Status güncellenirken hata oluştu: {StationId}", id);
            return StatusCode(500, new { error = "Status güncellenirken hata oluştu" });
        }
    }

    // DELETE: api/TailoringStations/{id}
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var station = await _context.TailoringStations.FindAsync(id);
        if (station == null)
            return NotFound();

        station.IsActive = false;
        station.Status = "Completed";
        station.EndDate = DateTime.Now;
        await _context.SaveChangesAsync();

        return NoContent();
    }

    private async Task<bool> StationExists(int id)
    {
        return await _context.TailoringStations.AnyAsync(e => e.Id == id);
    }
}

// DTO for updating tailoring station
public class UpdateTailoringStationDto
{
    public string Name { get; set; } = string.Empty;
    public string? ProductName { get; set; }
    public int PlannedEmployeeCount { get; set; }
    public int PlannedQuantity { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}

// UpdateStatusRequest - ProductionOrdersController'da tanımlı




