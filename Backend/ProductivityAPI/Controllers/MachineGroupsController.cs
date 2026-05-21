using Microsoft.AspNetCore.Mvc;
using ProductivityAPI.Data;
using ProductivityAPI.Models;
using System.Collections.Generic;
using System.Linq;
using ProductivityAPI.Services;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MachineGroupsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly IPLCService _plcService;
        public MachineGroupsController(ProductivityDbContext context, IPLCService plcService)
        {
            _context = context;
            _plcService = plcService;
            
        }

        // GET: api/machinegroups
        [HttpGet]
        public ActionResult<IEnumerable<MachineGroup>> GetAll()
        {
            return Ok(_context.MachineGroups.ToList());
        }

        // GET: api/machinegroups/{id}
        [HttpGet("{id}")]
        public ActionResult<MachineGroup> GetById(int id)
        {
            var group = _context.MachineGroups.Find(id);
            if (group == null) return NotFound();
            return Ok(group);
        }

        // GET: api/machinegroups/tree
    [HttpGet("tree")]
    public async Task<ActionResult<IEnumerable<object>>> GetTree()
    {
        var groups = _context.MachineGroups.ToList();
        var machines = _context.Machines.ToList();

        async Task<List<object>> BuildTree(int? parentId)
        {
            var result = new List<object>();
            foreach (var g in groups.Where(g => g.ParentGroupId == parentId))
            {
                var groupMachines = machines.Where(m => m.GroupId == g.Id).ToList();
                var machineList = new List<object>();
                foreach (var m in groupMachines)
                {
                    var isRunning = await _plcService.IsMachineRunningAsync(m.Id);
                    machineList.Add(new {
                        m.Id,
                        m.Name,
                        m.GroupId,
                        m.Code,
                        m.isPlannedToWork,
                        m.scheduleStartDate,
                        m.scheduleEndDate,
                        isRunning
                    });
                }
                result.Add(new {
                    id = g.Id,
                    name = g.Name,
                    parentGroupId = g.ParentGroupId,
                    children = await BuildTree(g.Id),
                    machines = machineList
                });
            }
            return result;
        }

        var tree = await BuildTree(null);
        return Ok(tree);
    }

        // POST: api/machinegroups
        [HttpPost]
        public ActionResult<MachineGroup> Create(MachineGroup group)
        {
            _context.MachineGroups.Add(group);
            _context.SaveChanges();
            return CreatedAtAction(nameof(GetById), new { id = group.Id }, group);
        }

        // PUT: api/machinegroups/{id}
        [HttpPut("{id}")]
        public IActionResult Update(int id, MachineGroup group)
        {
            if (id != group.Id) return BadRequest();
            if (!_context.MachineGroups.Any(g => g.Id == id)) return NotFound();
            _context.MachineGroups.Update(group);
            _context.SaveChanges();
            return NoContent();
        }

        // DELETE: api/machinegroups/{id}
        [HttpDelete("{id}")]
        public IActionResult Delete(int id)
        {
            var group = _context.MachineGroups.Find(id);
            if (group == null) return NotFound();
            _context.MachineGroups.Remove(group);
            _context.SaveChanges();
            return NoContent();
        }
    }
}
