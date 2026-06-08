using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class MachineShiftAssignment
    {
        public int Id { get; set; }

        [Required]
        public int MachineId { get; set; }

        [Required]
        public int ShiftId { get; set; }

        [Required]
        public DateTime StartDate { get; set; }

        [Required]
        public DateTime EndDate { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public virtual Machine Machine { get; set; } = null!;
        public virtual Shift Shift { get; set; } = null!;
    }
}