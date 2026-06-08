using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class ShiftBreak
    {
        public int Id { get; set; }
        
        [Required]
        public int ShiftId { get; set; }
        
        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty; // "Yemek Molası", "Çay Molası", vb.
        
        [Required]
        public TimeOnly StartTime { get; set; } // Mola başlangıç saati
        
        [Required]
        public TimeOnly EndTime { get; set; } // Mola bitiş saati
        
        public bool IsActive { get; set; } = true;
        
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        
        // Navigation property
        public virtual Shift Shift { get; set; } = null!;
        public virtual ICollection<MachineBreakPolicy> MachineBreakPolicies { get; set; } = new List<MachineBreakPolicy>();
    }
}

