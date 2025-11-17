using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class ProductionOrder
    {
        public int Id { get; set; }
        
        [Required]
        [MaxLength(50)]
        public string OrderCode { get; set; } = string.Empty; // ÜE-2025-001
        
        [Required]
        [MaxLength(200)]
        public string ProductName { get; set; } = string.Empty; // Ürün/Müşteri adı
        
        [Required]
        public int MachineId { get; set; }
        
        [Required]
        public int PlannedQuantity { get; set; } // Planlanan miktar (adet)
        
        [Required]
        public int PlannedEmployeeCount { get; set; } // Planlanan çalışan sayısı
        
        public int DailyTargetQuantity { get; set; } // Günlük hedef adet (otomatik hesaplanır)
        
        public int ActualQuantity { get; set; } = 0; // Gerçekleşen miktar
        
        public DateTime StartDate { get; set; } // Başlangıç tarihi
        
        public DateTime EndDate { get; set; } // Bitiş tarihi (zorunlu)
        
        public DateTime? ActualStartDate { get; set; } // İlk seans başladığında
        
        public DateTime? ActualEndDate { get; set; } // Emir tamamlandığında
        
        [MaxLength(20)]
        public string Status { get; set; } = "Planned"; // Planned, InProgress, Completed, Cancelled
        
        [MaxLength(500)]
        public string? Notes { get; set; } // Müşteri adı, özel notlar
        
        [MaxLength(100)]
        public string? CreatedBy { get; set; } // Admin/Planlayıcı kullanıcı adı
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        
        public DateTime? UpdatedAt { get; set; }
        
        // Navigation properties
        public virtual Machine? Machine { get; set; }
        public virtual ICollection<WorkSession> WorkSessions { get; set; } = new List<WorkSession>();
    }
}

