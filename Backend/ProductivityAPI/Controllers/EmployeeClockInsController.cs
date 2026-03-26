using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class EmployeeClockInsController : ControllerBase
    {
        private readonly ProductivityDbContext _db;
        private readonly ILogger<EmployeeClockInsController> _logger;

        public EmployeeClockInsController(ProductivityDbContext db, ILogger<EmployeeClockInsController> logger)
        {
            _db = db;
            _logger = logger;
        }

        /// <summary>
        /// Aktif ClockIn'leri getir (bugün içeride olanlar)
        /// </summary>
        [HttpGet("active")]
        public async Task<IActionResult> GetActiveClockIns()
        {
            try
            {
                var today = DateTime.UtcNow.Date;
                var activeClockIns = await _db.EmployeeClockIns
                    .Include(ec => ec.Employee)
                    .Where(ec => ec.ClockOutTime == null && ec.ClockInTime >= today)
                    .ToListAsync();

                return Ok(activeClockIns);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Aktif ClockIn'ler alınamadı");
                return StatusCode(500, new { error = "Aktif ClockIn'ler alınamadı" });
            }
        }

        /// <summary>
        /// Tüm ClockIn'leri getir
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetAllClockIns()
        {
            try
            {
                var clockIns = await _db.EmployeeClockIns
                    .Include(ec => ec.Employee)
                    .OrderByDescending(ec => ec.ClockInTime)
                    .ToListAsync();

                return Ok(clockIns);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ClockIn'ler alınamadı");
                return StatusCode(500, new { error = "ClockIn'ler alınamadı" });
            }
        }

        /// <summary>
        /// Çalışan mesaiye geldi (Clock In)
        /// </summary>
        [HttpPost("clock-in")]
        public async Task<IActionResult> ClockIn([FromBody] ClockInRequest request)
        {
            try
            {
                var employee = await _db.Employees
                    .FirstOrDefaultAsync(e => e.CardNumber == request.CardNumber && e.Password == request.Password && e.IsActive);
                if (employee == null)
                    return NotFound(new { error = "Sicil numarası veya şifre hatalı" });

                // Bugün zaten Clock In yapmış mı kontrol et
                var today = DateTime.UtcNow.Date;
                var existingClockIn = await _db.EmployeeClockIns
                    .Where(ec => ec.EmployeeId == employee.Id && 
                                 ec.ClockInTime >= today && 
                                 ec.ClockOutTime == null)
                    .FirstOrDefaultAsync();

                if (existingClockIn != null)
                {
                    return Ok(new { message = "Zaten mesaidesiniz", clockIn = existingClockIn });
                }

                // Yeni ClockIn kaydı oluştur
                var clockIn = new EmployeeClockIn
                {
                    EmployeeId = employee.Id,
                    ClockInTime = DateTime.UtcNow,
                    CreatedAt = DateTime.UtcNow
                };

                _db.EmployeeClockIns.Add(clockIn);
                await _db.SaveChangesAsync();

                _logger.LogInformation($"✅ {employee.Name} mesaiye geldi - ClockIn #{clockIn.Id}");

                return Ok(new { message = "Mesaiye giriş kaydedildi", clockIn });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ClockIn kaydedilemedi");
                return StatusCode(500, new { error = "ClockIn kaydedilemedi" });
            }
        }

        /// <summary>
        /// Çalışan mesaiden çıktı (Clock Out)
        /// </summary>
        [HttpPost("clock-out")]
        public async Task<IActionResult> ClockOut([FromBody] ClockOutRequest request)
        {
            try
            {
                var today = DateTime.UtcNow.Date;
                var clockIn = await _db.EmployeeClockIns
                    .Include(ec => ec.Employee)
                    .Where(ec => ec.EmployeeId == request.EmployeeId && 
                                 ec.ClockInTime >= today && 
                                 ec.ClockOutTime == null)
                    .FirstOrDefaultAsync();

                if (clockIn == null)
                    return NotFound(new { error = "Aktif ClockIn bulunamadı" });

                clockIn.ClockOutTime = DateTime.UtcNow;
                _db.EmployeeClockIns.Update(clockIn);
                await _db.SaveChangesAsync();

                _logger.LogInformation($"✅ {clockIn.Employee.Name} mesaiden çıktı - ClockIn #{clockIn.Id}");

                return Ok(new { message = "Mesaiden çıkış kaydedildi", clockIn });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ClockOut kaydedilemedi");
                return StatusCode(500, new { error = "ClockOut kaydedilemedi" });
            }
        }
    }

    public class ClockInRequest
    {
        public string ?CardNumber { get; set; }
        public string ?Password { get; set; }
    }

    public class ClockOutRequest
    {
        public int EmployeeId { get; set; }
    }
}

