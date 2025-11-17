namespace ProductivityAPI.Models;

/// <summary>
/// Terzilik İstasyonu - Makineye bağlı değil, bağımsız çalışma alanı
/// </summary>
public class TailoringStation
{
    public int Id { get; set; }
    
    public string Name { get; set; } = string.Empty; // "Terzilik İstasyonu 1"
    
    public string? ProductName { get; set; } // "Nevresim", "Yorgan", "Yastık", null (tümü)
    
    public int PlannedEmployeeCount { get; set; } // Planlanan işçi sayısı
    
    public int PlannedQuantity { get; set; } // Hedef işlem adedi
    
    public int ActualQuantity { get; set; } = 0; // Gerçekleşen miktar (otomatik güncellenir)
    
    public int DailyTargetQuantity { get; set; } // Günlük hedef adet (otomatik hesaplanır)
    
    public string Status { get; set; } = "Planned"; // "Planned", "InProgress", "Completed"
    
    public bool IsActive { get; set; } = true;
    
    public DateTime StartDate { get; set; } = DateTime.Now;
    
    public DateTime EndDate { get; set; } // Bitiş tarihi zorunlu
    
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    
    // Navigation
    public ICollection<WorkSession> WorkSessions { get; set; } = new List<WorkSession>();
}




