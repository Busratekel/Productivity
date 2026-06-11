using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;
using ProductivityAPI.Services;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ShiftBreaksController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly ShiftRevisionService _shiftRevisionService;

        public ShiftBreaksController(ProductivityDbContext context, ShiftRevisionService shiftRevisionService)
        {
            _context = context;
            _shiftRevisionService = shiftRevisionService;
        }

        // GET: api/ShiftBreaks/shift/5
        [HttpGet("shift/{shiftId}")]
        public async Task<ActionResult<IEnumerable<ShiftBreakDto>>> GetShiftBreaks(int shiftId)
        {
            var breaks = await _context.ShiftBreaks
                .Where(sb => sb.ShiftId == shiftId && sb.IsActive)
                .OrderBy(sb => sb.StartTime)
                .Select(sb => new ShiftBreakDto
                {
                    Id = sb.Id,
                    ShiftId = sb.ShiftId,
                    Name = sb.Name,
                    StartTime = sb.StartTime,
                    EndTime = sb.EndTime,
                    IsActive = sb.IsActive
                })
                .ToListAsync();

            return Ok(breaks);
        }

        // GET: api/ShiftBreaks/5
        [HttpGet("{id}")]
        public async Task<ActionResult<ShiftBreakDto>> GetShiftBreak(int id)
        {
            var shiftBreak = await _context.ShiftBreaks.FindAsync(id);

            if (shiftBreak == null)
            {
                return NotFound();
            }

            return Ok(new ShiftBreakDto
            {
                Id = shiftBreak.Id,
                ShiftId = shiftBreak.ShiftId,
                Name = shiftBreak.Name,
                StartTime = shiftBreak.StartTime,
                EndTime = shiftBreak.EndTime,
                IsActive = shiftBreak.IsActive
            });
        }

        // POST: api/ShiftBreaks
        [HttpPost]
        public async Task<ActionResult<ShiftBreakDto>> CreateShiftBreak(CreateShiftBreakRequest request)
        {
            // Vardiyanın var olup olmadığını kontrol et
            var shift = await _context.Shifts.FindAsync(request.ShiftId);
            if (shift == null)
            {
                return NotFound("Vardiya bulunamadı.");
            }

            // Mola saatlerinin geçerli olup olmadığını kontrol et
            if (request.StartTime >= request.EndTime)
            {
                return BadRequest("Mola başlangıç saati bitiş saatinden önce olmalıdır.");
            }

            // Vardiya saatleri içinde olup olmadığını kontrol et
            var shiftStart = shift.StartTime;
            var shiftEnd = shift.EndTime;
            var shiftDuration = shiftEnd > shiftStart 
                ? (shiftEnd.ToTimeSpan() - shiftStart.ToTimeSpan()).TotalHours
                : (shiftEnd.ToTimeSpan() + TimeSpan.FromHours(24) - shiftStart.ToTimeSpan()).TotalHours;

            // Mola vardiya saatleri içinde mi kontrol et
            bool isWithinShift = false;
            if (shiftEnd > shiftStart)
            {
                // Normal vardiya (aynı gün içinde)
                isWithinShift = request.StartTime >= shiftStart && request.EndTime <= shiftEnd;
            }
            else
            {
                // Gece vardiyası (gece yarısını geçiyor)
                isWithinShift = (request.StartTime >= shiftStart && request.StartTime <= TimeOnly.MaxValue) ||
                               (request.StartTime >= TimeOnly.MinValue && request.EndTime <= shiftEnd);
            }

            if (!isWithinShift)
            {
                return BadRequest("Mola saatleri vardiya saatleri içinde olmalıdır.");
            }

            var shiftBreak = new ShiftBreak
            {
                ShiftId = request.ShiftId,
                Name = request.Name,
                StartTime = request.StartTime,
                EndTime = request.EndTime,
                IsActive = true
            };

            _context.ShiftBreaks.Add(shiftBreak);
            await _context.SaveChangesAsync();
            await _shiftRevisionService.SnapshotAfterDefinitionChangeAsync(request.ShiftId);

            return CreatedAtAction("GetShiftBreak", new { id = shiftBreak.Id }, new ShiftBreakDto
            {
                Id = shiftBreak.Id,
                ShiftId = shiftBreak.ShiftId,
                Name = shiftBreak.Name,
                StartTime = shiftBreak.StartTime,
                EndTime = shiftBreak.EndTime,
                IsActive = shiftBreak.IsActive
            });
        }

        // PUT: api/ShiftBreaks/5
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateShiftBreak(int id, UpdateShiftBreakRequest request)
        {
            var shiftBreak = await _context.ShiftBreaks.FindAsync(id);
            if (shiftBreak == null)
            {
                return NotFound();
            }

            // Vardiyayı kontrol et
            var shift = await _context.Shifts.FindAsync(shiftBreak.ShiftId);
            if (shift == null)
            {
                return NotFound("Vardiya bulunamadı.");
            }

            // Mola saatlerinin geçerli olup olmadığını kontrol et
            var startTime = request.StartTime ?? shiftBreak.StartTime;
            var endTime = request.EndTime ?? shiftBreak.EndTime;

            if (startTime >= endTime)
            {
                return BadRequest("Mola başlangıç saati bitiş saatinden önce olmalıdır.");
            }

            // Vardiya saatleri içinde olup olmadığını kontrol et
            var shiftStart = shift.StartTime;
            var shiftEnd = shift.EndTime;

            bool isWithinShift = false;
            if (shiftEnd > shiftStart)
            {
                isWithinShift = startTime >= shiftStart && endTime <= shiftEnd;
            }
            else
            {
                isWithinShift = (startTime >= shiftStart && startTime <= TimeOnly.MaxValue) ||
                               (startTime >= TimeOnly.MinValue && endTime <= shiftEnd);
            }

            if (!isWithinShift)
            {
                return BadRequest("Mola saatleri vardiya saatleri içinde olmalıdır.");
            }

            if (request.Name != null)
            {
                shiftBreak.Name = request.Name;
            }
            if (request.StartTime.HasValue)
            {
                shiftBreak.StartTime = request.StartTime.Value;
            }
            if (request.EndTime.HasValue)
            {
                shiftBreak.EndTime = request.EndTime.Value;
            }
            if (request.IsActive.HasValue)
            {
                shiftBreak.IsActive = request.IsActive.Value;
            }

            await _context.SaveChangesAsync();
            await _shiftRevisionService.SnapshotAfterDefinitionChangeAsync(shiftBreak.ShiftId);

            return NoContent();
        }

        // DELETE: api/ShiftBreaks/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteShiftBreak(int id)
        {
            var shiftBreak = await _context.ShiftBreaks.FindAsync(id);
            if (shiftBreak == null)
            {
                return NotFound();
            }

            var shiftId = shiftBreak.ShiftId;
            _context.ShiftBreaks.Remove(shiftBreak);
            await _context.SaveChangesAsync();
            await _shiftRevisionService.SnapshotAfterDefinitionChangeAsync(shiftId);

            return NoContent();
        }
    }

    public class ShiftBreakDto
    {
        public int Id { get; set; }
        public int ShiftId { get; set; }
        public string Name { get; set; } = string.Empty;
        public TimeOnly StartTime { get; set; }
        public TimeOnly EndTime { get; set; }
        public bool IsActive { get; set; }
    }

    public class CreateShiftBreakRequest
    {
        public int ShiftId { get; set; }
        public string Name { get; set; } = string.Empty;
        public TimeOnly StartTime { get; set; }
        public TimeOnly EndTime { get; set; }
    }

    public class UpdateShiftBreakRequest
    {
        public string? Name { get; set; }
        public TimeOnly? StartTime { get; set; }
        public TimeOnly? EndTime { get; set; }
        public bool? IsActive { get; set; }
    }
}

