using System.Collections.Generic;

namespace ProductivityAPI.Models
{
    public class MachineGroup
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int? ParentGroupId { get; set; }
        public virtual MachineGroup? ParentGroup { get; set; }
        public virtual ICollection<MachineGroup> SubGroups { get; set; } = new List<MachineGroup>();
        public virtual ICollection<Machine> Machines { get; set; } = new List<Machine>();
    }
}
