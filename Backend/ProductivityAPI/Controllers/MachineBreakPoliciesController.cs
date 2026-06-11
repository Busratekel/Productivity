using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MachineBreakPoliciesController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

        public MachineBreakPoliciesController(ProductivityDbContext context)
        {
            _context = context;
        }

        // GET: api/machinebreakpolicies/machine/5
        [HttpGet("machine/{machineId}")]
        public async Task<ActionResult<IEnumerable<MachineBreakPolicyDto>>> GetMachinePolicies(int machineId)
        {
            var policies = await _context.MachineBreakPolicies
                .AsNoTracking()
                .Where(mbp => mbp.MachineId == machineId)
                .Include(mbp => mbp.ShiftBreak)
                    .ThenInclude(sb => sb.Shift)
                .OrderBy(mbp => mbp.ShiftBreak.Shift.Name)
                .ThenBy(mbp => mbp.ShiftBreak.StartTime)
                .Select(mbp => new MachineBreakPolicyDto
                {
                    Id = mbp.Id,
                    MachineId = mbp.MachineId,
                    ShiftBreakId = mbp.ShiftBreakId,
                    ShiftName = mbp.ShiftBreak.Shift.Name,
                    ShiftBreakName = mbp.ShiftBreak.Name,
                    StartTime = mbp.ShiftBreak.StartTime,
                    EndTime = mbp.ShiftBreak.EndTime,
                    IncludeInDenominator = mbp.IncludeInDenominator,
                    IsActive = mbp.IsActive,
                    CreatedAt = mbp.CreatedAt
                })
                .ToListAsync();

            return Ok(policies);
        }

        // POST: api/machinebreakpolicies/machine/5/bulk
        [HttpPost("machine/{machineId}/bulk")]
        public async Task<ActionResult<IEnumerable<MachineBreakPolicyDto>>> SaveMachinePolicies(
            int machineId,
            [FromBody] List<UpsertMachineBreakPolicyRequest> requests)
        {
            var requestList = requests ?? new List<UpsertMachineBreakPolicyRequest>();
            var shiftBreakIds = requestList.Select(r => r.ShiftBreakId).Distinct().ToList();

            var shiftBreaks = await _context.ShiftBreaks
                .AsNoTracking()
                .Where(sb => shiftBreakIds.Contains(sb.Id))
                .Include(sb => sb.Shift)
                .ToDictionaryAsync(sb => sb.Id);

            foreach (var request in requestList)
            {
                if (!shiftBreaks.TryGetValue(request.ShiftBreakId, out var shiftBreak))
                {
                    return NotFound($"Mola bulunamadı: {request.ShiftBreakId}");
                }

                if (!shiftBreak.IsActive)
                {
                    return BadRequest($"Pasif mola için politika kaydedilemez: {shiftBreak.Name}");
                }

                var existing = await _context.MachineBreakPolicies
                    .FirstOrDefaultAsync(mbp => mbp.MachineId == machineId && mbp.ShiftBreakId == request.ShiftBreakId);

                if (existing == null)
                {
                    _context.MachineBreakPolicies.Add(new MachineBreakPolicy
                    {
                        MachineId = machineId,
                        ShiftBreakId = request.ShiftBreakId,
                        IncludeInDenominator = request.IncludeInDenominator,
                        IsActive = request.IsActive,
                        CreatedAt = DateTime.Now
                    });
                }
                else
                {
                    existing.IncludeInDenominator = request.IncludeInDenominator;
                    existing.IsActive = request.IsActive;
                }
            }

            await _context.SaveChangesAsync();

            return await GetMachinePolicies(machineId);
        }
    }

    public class MachineBreakPolicyDto
    {
        public int Id { get; set; }
        public int MachineId { get; set; }
        public int ShiftBreakId { get; set; }
        public string ShiftName { get; set; } = string.Empty;
        public string ShiftBreakName { get; set; } = string.Empty;
        public TimeOnly StartTime { get; set; }
        public TimeOnly EndTime { get; set; }
        // true = Mola dahil çalışma; false = Mola dahil değil (kullanılabilir süreden düşülür)
        public bool IncludeInDenominator { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class UpsertMachineBreakPolicyRequest
    {
        public int ShiftBreakId { get; set; }
        // true = Mola dahil çalışma; false = Mola dahil değil
        public bool IncludeInDenominator { get; set; } = true;
        public bool IsActive { get; set; } = true;
    }
}