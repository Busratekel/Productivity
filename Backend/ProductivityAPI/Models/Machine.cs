
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace ProductivityAPI.Models
{
    public class Machine
    {
        public int Id { get; set; }

        // Makine grup ilişkisi
        public int? GroupId { get; set; }
        public virtual MachineGroup? Group { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? Code { get; set; }

        [MaxLength(50)]
        public string? Model { get; set; }

        [MaxLength(200)]
        public string? Description { get; set; }

        // PLC bağlantı bilgileri
        [MaxLength(50)]
        public string? PLCIpAddress { get; set; }

        public int? PLCRack { get; set; }

        public int? PLCSlot { get; set; }

        // PLC Tag adresleri (her makine için özelleştirilebilir)
        [MaxLength(50)]
        public string? PLCRunBitAddress { get; set; } // Örn: DB1.DBX0.0

        [MaxLength(50)]
        public string? PLCFaultBitAddress { get; set; } // Örn: DB1.DBX1.0

        [MaxLength(50)]
        public string? PLCSpeedWordAddress { get; set; } // Örn: DB1.DBW2

        [MaxLength(50)]
        public string? PLCProductionDWordAddress { get; set; } // Örn: DB1.DBD10

        [MaxLength(50)]
        public string? PLCMachineNameAddress { get; set; } // Örn: DB1.String0 - PLC'den makine ismi okuma adresi

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        [JsonPropertyName("scheduleStartDate")]
        public DateTime? scheduleStartDate { get; set; }
        [JsonPropertyName("scheduleEndDate")]
        public DateTime? scheduleEndDate { get; set; }
        [JsonPropertyName("isPlannedToWork")]
        public bool isPlannedToWork { get; set; } = true;

        // Navigation properties
        [JsonIgnore]
        public virtual ICollection<WorkSession> WorkSessions { get; set; } = new List<WorkSession>();
        [JsonIgnore]
        public virtual ICollection<MachineSession> MachineSessions { get; set; } = new List<MachineSession>();
        [JsonIgnore]
        public virtual ICollection<MachineEvent> MachineEvents { get; set; } = new List<MachineEvent>();
        [JsonIgnore]
        public virtual ICollection<PLCData> PLCData { get; set; } = new List<PLCData>();
        [JsonIgnore]
        public virtual ICollection<MachineShiftAssignment> MachineShiftAssignments { get; set; } = new List<MachineShiftAssignment>();
        [JsonIgnore]
        public virtual ICollection<MachineBreakPolicy> MachineBreakPolicies { get; set; } = new List<MachineBreakPolicy>();
    }
}
