using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MachineShiftAssignmentsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

        public MachineShiftAssignmentsController(ProductivityDbContext context)
        {
            _context = context;
        }

        // GET: api/machineshiftassignments/machine/5
        [HttpGet("machine/{machineId}")]
        public async Task<ActionResult<IEnumerable<MachineShiftAssignmentDto>>> GetMachineAssignments(int machineId)
        {
            var assignments = await _context.MachineShiftAssignments
                .AsNoTracking()
                .Where(msa => msa.MachineId == machineId)
                .Include(msa => msa.Shift)
                .OrderByDescending(msa => msa.IsActive)
                .ThenByDescending(msa => msa.StartDate)
                .Select(msa => new MachineShiftAssignmentDto
                {
                    Id = msa.Id,
                    MachineId = msa.MachineId,
                    ShiftId = msa.ShiftId,
                    ShiftName = msa.Shift.Name,
                    StartDate = msa.StartDate,
                    EndDate = msa.EndDate,
                    IsActive = msa.IsActive,
                    CreatedAt = msa.CreatedAt
                })
                .ToListAsync();

            return Ok(assignments);
        }

        // POST: api/machineshiftassignments/machine/5/replace-current
        [HttpPost("machine/{machineId}/replace-current")]
        public async Task<ActionResult<IEnumerable<MachineShiftAssignmentDto>>> ReplaceCurrentAssignment(
            int machineId,
            [FromBody] CreateMachineShiftAssignmentRequest request)
        {
            var shift = await _context.Shifts.FirstOrDefaultAsync(s => s.Id == request.ShiftId);
            if (shift == null)
            {
                return NotFound("Vardiya bulunamadı.");
            }

            if (request.StartDate.Date > request.EndDate.Date)
            {
                return BadRequest("Başlangıç tarihi bitiş tarihinden önce olmalıdır.");
            }

            var activeAssignments = await _context.MachineShiftAssignments
                .Where(msa => msa.MachineId == machineId && msa.IsActive)
                .ToListAsync();

            foreach (var assignment in activeAssignments)
            {
                assignment.IsActive = false;
            }

            _context.MachineShiftAssignments.Add(new MachineShiftAssignment
            {
                MachineId = machineId,
                ShiftId = request.ShiftId,
                StartDate = request.StartDate.Date,
                EndDate = request.EndDate.Date,
                IsActive = request.IsActive,
                CreatedAt = DateTime.Now
            });

            await _context.SaveChangesAsync();

            return await GetMachineAssignments(machineId);
        }
    }

    public class MachineShiftAssignmentDto
    {
        public int Id { get; set; }
        public int MachineId { get; set; }
        public int ShiftId { get; set; }
        public string ShiftName { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class CreateMachineShiftAssignmentRequest
    {
        public int ShiftId { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public bool IsActive { get; set; } = true;
    }
}