using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class Employee
    {
        public int Id { get; set; }
        
        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;
        
        [Required]
        [MaxLength(50)]
        public string CardNumber { get; set; } = string.Empty; // RFID/NFC kart numarası
        
        [MaxLength(100)]
        public string? Department { get; set; }
        
        [MaxLength(50)]
        public string? Position { get; set; }
        
        public bool IsActive { get; set; } = true;
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        
        // Navigation properties
        public virtual ICollection<WorkSession> WorkSessions { get; set; } = new List<WorkSession>();
        public virtual ICollection<WorkerEvent> WorkerEvents { get; set; } = new List<WorkerEvent>();
    }
}
