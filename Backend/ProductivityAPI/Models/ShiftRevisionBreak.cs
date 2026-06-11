using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    /// <summary>
    /// Bir vardiya revizyonuna ait mola anlık görüntüsü.
    /// ShiftBreakId makine mola politikası eşlemesi için korunur.
    /// </summary>
    public class ShiftRevisionBreak
    {
        public int Id { get; set; }

        [Required]
        public int ShiftRevisionId { get; set; }

        /// <summary>Orijinal ShiftBreak kaydı (MachineBreakPolicy için).</summary>
        public int? ShiftBreakId { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [Required]
        public TimeOnly StartTime { get; set; }

        [Required]
        public TimeOnly EndTime { get; set; }

        public bool IsActive { get; set; } = true;

        public virtual ShiftRevision ShiftRevision { get; set; } = null!;
    }
}
