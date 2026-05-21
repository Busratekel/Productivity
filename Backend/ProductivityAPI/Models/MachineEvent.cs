using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    /// <summary>
    /// Makine duruş sebepleri - SADECE DURUŞ/MOLA olayları
    /// Çalışma start/stop kayıtları için MachineSessions kullanılır
    /// </summary>
    public enum MachineEventType
    {
        // TopluMola = 1,   // KALDIRILDI: Toplu mola artık kullanılmıyor
        Arıza = 2,          // Makine arızası
        İplikDeğişimi = 3,  // İplik değişimi
        UretimPlaniDegisikligi = 4, // Verimliliği etkilemez
        OperatorMolasi = 5,         // Verimliliği etkilemez
        Tanımsız = 6,        // <1dk duruşlar (sebep seçilmeden başlatılan)

        // NSC grubuna özel sebepler
        UrunDegisimi = 7,   // Ürün değişimi (NSC)
        Tikanma = 8,        // Tıkanma (NSC)
        ElyafSarma = 9      // Elyaf sarma (NSC)
    }

    public class MachineEvent
    {
        public int Id { get; set; }
        
        [Required]
        public int MachineId { get; set; }
        
        [Required]
        public MachineEventType EventType { get; set; }
        
        [Required]
        public DateTime StartTime { get; set; }
        
        public DateTime? EndTime { get; set; }
        
        [MaxLength(500)]
        public string? Description { get; set; }
        
        [MaxLength(100)]
        public string? Reason { get; set; } // Detaylı sebep açıklaması
        
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        
        // Navigation properties
        public virtual Machine Machine { get; set; } = null!;
    }
}
