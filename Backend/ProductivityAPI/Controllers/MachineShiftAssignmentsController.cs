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
            return await SaveBulkAssignments(machineId, new BulkMachineShiftAssignmentRequest
            {
                StartDate = request.StartDate,
                EndDate = request.EndDate,
                ShiftIds = new List<int> { request.ShiftId },
                IsActive = request.IsActive
            });
        }

        // POST: api/machineshiftassignments/machine/5/bulk
        [HttpPost("machine/{machineId}/bulk")]
        public async Task<ActionResult<IEnumerable<MachineShiftAssignmentDto>>> SaveBulkAssignments(
            int machineId,
            [FromBody] BulkMachineShiftAssignmentRequest request)
        {
            var shiftIds = (request.ShiftIds ?? new List<int>()).Distinct().ToList();
            if (shiftIds.Count == 0)
            {
                return BadRequest("En az bir vardiya seçilmelidir.");
            }

            if (request.StartDate.Date > request.EndDate.Date)
            {
                return BadRequest("Başlangıç tarihi bitiş tarihinden önce olmalıdır.");
            }

            var shifts = await _context.Shifts
                .Where(s => shiftIds.Contains(s.Id))
                .ToListAsync();

            if (shifts.Count != shiftIds.Count)
            {
                return NotFound("Seçilen vardiyalardan biri bulunamadı.");
            }

            var overlappingAssignments = await _context.MachineShiftAssignments
                .Where(msa => msa.MachineId == machineId && msa.IsActive &&
                              msa.StartDate <= request.EndDate.Date &&
                              msa.EndDate >= request.StartDate.Date)
                .ToListAsync();

            foreach (var assignment in overlappingAssignments)
            {
                assignment.IsActive = false;
            }

            foreach (var shiftId in shiftIds)
            {
                _context.MachineShiftAssignments.Add(new MachineShiftAssignment
                {
                    MachineId = machineId,
                    ShiftId = shiftId,
                    StartDate = request.StartDate.Date,
                    EndDate = request.EndDate.Date,
                    IsActive = request.IsActive,
                    CreatedAt = DateTime.Now
                });
            }

            await _context.SaveChangesAsync();

            return await GetMachineAssignments(machineId);
        }

        // PUT/POST: api/machineshiftassignments/machine/5/sync
        // Tarih aralığındaki vardiya atamalarını günceller; her vardiya için tek kayıt tutar.
        [HttpPut("machine/{machineId}/sync")]
        [HttpPost("machine/{machineId}/sync")]
        public async Task<ActionResult<IEnumerable<MachineShiftAssignmentDto>>> SyncAssignments(
            int machineId,
            [FromBody] SyncMachineShiftAssignmentsRequest request)
        {
            var items = (request.Assignments ?? new List<SyncMachineShiftAssignmentItem>())
                .GroupBy(a => a.ShiftId)
                .Select(g => g.Last())
                .ToList();

            if (items.Count == 0)
            {
                var activeAssignments = await _context.MachineShiftAssignments
                    .Where(msa => msa.MachineId == machineId && msa.IsActive)
                    .ToListAsync();

                foreach (var assignment in activeAssignments)
                {
                    assignment.IsActive = false;
                }

                await _context.SaveChangesAsync();
                return await GetMachineAssignments(machineId);
            }

            if (request.StartDate.Date > request.EndDate.Date)
            {
                return BadRequest("Başlangıç tarihi bitiş tarihinden önce olmalıdır.");
            }

            var shiftIds = items.Select(i => i.ShiftId).Distinct().ToList();
            var shifts = await _context.Shifts
                .Where(s => shiftIds.Contains(s.Id))
                .ToListAsync();

            if (shifts.Count != shiftIds.Count)
            {
                return NotFound("Seçilen vardiyalardan biri bulunamadı.");
            }

            var existing = await _context.MachineShiftAssignments
                .Where(msa => msa.MachineId == machineId &&
                              msa.StartDate <= request.EndDate.Date &&
                              msa.EndDate >= request.StartDate.Date)
                .ToListAsync();

            foreach (var item in items)
            {
                var row = existing
                    .Where(e => e.ShiftId == item.ShiftId)
                    .OrderByDescending(e => e.CreatedAt)
                    .FirstOrDefault();

                if (row == null)
                {
                    _context.MachineShiftAssignments.Add(new MachineShiftAssignment
                    {
                        MachineId = machineId,
                        ShiftId = item.ShiftId,
                        StartDate = request.StartDate.Date,
                        EndDate = request.EndDate.Date,
                        IsActive = item.IsActive,
                        CreatedAt = DateTime.Now
                    });
                }
                else
                {
                    row.StartDate = request.StartDate.Date;
                    row.EndDate = request.EndDate.Date;
                    row.IsActive = item.IsActive;
                }
            }

            foreach (var group in existing.GroupBy(e => e.ShiftId))
            {
                var keep = group.OrderByDescending(e => e.CreatedAt).First();
                foreach (var duplicate in group.Where(e => e.Id != keep.Id))
                {
                    duplicate.IsActive = false;
                }
            }

            foreach (var removed in existing.Where(e => !shiftIds.Contains(e.ShiftId) && e.IsActive))
            {
                removed.IsActive = false;
            }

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

    public class BulkMachineShiftAssignmentRequest
    {
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public List<int> ShiftIds { get; set; } = new();
        public bool IsActive { get; set; } = true;
    }

    public class SyncMachineShiftAssignmentsRequest
    {
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public List<SyncMachineShiftAssignmentItem> Assignments { get; set; } = new();
    }

    public class SyncMachineShiftAssignmentItem
    {
        public int ShiftId { get; set; }
        public bool IsActive { get; set; } = true;
    }
}