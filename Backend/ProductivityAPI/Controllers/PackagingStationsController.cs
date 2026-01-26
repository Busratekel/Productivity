using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PackagingStationsController : ControllerBase
{
    private readonly ProductivityDbContext _context;
    private readonly ILogger<PackagingStationsController> _logger;

    public PackagingStationsController(ProductivityDbContext context, ILogger<PackagingStationsController> logger)
    {
        _context = context;
        _logger = logger;
    }

    // GET: api/PackagingStations
    [HttpGet]
    public async Task<ActionResult<IEnumerable<object>>> GetAll(
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null)
    {
        var query = _context.PackagingStations.AsQueryable();
        
        // Tarih filtresi: Rapor aralığı ile kesişen istasyonları al (StartDate <= endDate && EndDate >= startDate)
        if (startDate.HasValue && endDate.HasValue)
        {
            query = query.Where(ps => ps.StartDate <= endDate.Value && ps.EndDate >= startDate.Value);
        }
        else if (startDate.HasValue)
        {
            query = query.Where(ps => ps.EndDate >= startDate.Value);
        }
        else if (endDate.HasValue)
        {
            query = query.Where(ps => ps.StartDate <= endDate.Value);
        }

        var today = DateTime.Now.Date;
        
        // Eğer tarih filtresi yoksa, sadece tarih geçmemiş veya tamamlanmış istasyonları göster
        if (!startDate.HasValue && !endDate.HasValue)
        {
            query = query.Where(ps => ps.EndDate >= today || ps.Status == "Completed");
        }
        
        var stations = await query
            .OrderByDescending(ps => ps.CreatedAt)
            .ToListAsync();

        var result = new List<object>();
        
        foreach (var station in stations)
        {
            // Bugün bu istasyonda çalışan tüm çalışanlar (aktif + tamamlanmış)
            var currentEmployees = await _context.WorkSessions
                .Where(ws => ws.PackagingStationId == station.Id && ws.StartTime >= today)
                .Select(ws => ws.EmployeeId)
                .Distinct()
                .CountAsync();

            // Paketleme türlerine göre dağılım
            var packagingDistribution = await _context.WorkSessions
                .Where(ws => ws.PackagingStationId == station.Id && ws.PackagingType != null)
                .GroupBy(ws => ws.PackagingType)
                .Select(g => new { Type = g.Key, Count = g.Sum(ws => ws.ProductionCount ?? 0) })
                .ToListAsync();

            result.Add(new
            {
                id = station.Id,
                name = station.Name,
                productName = station.ProductName,
                plannedEmployeeCount = station.PlannedEmployeeCount,
                currentEmployees = currentEmployees,
                plannedQuantity = station.PlannedQuantity,
                currentQuantity = station.ActualQuantity, // ✅ ActualQuantity kullan
                packagedQuantity = station.ActualQuantity,
                dailyTargetQuantity = station.DailyTargetQuantity,
                packagingDistribution = packagingDistribution,
                availablePackagingTypes = station.AvailablePackagingTypes,
                status = station.Status,
                isActive = station.IsActive,
                startDate = station.StartDate,
                endDate = station.EndDate, // ✅ EKLENDI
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

    // GET: api/PackagingStations/{id}
    [HttpGet("{id}")]
    public async Task<ActionResult<object>> GetById(int id)
    {
        var station = await _context.PackagingStations.FindAsync(id);
        
        if (station == null)
            return NotFound();

        // Bugün bu istasyonda çalışan tüm çalışanlar (aktif + tamamlanmış)
        var today = DateTime.Now.Date;
        var currentEmployees = await _context.WorkSessions
            .Where(ws => ws.PackagingStationId == id && ws.StartTime >= today)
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
            availablePackagingTypes = station.AvailablePackagingTypes,
            startDate = station.StartDate,
            endDate = station.EndDate,
            createdAt = station.CreatedAt
        });
    }

    // GET: api/PackagingStations/{id}/current-employees
    [HttpGet("{id}/current-employees")]
    public async Task<ActionResult<object>> GetCurrentEmployees(int id)
    {
        var station = await _context.PackagingStations.FindAsync(id);
        if (station == null)
            return NotFound();

        var currentEmployeeCount = await _context.WorkSessions
            .Where(ws => ws.PackagingStationId == id && ws.EndTime == null && ws.IsActive)
            .Select(ws => ws.EmployeeId)
            .Distinct()
            .CountAsync();

        var totalQuantity = await _context.WorkSessions
            .Where(ws => ws.PackagingStationId == id && ws.IsActive)
            .SumAsync(ws => ws.ProductionCount ?? 0);

        var packagingDistribution = await _context.WorkSessions
            .Where(ws => ws.PackagingStationId == id && ws.IsActive && ws.PackagingType != null)
            .GroupBy(ws => ws.PackagingType)
            .Select(g => new { Type = g.Key, Count = g.Sum(ws => ws.ProductionCount ?? 0) })
            .ToListAsync();

        return Ok(new
        {
            stationId = id,
            stationName = station.Name,
            plannedEmployees = station.PlannedEmployeeCount,
            currentEmployees = currentEmployeeCount,
            plannedQuantity = station.PlannedQuantity,
            currentQuantity = totalQuantity,
            packagingDistribution = packagingDistribution,
            utilizationPercent = station.PlannedEmployeeCount > 0 
                ? (currentEmployeeCount * 100.0 / station.PlannedEmployeeCount) 
                : 0,
            completionPercent = station.PlannedQuantity > 0 
                ? (totalQuantity * 100.0 / station.PlannedQuantity) 
                : 0
        });
    }

    // POST: api/PackagingStations
    [HttpPost]
    public async Task<ActionResult<PackagingStation>> Create([FromBody] PackagingStation station)
    {
        station.CreatedAt = DateTime.Now;
        station.StartDate = DateTime.Now;
        station.IsActive = true;
        
        // Günlük hedef hesapla: Toplam miktar / İş günü sayısı
        var workDays = (station.EndDate - station.StartDate).Days + 1;
        station.DailyTargetQuantity = workDays > 0 ? station.PlannedQuantity / workDays : station.PlannedQuantity;

        _context.PackagingStations.Add(station);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = station.Id }, station);
    }

    // PUT: api/PackagingStations/{id}
    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdatePackagingStationDto dto)
    {
        var station = await _context.PackagingStations.FindAsync(id);
        if (station == null)
            return NotFound();

        // Sadece gönderilen alanları güncelle
        station.Name = dto.Name ?? string.Empty;
        station.ProductName = dto.ProductName ?? string.Empty;
        station.PlannedEmployeeCount = dto.PlannedEmployeeCount;
        station.PlannedQuantity = dto.PlannedQuantity;
        station.AvailablePackagingTypes = dto.AvailablePackagingTypes ?? string.Empty;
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

    // PUT: api/PackagingStations/{id}/status
    [HttpPut("{id}/status")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] UpdateStatusRequest request)
    {
        try
        {
            var station = await _context.PackagingStations.FindAsync(id);
            if (station == null)
            {
                return NotFound($"Paketleme istasyonu bulunamadı: {id}");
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

    // DELETE: api/PackagingStations/{id}
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var station = await _context.PackagingStations.FindAsync(id);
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
        return await _context.PackagingStations.AnyAsync(e => e.Id == id);
    }
}

// DTO for updating packaging station
public class UpdatePackagingStationDto
{
    public string Name { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int PlannedEmployeeCount { get; set; }
    public int PlannedQuantity { get; set; }
    public string? AvailablePackagingTypes { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}

// UpdateStatusRequest - ProductionOrdersController'da tanımlı

