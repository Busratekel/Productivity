using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;
using ProductivityAPI.Services;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ShiftsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly ShiftRevisionService _shiftRevisionService;

        public ShiftsController(ProductivityDbContext context, ShiftRevisionService shiftRevisionService)
        {
            _context = context;
            _shiftRevisionService = shiftRevisionService;
        }

        // GET: api/shifts
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Shift>>> GetShifts()
        {
            // Yönetim ekranında tüm vardiyalar görünmeli
            return await _context.Shifts
                .OrderBy(s => s.StartTime)
                .ThenBy(s => s.Name)
                .ToListAsync();
        }

        // GET: api/shifts/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Shift>> GetShift(int id)
        {
            var shift = await _context.Shifts.FindAsync(id);

            if (shift == null)
            {
                return NotFound();
            }

            return shift;
        }

        // POST: api/shifts
        [HttpPost]
        public async Task<ActionResult<Shift>> PostShift(CreateShiftRequest request)
        {
            // Tarih kontrolü - başlangıç tarihi bitiş tarihinden önce olmalı
            if (request.StartDate > request.EndDate)
            {
                return BadRequest("Başlangıç tarihi bitiş tarihinden önce olmalıdır.");
            }
            // Eğer başlangıç ve bitiş tarihi aynıysa saat kontrolü uygula, farklıysa gece vardiyasına izin ver
            if (request.StartDate == request.EndDate)
            {
                if (request.StartTime >= request.EndTime)
                {
                    return BadRequest("Başlangıç saati bitiş saatinden önce olmalıdır.");
                }
            }

            var shift = new Shift
            {
                Name = request.Name,
                StartTime = request.StartTime,
                EndTime = request.EndTime,
                Description = request.Description,
                StartDate = request.StartDate,
                EndDate = request.EndDate,
                IsActive = true,
                IsDefault = request.IsDefault
            };

            if (request.IsDefault)
            {
                await ClearOtherDefaultShiftsAsync(excludeShiftId: null);
            }

            _context.Shifts.Add(shift);
            await _context.SaveChangesAsync();
            await _shiftRevisionService.SnapshotAfterDefinitionChangeAsync(shift.Id, shift.StartDate);

            return CreatedAtAction("GetShift", new { id = shift.Id }, shift);
        }

        // PUT: api/shifts/5
        [HttpPut("{id}")]
        public async Task<IActionResult> PutShift(int id, UpdateShiftRequest request)
        {
            var shift = await _context.Shifts.FindAsync(id);
            if (shift == null)
            {
                return NotFound();
            }

            // Tarih kontrolü (her iki alan da gönderildiyse)
            if (request.StartDate.HasValue && request.EndDate.HasValue)
            {
                if (request.StartDate.Value > request.EndDate.Value)
                {
                    return BadRequest("Başlangıç tarihi bitiş tarihinden önce olmalıdır.");
                }
                // Sadece aynı gün için saat kontrolü uygula
                if (request.StartDate.Value == request.EndDate.Value && request.StartTime.HasValue && request.EndTime.HasValue)
                {
                    if (request.StartTime.Value >= request.EndTime.Value)
                    {
                        return BadRequest("Başlangıç saati bitiş saatinden önce olmalıdır.");
                    }
                }
            }

            // Alanları sadece gönderildiyse güncelle
            if (!string.IsNullOrWhiteSpace(request.Name))
            {
                shift.Name = request.Name;
            }
            if (request.StartTime.HasValue)
            {
                shift.StartTime = request.StartTime.Value;
            }
            if (request.EndTime.HasValue)
            {
                shift.EndTime = request.EndTime.Value;
            }
            if (request.Description != null)
            {
                shift.Description = request.Description;
            }
            if (request.StartDate.HasValue)
            {
                shift.StartDate = request.StartDate.Value;
            }
            if (request.EndDate.HasValue)
            {
                shift.EndDate = request.EndDate.Value;
            }

            // Aktiflik değişikliği: true yapılırsa diğerlerini pasif yap
            if (request.IsActive.HasValue)
            {
                var newActive = request.IsActive.Value;
                if (newActive && !shift.IsActive)
                {
                    // Diğer aktifleri pasife çek
                    var others = await _context.Shifts.Where(s => s.IsActive && s.Id != id).ToListAsync();
                    foreach (var o in others) o.IsActive = false;
                    shift.IsActive = true;
                }
                else if (!newActive && shift.IsActive)
                {
                    shift.IsActive = false;
                }
            }

            if (request.IsDefault.HasValue)
            {
                if (request.IsDefault.Value)
                {
                    await ClearOtherDefaultShiftsAsync(id);
                    shift.IsDefault = true;
                }
                else
                {
                    shift.IsDefault = false;
                }
            }

            _context.Entry(shift).State = EntityState.Modified;

            try
            {
                await _context.SaveChangesAsync();
                await _shiftRevisionService.SnapshotAfterDefinitionChangeAsync(id);
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!ShiftExists(id))
                {
                    return NotFound();
                }
                else
                {
                    throw;
                }
            }

            return NoContent();
        }

        // DELETE: api/shifts/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteShift(int id)
        {
            var shift = await _context.Shifts.FindAsync(id);
            if (shift == null)
            {
                return NotFound();
            }

            // Hard delete: Veritabanından tamamen sil (CASCADE ile atamaları da siler)
            _context.Shifts.Remove(shift);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        private async Task ClearOtherDefaultShiftsAsync(int? excludeShiftId)
        {
            var others = await _context.Shifts
                .Where(s => s.IsDefault && (!excludeShiftId.HasValue || s.Id != excludeShiftId.Value))
                .ToListAsync();
            foreach (var other in others)
            {
                other.IsDefault = false;
            }
        }

        private bool ShiftExists(int id)
        {
            return _context.Shifts.Any(e => e.Id == id);
        }
    }

    public class CreateShiftRequest
    {
        public string Name { get; set; } = string.Empty;
        public TimeOnly StartTime { get; set; }
        public TimeOnly EndTime { get; set; }
        public string? Description { get; set; }
        public DateTime StartDate { get; set; } // Vardiya başlangıç tarihi
        public DateTime EndDate { get; set; }   // Vardiya bitiş tarihi
        public bool IsActive { get; set; } = true;
        public bool IsDefault { get; set; }
    }

    public class UpdateShiftRequest
    {
        public string? Name { get; set; }
        public TimeOnly? StartTime { get; set; }
        public TimeOnly? EndTime { get; set; }
        public string? Description { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public bool? IsActive { get; set; }
        public bool? IsDefault { get; set; }
    }
}
