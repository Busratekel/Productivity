namespace ProductivityAPI.Models;

/// <summary>
/// Paketleme İstasyonu - Sadece Yastık paketleme için
/// </summary>
public class PackagingStation
{
    public int Id { get; set; }
    
    public string Name { get; set; } = string.Empty; // "Yastık Paketleme İstasyonu"
    
    public string? ProductName { get; set; } // Yastık, Nevresim, Yorgan (nullable - tümü)
    
    public int PlannedEmployeeCount { get; set; } // Planlanan işçi sayısı
    
    public int PlannedQuantity { get; set; } // Hedef paketleme adedi
    
    public int ActualQuantity { get; set; } = 0; // Gerçekleşen miktar (otomatik güncellenir)
    
    public int DailyTargetQuantity { get; set; } // Günlük hedef adet (otomatik hesaplanır)
    
    public string Status { get; set; } = "Planned"; // "Planned", "InProgress", "Completed"
    
    public bool IsActive { get; set; } = true;
    
    public DateTime StartDate { get; set; } = DateTime.Now;
    
    public DateTime EndDate { get; set; } // Bitiş tarihi zorunlu
    
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    
    // Paketleme türleri (JSON array olarak saklanabilir)
    public string AvailablePackagingTypes { get; set; } = "Kolili,Kutulu,Çantalı";
    
    // Navigation
    public ICollection<WorkSession> WorkSessions { get; set; } = new List<WorkSession>();
}



