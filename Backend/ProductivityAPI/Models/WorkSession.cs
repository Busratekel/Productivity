using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class WorkSession
    {
        public int Id { get; set; }
        
        [Required]
        public int EmployeeId { get; set; }
        
        // Hangi alanda çalışıyor? (Sadece biri dolu olur)
        public int? MachineId { get; set; }              // Dokuma için (PLC'ye bağlı)
        public int? TailoringStationId { get; set; }     // Terzilik için
        public int? PackagingStationId { get; set; }     // Paketleme için
        
        [Required]
        [MaxLength(20)]
        public string WorkType { get; set; } = string.Empty; // "Dokuma", "Terzilik", "Paketleme"
        
        [MaxLength(100)]
        public string? ProductName { get; set; }         // "Nevresim", "Yastık", "Yorgan"
        
        [MaxLength(50)]
        public string? PackagingType { get; set; }       // "Kolili", "Kutulu", "Çantalı" (sadece Paketleme)
        
        public int? ProductionOrderId { get; set; }      // Hangi emir için çalışıldı (nullable)
        
        [Required]
        public DateTime StartTime { get; set; }
        
        public DateTime? EndTime { get; set; }
        
        public double? DurationHours { get; set; }       // Hesaplanan süre (saat cinsinden)
        
        [MaxLength(50)]
        public string? EndReason { get; set; }           // "Mesai sonu", "Makine değişimi", "Manuel çıkış"
        
        public bool IsActive { get; set; } = true;
        
        public int? ProductionCount { get; set; }        // Bu session'da yapılan iş adedi
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        
        // Navigation properties
        public virtual Employee Employee { get; set; } = null!;
        public virtual Machine? Machine { get; set; }
        public virtual TailoringStation? TailoringStation { get; set; }
        public virtual PackagingStation? PackagingStation { get; set; }
        public virtual ProductionOrder? ProductionOrder { get; set; }
        public virtual ICollection<WorkerEvent> WorkerEvents { get; set; } = new List<WorkerEvent>();
    }
}