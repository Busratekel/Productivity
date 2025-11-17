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
        
        // Mola bilgileri (opsiyonel)
        [MaxLength(100)]
        public string? BreakName { get; set; }
        
        public TimeOnly? BreakStartTime { get; set; }
        
        public TimeOnly? BreakEndTime { get; set; }
        
        public bool IsActive { get; set; } = true;
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        
    }
}
