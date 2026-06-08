using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class MachineBreakPolicy
    {
        public int Id { get; set; }

        [Required]
        public int MachineId { get; set; }

        [Required]
        public int ShiftBreakId { get; set; }

        [Required]
        public bool IncludeInDenominator { get; set; } = true;

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public virtual Machine Machine { get; set; } = null!;
        public virtual ShiftBreak ShiftBreak { get; set; } = null!;
    }
}