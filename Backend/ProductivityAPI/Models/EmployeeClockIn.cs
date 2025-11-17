using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    /// <summary>
    /// Çalışanın sabah mesaiye gelip-gitmesini takip eder
    /// Kart okutunca otomatik oluşturulur
    /// </summary>
    public class EmployeeClockIn
    {
        public int Id { get; set; }
        
        [Required]
        public int EmployeeId { get; set; }
        
        [Required]
        public DateTime ClockInTime { get; set; } // Sabah kart okutma zamanı
        
        public DateTime? ClockOutTime { get; set; } // Akşam çıkış zamanı (null = hala içeride)
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        
        // Navigation property
        public virtual Employee Employee { get; set; } = null!;
    }
}

