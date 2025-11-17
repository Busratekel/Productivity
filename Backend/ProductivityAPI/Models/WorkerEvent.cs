using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public enum WorkerEventType
    {
        TopluMola = 1,      // Verimliliği etkilemez
        KişiselMola = 2,    // Verimliliği etkiler
        MakineArızası = 3,  // Verimliliği etkilemez
        İhtiyaçMolası = 4,  // Verimliliği etkiler
        Diğer = 5          // Açıklamaya göre değerlendirilir
    }

    public class WorkerEvent
    {
        public int Id { get; set; }
        
        [Required]
        public int EmployeeId { get; set; }
        
        public int? WorkSessionId { get; set; }
        
        [Required]
        public WorkerEventType EventType { get; set; }
        
        [Required]
        public DateTime StartTime { get; set; }
        
        public DateTime? EndTime { get; set; }
        
        [MaxLength(500)]
        public string? Description { get; set; }
        
        [MaxLength(100)]
        public string? Reason { get; set; } // Otomatik sebep açıklaması
        
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        
        // Navigation properties
        public virtual Employee Employee { get; set; } = null!;
        public virtual WorkSession? WorkSession { get; set; }
    }
}
