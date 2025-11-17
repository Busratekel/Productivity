using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class PLCData
    {
        public int Id { get; set; }
        
        [Required]
        public int MachineId { get; set; }
        
        [Required]
        public DateTime Timestamp { get; set; }
        
        // PLC'den gelen veriler
        public bool IsRunning { get; set; }
        
        public double? Speed { get; set; }
        
        public double? Temperature { get; set; }
        
        public double? Pressure { get; set; }
        
        public int? ProductionCount { get; set; }
        
        [MaxLength(1000)]
        public string? RawData { get; set; } // JSON formatında ham veri
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        
        // Navigation properties
        public virtual Machine Machine { get; set; } = null!;
    }
}
