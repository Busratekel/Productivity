using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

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
        [MaxLength(200)]
        public string? Password { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        
        // Navigation properties
        [JsonIgnore]
        public virtual ICollection<WorkSession> WorkSessions { get; set; } = new List<WorkSession>();
        [JsonIgnore]
        public virtual ICollection<WorkerEvent> WorkerEvents { get; set; } = new List<WorkerEvent>();
    }
}
