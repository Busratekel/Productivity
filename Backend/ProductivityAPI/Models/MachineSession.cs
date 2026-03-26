using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    /// <summary>
    /// Makine çalışma seansları - Sadece start/stop kayıtları
    /// MachineEvents ise duruş sebeplerini tutar (mola, arıza, vs.)
    /// </summary>
    /// 
    public enum MachineSessionStatus
    {
        MakineBaşlatılmadı = 0,
        Aktif = 1,
        MesaiBitti = 2,
        PlanBitti = 3,
    }
    public class MachineSession
    {
        public int Id { get; set; }
        
        [Required]
        public int MachineId { get; set; }
        
        [Required]
        public DateTime StartTime { get; set; }
        
        public DateTime? EndTime { get; set; }
        
        [MaxLength(100)]
        public string? EndReason { get; set; } // Duruş sebebi (MachineEvent'ten gelecek)
        
        public int? ProductionCount { get; set; } // Bu seansta üretilen miktar
        
        public int? ProductionOrderId { get; set; } // Hangi emir için çalıştı
        
        public MachineSessionStatus Status { get; set; }
        public bool IsActive { get; set; } = true;
        
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        
        // Navigation properties
        public virtual Machine Machine { get; set; } = null!;
        public virtual ProductionOrder? ProductionOrder { get; set; }
    }
}

