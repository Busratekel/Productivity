using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    /// <summary>
    /// Vardiya tanımının belirli bir tarih aralığındaki geçerli hali (saat, isim).
    /// Shift.Id sabit kalır; atamalar bozulmaz.
    /// </summary>
    public class ShiftRevision
    {
        public int Id { get; set; }

        [Required]
        public int ShiftId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [Required]
        public TimeOnly StartTime { get; set; }

        [Required]
        public TimeOnly EndTime { get; set; }

        [MaxLength(200)]
        public string? Description { get; set; }

        /// <summary>Bu revizyonun geçerli olduğu ilk gün (dahil).</summary>
        [Required]
        public DateTime ValidFrom { get; set; }

        /// <summary>Son geçerli gün (dahil). null = hâlâ güncel.</summary>
        public DateTime? ValidTo { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public virtual Shift Shift { get; set; } = null!;
        public virtual ICollection<ShiftRevisionBreak> Breaks { get; set; } = new List<ShiftRevisionBreak>();
    }
}
