using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ProductionOrdersController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly ILogger<ProductionOrdersController> _logger;

        public ProductionOrdersController(ProductivityDbContext context, ILogger<ProductionOrdersController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // GET: api/productionorders
        [HttpGet]
        public async Task<ActionResult<IEnumerable<ProductionOrderDto>>> GetProductionOrders(
            [FromQuery] string? status = null,
            [FromQuery] int? machineId = null,
            [FromQuery] DateTime? startDate = null,
            [FromQuery] DateTime? endDate = null)
        {
            var query = _context.ProductionOrders
                .Include(po => po.Machine)
                .Include(po => po.WorkSessions)
                .AsQueryable();

            if (!string.IsNullOrEmpty(status))
            {
                query = query.Where(po => po.Status == status);
            }

            if (machineId.HasValue)
            {
                query = query.Where(po => po.MachineId == machineId.Value);
            }

            // Tarih filtresi: Rapor aralığı ile kesişen emirleri al (StartDate <= endDate && EndDate >= startDate)
            if (startDate.HasValue && endDate.HasValue)
            {
                query = query.Where(po => po.StartDate <= endDate.Value && po.EndDate >= startDate.Value);
            }
            else if (startDate.HasValue)
            {
                query = query.Where(po => po.EndDate >= startDate.Value);
            }
            else if (endDate.HasValue)
            {
                query = query.Where(po => po.StartDate <= endDate.Value);
            }

            var today = DateTime.Today;

            // YENİ: Eğer tarih filtresi yoksa, sadece tarih geçmemiş veya tamamlanmış emirleri göster
            if (!startDate.HasValue && !endDate.HasValue)
            {
                query = query.Where(po => po.Status == "Completed" || po.EndDate >= today);
            }

            var orders = await query.OrderByDescending(po => po.CreatedAt).ToListAsync();

            return Ok(orders.Select(po =>
            {
                var currentEmployees = po.WorkSessions
                    .Where(ws => ws.ProductionOrderId == po.Id && ws.StartTime.Date >= today)
                    .Select(ws => ws.EmployeeId)
                    .Distinct()
                    .Count();

                return new ProductionOrderDto
                {
                    Id = po.Id,
                    OrderCode = po.OrderCode,
                    ProductName = po.ProductName,
                    MachineId = po.MachineId,
                    MachineName = po.Machine?.Name ?? "",
                    PlannedQuantity = po.PlannedQuantity,
                    PlannedEmployeeCount = po.PlannedEmployeeCount,
                    ActualQuantity = po.ActualQuantity,
                    DailyTargetQuantity = po.DailyTargetQuantity, // ✅ EKLENDI
                    StartDate = po.StartDate,
                    EndDate = po.EndDate,
                    ActualStartDate = po.ActualStartDate,
                    ActualEndDate = po.ActualEndDate,
                    Status = po.Status,
                    Notes = po.Notes,
                    CreatedBy = po.CreatedBy,
                    CreatedAt = po.CreatedAt,
                    UpdatedAt = po.UpdatedAt,
                    Progress = po.PlannedQuantity > 0 ? (double)po.ActualQuantity / po.PlannedQuantity * 100 : 0,
                    WorkSessionCount = po.WorkSessions.Count,
                    CurrentEmployees = currentEmployees
                };
            }));
        }

        // PUT: api/productionorders/{id}/status
        [HttpPut("{id}/status")]
        public async Task<IActionResult> UpdateOrderStatus(int id, [FromBody] UpdateStatusRequest request)
        {
            try
            {
                var order = await _context.ProductionOrders.FindAsync(id);
                if (order == null)
                {
                    return NotFound($"Üretim emri bulunamadı: {id}");
                }

                order.Status = request.Status;
                order.UpdatedAt = DateTime.Now;

                if (request.Status == "InProgress" && order.ActualStartDate == null)
                {
                    order.ActualStartDate = DateTime.Now;
                }
                else if (request.Status == "Completed" && order.ActualEndDate == null)
                {
                    order.ActualEndDate = DateTime.Now;
                }

                await _context.SaveChangesAsync();

                return Ok(new { message = "Status güncellendi", orderId = id, newStatus = request.Status });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Status güncellenirken hata oluştu: {OrderId}", id);
                return StatusCode(500, new { error = "Status güncellenirken hata oluştu" });
            }
        }

        // GET: api/productionorders/5
        [HttpGet("{id}")]
        public async Task<ActionResult<ProductionOrderDetailDto>> GetProductionOrder(int id)
        {
            var order = await _context.ProductionOrders
                .Include(po => po.Machine)
                .Include(po => po.WorkSessions)
                    .ThenInclude(ws => ws.Employee)
                .FirstOrDefaultAsync(po => po.Id == id);

            if (order == null)
            {
                return NotFound();
            }

            var totalWorkHours = 0.0;
            foreach (var session in order.WorkSessions)
            {
                if (session.EndTime.HasValue)
                {
                    totalWorkHours += (session.EndTime.Value - session.StartTime).TotalHours;
                }
                else if (session.IsActive)
                {
                    totalWorkHours += (DateTime.UtcNow - session.StartTime).TotalHours;
                }
            }

            var plannedDuration = (order.EndDate - order.StartDate).TotalHours;
            var actualDuration = order.ActualEndDate.HasValue && order.ActualStartDate.HasValue
                ? (order.ActualEndDate.Value - order.ActualStartDate.Value).TotalHours
                : order.ActualStartDate.HasValue
                    ? (DateTime.UtcNow - order.ActualStartDate.Value).TotalHours
                    : 0;

            var today = DateTime.Today;
            var currentEmployees = order.WorkSessions
                .Where(ws => ws.ProductionOrderId == order.Id && ws.StartTime.Date >= today)
                .Select(ws => ws.EmployeeId)
                .Distinct()
                .Count();

            return Ok(new ProductionOrderDetailDto
            {
                Id = order.Id,
                OrderCode = order.OrderCode,
                ProductName = order.ProductName,
                MachineId = order.MachineId,
                MachineName = order.Machine?.Name ?? "",
                PlannedQuantity = order.PlannedQuantity,
                PlannedEmployeeCount = order.PlannedEmployeeCount,
                ActualQuantity = order.ActualQuantity,
                DailyTargetQuantity = order.DailyTargetQuantity, // ✅ EKLENDI
                StartDate = order.StartDate,
                EndDate = order.EndDate,
                ActualStartDate = order.ActualStartDate,
                ActualEndDate = order.ActualEndDate,
                Status = order.Status,
                Notes = order.Notes,
                CreatedBy = order.CreatedBy,
                CreatedAt = order.CreatedAt,
                UpdatedAt = order.UpdatedAt,
                Progress = order.PlannedQuantity > 0 ? (double)order.ActualQuantity / order.PlannedQuantity * 100 : 0,
                CurrentEmployees = currentEmployees,
                PlannedDurationHours = plannedDuration,
                ActualDurationHours = actualDuration,
                TotalWorkHours = totalWorkHours,
                WorkSessions = order.WorkSessions.Select(ws => new WorkSessionSummaryDto
                {
                    Id = ws.Id,
                    EmployeeName = ws.Employee?.Name ?? "",
                    StartTime = ws.StartTime,
                    EndTime = ws.EndTime,
                    ProductionCount = ws.ProductionCount ?? 0
                }).ToList()
            });
        }

        // POST: api/productionorders
        [HttpPost]
        public async Task<ActionResult<ProductionOrder>> CreateProductionOrder(CreateProductionOrderDto dto)
        {
            // OrderCode benzersizliğini kontrol et
            if (await _context.ProductionOrders.AnyAsync(po => po.OrderCode == dto.OrderCode))
            {
                return BadRequest(new { error = "Bu emir kodu zaten kullanılıyor." });
            }

            // Makine var mı kontrol et
            var machine = await _context.Machines.FindAsync(dto.MachineId);
            if (machine == null)
            {
                return BadRequest(new { error = "Makine bulunamadı." });
            }

            var order = new ProductionOrder
            {
                OrderCode = dto.OrderCode,
                ProductName = dto.ProductName,
                MachineId = dto.MachineId,
                PlannedQuantity = dto.PlannedQuantity,
                PlannedEmployeeCount = dto.PlannedEmployeeCount,
                StartDate = dto.StartDate,
                EndDate = dto.EndDate,
                Status = "Planned",
                Notes = dto.Notes,
                CreatedBy = dto.CreatedBy ?? "Admin",
                CreatedAt = DateTime.UtcNow
            };

            // DailyTargetQuantity hesapla
            var totalDays = (dto.EndDate - dto.StartDate).TotalDays + 1;
            order.DailyTargetQuantity = (int)Math.Round(dto.PlannedQuantity / totalDays);

            _context.ProductionOrders.Add(order);
            await _context.SaveChangesAsync();

            _logger.LogInformation($"Üretim emri oluşturuldu: {order.OrderCode}");

            return CreatedAtAction(nameof(GetProductionOrder), new { id = order.Id }, order);
        }

        // PUT: api/productionorders/5
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateProductionOrder(int id, UpdateProductionOrderDto dto)
        {
            var order = await _context.ProductionOrders.FindAsync(id);
            if (order == null)
            {
                return NotFound();
            }

            // OrderCode değiştiriliyorsa benzersizliği kontrol et
            if (dto.OrderCode != order.OrderCode && await _context.ProductionOrders.AnyAsync(po => po.OrderCode == dto.OrderCode))
            {
                return BadRequest(new { error = "Bu emir kodu zaten kullanılıyor." });
            }

            order.OrderCode = dto.OrderCode;
            order.ProductName = dto.ProductName;
            order.MachineId = dto.MachineId;
            order.PlannedQuantity = dto.PlannedQuantity;
            order.StartDate = dto.StartDate;
            order.EndDate = dto.EndDate;
            order.Notes = dto.Notes;
            order.UpdatedAt = DateTime.UtcNow;
            
            // DailyTargetQuantity hesapla
            var totalDays = (dto.EndDate - dto.StartDate).TotalDays + 1;
            order.DailyTargetQuantity = (int)Math.Round(dto.PlannedQuantity / totalDays);

            _context.ProductionOrders.Update(order);
            await _context.SaveChangesAsync();

            _logger.LogInformation($"Üretim emri güncellendi: {order.OrderCode}");

            return NoContent();
        }

        // DUPLICATE ENDPOINT KALDIRILDI - UpdateOrderStatus (line 68) kullanılıyor

        // DELETE: api/productionorders/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteProductionOrder(int id)
        {
            var order = await _context.ProductionOrders.FindAsync(id);
            if (order == null)
            {
                return NotFound();
            }

            // Aktif emirleri silmeyi engelle
            if (order.Status == "InProgress")
            {
                return BadRequest(new { error = "Aktif emir silinemez. Önce durumu değiştirin." });
            }

            _context.ProductionOrders.Remove(order);
            await _context.SaveChangesAsync();

            _logger.LogInformation($"Üretim emri silindi: {order.OrderCode}");

            return NoContent();
        }

        // GET: api/productionorders/active/machine/5
        [HttpGet("active/machine/{machineId}")]
        public async Task<ActionResult<ProductionOrderDto?>> GetActiveMachineOrder(int machineId)
        {
            var order = await _context.ProductionOrders
                .Include(po => po.Machine)
                .Include(po => po.WorkSessions)
                .Where(po => po.MachineId == machineId && po.Status == "InProgress")
                .OrderByDescending(po => po.ActualStartDate)
                .FirstOrDefaultAsync();

            if (order == null)
            {
                return Ok(null);
            }

            var today = DateTime.Today;
            var currentEmployees = order.WorkSessions
                .Where(ws => ws.ProductionOrderId == order.Id && ws.StartTime.Date >= today)
                .Select(ws => ws.EmployeeId)
                .Distinct()
                .Count();

            return Ok(new ProductionOrderDto
            {
                Id = order.Id,
                OrderCode = order.OrderCode,
                ProductName = order.ProductName,
                MachineId = order.MachineId,
                MachineName = order.Machine?.Name ?? "",
                PlannedQuantity = order.PlannedQuantity,
                PlannedEmployeeCount = order.PlannedEmployeeCount,
                ActualQuantity = order.ActualQuantity,
                DailyTargetQuantity = order.DailyTargetQuantity, // ✅ EKLENDI
                StartDate = order.StartDate,
                EndDate = order.EndDate,
                ActualStartDate = order.ActualStartDate,
                ActualEndDate = order.ActualEndDate,
                Status = order.Status,
                Notes = order.Notes,
                CreatedBy = order.CreatedBy,
                CreatedAt = order.CreatedAt,
                UpdatedAt = order.UpdatedAt,
                Progress = order.PlannedQuantity > 0 ? (double)order.ActualQuantity / order.PlannedQuantity * 100 : 0,
                CurrentEmployees = currentEmployees,
                WorkSessionCount = order.WorkSessions.Count
            });
        }
    }

    // DTOs
    public class UpdateStatusRequest
    {
        public string Status { get; set; } = string.Empty;
    }

    public class ProductionOrderDto
    {
        public int Id { get; set; }
        public string OrderCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public int MachineId { get; set; }
        public string MachineName { get; set; } = string.Empty;
        public int PlannedQuantity { get; set; }
        public int PlannedEmployeeCount { get; set; }
        public int ActualQuantity { get; set; }
        public int DailyTargetQuantity { get; set; } // ✅ EKLENDI
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public DateTime? ActualStartDate { get; set; }
        public DateTime? ActualEndDate { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public double Progress { get; set; }
        public int WorkSessionCount { get; set; }
        public int CurrentEmployees { get; set; }
    }

    public class ProductionOrderDetailDto : ProductionOrderDto
    {
        public double PlannedDurationHours { get; set; }
        public double ActualDurationHours { get; set; }
        public double TotalWorkHours { get; set; }
        public List<WorkSessionSummaryDto> WorkSessions { get; set; } = new();
    }

    public class WorkSessionSummaryDto
    {
        public int Id { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public DateTime StartTime { get; set; }
        public DateTime? EndTime { get; set; }
        public int ProductionCount { get; set; }
    }

    public class CreateProductionOrderDto
    {
        public string OrderCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public int MachineId { get; set; }
        public int PlannedQuantity { get; set; }
        public int PlannedEmployeeCount { get; set; } = 1;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string? Notes { get; set; }
        public string? CreatedBy { get; set; }
    }

    public class UpdateProductionOrderDto
    {
        public string OrderCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public int MachineId { get; set; }
        public int PlannedQuantity { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string? Notes { get; set; }
    }

    public class UpdateStatusDto
    {
        public string Status { get; set; } = string.Empty;
    }
}

