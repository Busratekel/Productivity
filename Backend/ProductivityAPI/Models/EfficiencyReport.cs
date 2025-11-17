using System.ComponentModel.DataAnnotations;

namespace ProductivityAPI.Models
{
    public class EfficiencyReport
    {
        public int Id { get; set; }
        
        public int? EmployeeId { get; set; }
        
        public int? MachineId { get; set; }
        
        [Required]
        public DateTime ReportDate { get; set; }
        
        [Required]
        public DateTime StartTime { get; set; }
        
        [Required]
        public DateTime EndTime { get; set; }
        
        // Verimlilik hesaplamaları
        public double TotalWorkTime { get; set; } // Toplam çalışma süresi (dakika)
        
        public double PersonalBreakTime { get; set; } // Kişisel mola süresi (dakika)
        
        public double MandatoryBreakTime { get; set; } // Zorunlu mola süresi (dakika)
        
        public double MachineDowntime { get; set; } // Makine durma süresi (dakika)
        
        // Verimlilik oranları
        public double GrossEfficiency { get; set; } // Brüt verimlilik (%)
        
        public double NetEfficiency { get; set; } // Net verimlilik (%)
        
        public double PureEfficiency { get; set; } // Saf verimlilik (%)
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        
        // Navigation properties
        public virtual Employee? Employee { get; set; }
        public virtual Machine? Machine { get; set; }
    }
}
