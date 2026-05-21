using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MachinesController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

        public MachinesController(ProductivityDbContext context)
        {
            _context = context;
        }

        // GET: api/machines
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Machine>>> GetMachines()
        {
            return await _context.Machines
                .Where(m => m.IsActive)
                .ToListAsync();
        }

        // GET: api/machines/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Machine>> GetMachine(int id)
        {
            var machine = await _context.Machines
                .Include(m => m.Group)
                .FirstOrDefaultAsync(m => m.Id == id);

            if (machine == null)
            {
                return NotFound();
            }

            // Grupta Name ile birlikte dön
            return Ok(new {
                machine.Id,
                machine.Name,
                machine.Code,
                machine.Model,
                machine.Description,
                machine.IsActive,
                machine.CreatedAt,
                GroupName = machine.Group != null ? machine.Group.Name : null
            });
        }

        // POST: api/machines
        [HttpPost]
        public async Task<ActionResult<Machine>> PostMachine(Machine machine)
        {
            _context.Machines.Add(machine);
            await _context.SaveChangesAsync();

            return CreatedAtAction("GetMachine", new { id = machine.Id }, machine);
        }

        // PUT: api/machines/5
        [HttpPut("{id}")]
        public async Task<IActionResult> PutMachine(int id, Machine machine)
        {
            if (id != machine.Id)
            {
                return BadRequest();
            }

            var existing = await _context.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id);
            if (existing == null)
                return NotFound();

            // Sadece dolu gelen alanları güncelle
            existing.Name = machine.Name;
            existing.Code = machine.Code;
            existing.IsActive = machine.IsActive;
            existing.Description = machine.Description;
            existing.isPlannedToWork = machine.isPlannedToWork;
            existing.Model = machine.Model;
            existing.PLCData = machine.PLCData;
            existing.PLCSlot = machine.PLCSlot;
            existing.PLCFaultBitAddress = machine.PLCFaultBitAddress;
            existing.PLCIpAddress = machine.PLCIpAddress;
            existing.PLCMachineNameAddress = machine.PLCMachineNameAddress;
            existing.PLCRack = machine.PLCRack;
            existing.PLCSpeedWordAddress = machine.PLCSpeedWordAddress;
            existing.scheduleEndDate = machine.scheduleEndDate;
            existing.scheduleStartDate = machine.scheduleStartDate;
            existing.GroupId = machine.GroupId;
            // PLCFaultBitAddress sadece doluysa güncellenir
            if (!string.IsNullOrEmpty(machine.PLCFaultBitAddress))
                existing.PLCFaultBitAddress = machine.PLCFaultBitAddress;

            _context.Entry(existing).State = EntityState.Modified;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!MachineExists(id))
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

        // DELETE: api/machines/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteMachine(int id)
        {
            var machine = await _context.Machines.FindAsync(id);
            if (machine == null)
            {
                return NotFound();
            }

            machine.IsActive = false;
            await _context.SaveChangesAsync();

            return NoContent();
        }

        // SetProductionTarget kaldırıldı - Artık Üretim Emirleri kullanılıyor

        private bool MachineExists(int id)
        {
            return _context.Machines.Any(e => e.Id == id);
        }
    }

    public class SetProductionTargetRequest
    {
        public int? DailyTarget { get; set; }
    }
}
