using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class Shift
    {
        public int Id { get; set; }
        
        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;
        
        [Required]
        public TimeOnly StartTime { get; set; }
        
        [Required]
        public TimeOnly EndTime { get; set; }
        
        [MaxLength(200)]
        public string? Description { get; set; }

        // Vardiya tarih aralığı (zorunlu)
        [Required]
        public DateTime StartDate { get; set; } // Vardiya başlangıç tarihi (tarih+saat değil, sadece tarih)
        [Required]
        public DateTime EndDate { get; set; }   // Vardiya bitiş tarihi (dahil)

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        // Navigation property
        public virtual ICollection<ShiftBreak> ShiftBreaks { get; set; } = new List<ShiftBreak>();
        public virtual ICollection<MachineShiftAssignment> MachineShiftAssignments { get; set; } = new List<MachineShiftAssignment>();
    }
}
