using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ReportsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

        public ReportsController(ProductivityDbContext context)
        {
            _context = context;
        }

        // GET: api/reports/machines?start=2025-09-01&end=2025-09-30
        [HttpGet("machines")]
        public async Task<ActionResult<IEnumerable<MachineEfficiencyDto>>> GetMachineEfficiency(
            [FromQuery] DateTime start,
            [FromQuery] DateTime end,
            [FromQuery] string planned = "include",
            [FromQuery] string faults = "include")
        {
            if (end <= start) return BadRequest("Geçersiz tarih aralığı");

            var machines = await _context.Machines.AsNoTracking().ToListAsync();

            // İlgili aralıktaki oturumlar ve olaylar
            var sessions = await _context.WorkSessions
                .AsNoTracking()
                .Where(ws => ws.StartTime < end && (ws.EndTime == null || ws.EndTime >= start))
                .ToListAsync();

            var events = await _context.MachineEvents
                .AsNoTracking()
                .Where(me => me.StartTime < end && (me.EndTime == null || me.EndTime >= start))
                .ToListAsync();

            // Aktif vardiya penceresi
            var activeShift = await _context.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.IsActive);
            TimeOnly? shiftStart = activeShift?.StartTime;
            TimeOnly? shiftEnd = activeShift?.EndTime;
            double dailyShiftHours = 0;
            
            // Vardiya molası (Shifts tablosunda BreakStartTime/BreakEndTime)
            double totalBreakHours = 0;
            if (activeShift != null && activeShift.BreakStartTime.HasValue && activeShift.BreakEndTime.HasValue)
            {
                var duration = (activeShift.BreakEndTime.Value.ToTimeSpan() - activeShift.BreakStartTime.Value.ToTimeSpan()).TotalHours;
                totalBreakHours = duration > 0 ? duration : duration + 24; // Gece molası için
            }

            // Vardiya gün sayısı ve vardiya saatleri toplamı (rapor aralığı içinde)
            int shiftDays = 0;
            double totalShiftHoursInRange = 0;
            if (shiftStart.HasValue && shiftEnd.HasValue)
            {
                // Günlük vardiya süresi (gece vardiyası için düzeltme)
                dailyShiftHours = (shiftEnd.Value.ToTimeSpan() - shiftStart.Value.ToTimeSpan()).TotalHours;
                if (dailyShiftHours <= 0)
                {
                    dailyShiftHours += 24;
                }
                
                // ÖNEMLİ: Vardiya süresinden molalar çıkarılır (net çalışma süresi)
                dailyShiftHours = Math.Max(0, dailyShiftHours - totalBreakHours);

                // Rapor aralığındaki gün sayısı
                shiftDays = (end.Date - start.Date).Days + 1;
                
                // Toplam vardiya süresi = (Günlük vardiya - Molalar) × Gün sayısı
                totalShiftHoursInRange = dailyShiftHours * shiftDays;
            }
            else
            {
                // Aktif vardiya tanımlı değilse vardiya süresi 0 (verimlilik hesaplamasında kullanılmayacak)
                totalShiftHoursInRange = 0;
                shiftDays = Math.Max(1, (end.Date - start.Date).Days + 1);
            }

            // DEBUG: Vardiya süresi kontrolü
            Console.WriteLine($"DEBUG: totalShiftHoursInRange = {totalShiftHoursInRange}, dailyShiftHours = {dailyShiftHours}, shiftDays = {shiftDays}");
            
            var result = new List<MachineEfficiencyDto>();

            // YENİ MANTIK: MachineSessions ve MachineEvents ayrı
            var machineSessions = await _context.MachineSessions
                .AsNoTracking()
                .Where(ms => ms.StartTime < end && (ms.EndTime == null || ms.EndTime >= start))
                .ToListAsync();

            var machineEvents = await _context.MachineEvents
                .AsNoTracking()
                .Where(me => me.StartTime < end && (me.EndTime == null || me.EndTime >= start))
                .ToListAsync();

            // ProductionOrders'ı yükle (hedef üretim için)
            var productionOrders = await _context.ProductionOrders
                .AsNoTracking()
                .Where(po => po.Status == "InProgress" || po.Status == "Completed")
                .ToListAsync();
            
            // Aktif WorkSessions'ları toplu olarak yükle (performans için)
            var activeWorkSessionsAll = await _context.WorkSessions
                .AsNoTracking()
                .Where(s => s.EndTime == null && s.IsActive && s.MachineId.HasValue)
                .GroupBy(s => s.MachineId!.Value)
                .Select(g => new { MachineId = g.Key, EmployeeCount = g.Select(s => s.EmployeeId).Distinct().Count() })
                .ToListAsync();
            
            var activeEmployeeCountMap = activeWorkSessionsAll.ToDictionary(x => x.MachineId, x => x.EmployeeCount);

            foreach (var m in machines)
            {
                // Bu makineye ait MachineSessions (çalışma kayıtları)
                var mSessions = machineSessions.Where(s => s.MachineId == m.Id).OrderBy(s => s.StartTime).ToList();
                
                // Bu makineye ait MachineEvents (duruş sebepleri)
                var mEvents = machineEvents.Where(e => e.MachineId == m.Id).OrderBy(e => e.StartTime).ToList();

                // Hedef üretim: Doğrudan ProductionOrders'dan (o makine için aktif emirler)
                // Hem InProgress hem de Completed emirleri dahil et (tarih aralığında olanlar)
                int targetProduction = productionOrders
                    .Where(po => po.MachineId == m.Id && 
                           (po.Status == "InProgress" || 
                            (po.Status == "Completed" && po.StartDate <= end && po.EndDate >= start)))
                    .Sum(po => po.PlannedQuantity);

                // Gerçek üretim: WorkSessions'lardan (tarih aralığında olanlar)
                // ProductionOrderId'ye göre de filtrele
                int actualProduction = sessions
                    .Where(s => s.MachineId == m.Id && 
                           s.ProductionCount.HasValue && 
                           s.ProductionCount.Value > 0)
                    .Sum(s => s.ProductionCount ?? 0);
                
                // Eğer ProductionCount yoksa, ProductionOrders'dan ActualQuantity'yi al
                if (actualProduction == 0)
                {
                    actualProduction = productionOrders
                        .Where(po => po.MachineId == m.Id && 
                               (po.Status == "InProgress" || po.Status == "Completed") &&
                               po.StartDate <= end && po.EndDate >= start)
                        .Sum(po => po.ActualQuantity);
                }

                // ========================================================================
                // YENİ HESAPLAMA MANTIĞI
                // ========================================================================
                // MachineSessions: Start→End = ÇALIŞMA SAATLERİ
                // MachineEvents: Start→End = DURUŞ SEBEPLERİ (toplu mola, arıza, vs.)
                // ========================================================================

                double operatingHours = 0; // Çalışma süresi (MachineSessions toplamı)
                double breakdownHours = 0; // Duruş süresi (MachineEvents toplamı)

                // 1. ÇALIŞMA SAATLERİ: Tüm MachineSessions süreleri toplamı
                foreach (var session in mSessions)
                {
                    var sStart = session.StartTime;
                    var sEnd = session.EndTime ?? DateTime.Now;
                    // Rapor aralığı ile kesişim
                    var effStart = sStart < start ? start : sStart;
                    var effEnd = sEnd > end ? end : sEnd;
                    var duration = (effEnd - effStart).TotalHours;
                    
                    if (duration > 0)
                    {
                        operatingHours += duration;
                    }
                }

                // 2. DURUŞ SAATLERİ: Tüm MachineEvents süreleri toplamı
                foreach (var ev in mEvents)
                {
                    var evStart = ev.StartTime;
                    var evEnd = ev.EndTime ?? DateTime.Now;
                    // Rapor aralığı ile kesişim
                    var effStart = evStart < start ? start : evStart;
                    var effEnd = evEnd > end ? end : evEnd;
                    var duration = (effEnd - effStart).TotalHours;
                    
                    if (duration > 0)
                    {
                        breakdownHours += duration;
                    }
                }

                // 3. BREAKDOWN DETAILS: Event Type bazlı duruş süreleri
                var breakdownDetailsList = new List<BreakdownDetailDto>();
                
                foreach (var ev in mEvents)
                {
                    var evStart = ev.StartTime;
                    var evEnd = ev.EndTime ?? DateTime.Now;
                    var effStart = evStart < start ? start : evStart;
                    var effEnd = evEnd > end ? end : evEnd;
                    var duration = (effEnd - effStart).TotalHours;
                    
                    if (duration > 0.0001) // 0.36 saniye = 0.0001 saat (çok küçük duruşları bile dahil et)
                    {
                        // EventType'a göre reason belirle
                        string reason = ev.EventType switch
                        {
                            // TopluMola KALDIRILDI
                            MachineEventType.Arıza => "Makine Arızası",
                            MachineEventType.İplikDeğişimi => "İplik Değişimi",
                            MachineEventType.Tanımsız => "Tanımsız Duruş",
                            MachineEventType.Diğer => ev.Reason ?? "Diğer",
                            _ => "Bilinmeyen"
                        };
                        
                        breakdownDetailsList.Add(new BreakdownDetailDto
                        {
                            Reason = reason,
                            DurationHours = duration
                        });
                    }
                }
                
                // Reason bazlı grupla
                var breakdownDetails = breakdownDetailsList
                    .GroupBy(bd => bd.Reason)
                    .Select(g => new BreakdownDetailDto
                    {
                        Reason = g.Key,
                        DurationHours = g.Sum(x => x.DurationHours)
                    })
                    .ToList();

                // 4. TOPLU MOLA KALDIRILDI - Artık kullanılmıyor

                // Gerçek çalışan sayısı: sadece bu makinede çalışan çalışanlar (WorkSessions'dan)
                // Tarih aralığında bu makinede çalışmış tüm çalışanları say
                var actualEmployeeCount = sessions
                    .Where(s => s.MachineId.HasValue && s.MachineId.Value == m.Id)
                    .Select(s => s.EmployeeId)
                    .Distinct()
                    .Count();

                // Aktif çalışan sayısı: Şu anda bu makinede çalışan (EndTime=null ve IsActive=true)
                var activeEmployeeCount = activeEmployeeCountMap.ContainsKey(m.Id) ? activeEmployeeCountMap[m.Id] : 0;

                // Duruş sebepleri özeti
                var breakdownReason = breakdownDetails.Count > 0 
                    ? string.Join(", ", breakdownDetails.Select(bd => bd.Reason).Distinct()) 
                    : "-";

                // 5. KULLANILABILIRLIK ORANI (AVAILABILITY) - OEE FORMÜLÜ
                // =====================================================
                // Fiili Çalışma Süresi = Vardiya Süresi - Toplam Duruş Süresi
                // Kullanılabilirlik = (Fiili Çalışma Süresi / Vardiya Süresi) × 100
                // 
                // VARDIYA VARSA:
                //   Fiili Çalışma = Vardiya - (Arıza + İplik + Diğer)
                //   Kullanılabilirlik = (Fiili Çalışma / Vardiya) × 100
                //   Örnek: (4 saat / 8 saat) × 100 = %50
                // 
                // VARDIYA YOKSA:
                //   Kullanılabilirlik = Çalışma / (Çalışma + Duruş) × 100
                //   Örnek: 100 / (100 + 500) = %16.7
                // =====================================================
                
                double timeEfficiency = 0;
                double efficiencyPercent = 0;
                
                // 2. ÜRETİM VERİMLİLİĞİ = (Gerçek Üretim / Hedef Üretim) × 100
                double productionEfficiency = targetProduction > 0 ? ((double)actualProduction / targetProduction) * 100.0 : 0;
                
                // KULLANILABILIRLIK HESAPLAMA
                if (totalShiftHoursInRange > 0)
                {
                    // VARDIYA VARSA: Fiili Çalışma = Vardiya - Duruş
                    // Kullanılabilirlik = (Fiili Çalışma / Vardiya) × 100
                    var fiiliCalisma = Math.Max(0, totalShiftHoursInRange - breakdownHours);
                    timeEfficiency = (fiiliCalisma / totalShiftHoursInRange) * 100.0;
                    
                    if (targetProduction > 0)
                    {
                        efficiencyPercent = Math.Round((timeEfficiency + productionEfficiency) / 2.0, 1);
                    }
                    else
                    {
                        efficiencyPercent = Math.Round(timeEfficiency, 1);
                    }
                }
                else
                {
                    // VARDIYA YOKSA: Kullanılabilirlik = Çalışma / (Çalışma + Duruş) × 100
                    var totalObservedHours = operatingHours + breakdownHours;
                    
                    if (totalObservedHours > 0)
                    {
                        timeEfficiency = (operatingHours / totalObservedHours) * 100.0;
                        
                        if (targetProduction > 0)
                        {
                            efficiencyPercent = Math.Round((timeEfficiency + productionEfficiency) / 2.0, 1);
                        }
                        else
                        {
                            efficiencyPercent = Math.Round(timeEfficiency, 1);
                        }
                    }
                    else if (operatingHours > 0)
                    {
                        efficiencyPercent = 100.0;
                    }
                    else if (targetProduction > 0)
                    {
                        efficiencyPercent = Math.Round(productionEfficiency, 1);
                    }
                    else
                    {
                        efficiencyPercent = 0.0;
                    }
                }

                // Sadece veri olan makineleri ekle (gerçekten çalışmış veya event kaydedilmiş olanlar)
                // mSessions veya mEvents varsa gerçek veri var demektir
                if (mSessions.Count > 0 || mEvents.Count > 0)
                {
                    result.Add(new MachineEfficiencyDto
                    {
                        MachineId = m.Id,
                        MachineName = m.Name,
                        TargetProduction = targetProduction,
                        ActualProduction = actualProduction,
                        EfficiencyPercent = efficiencyPercent,
                        OperatingHours = Math.Round(operatingHours, 2),
                        BreakdownHours = Math.Round(breakdownHours, 2),
                        TopluMolaHours = 0, // KALDIRILDI
                        DistinctEmployees = actualEmployeeCount, // Toplam çalışan (rapor tarihinde)
                        ActiveEmployees = activeEmployeeCount, // YENİ: Şu anda aktif çalışan
                        BreakdownDetails = breakdownDetails // EKLENDİ
                    });
                }
            }

            return Ok(result.OrderBy(r => r.MachineName));
        }

        // GET: api/reports/employees?start=2025-09-01&end=2025-09-30
        [HttpGet("employees")]
        public async Task<ActionResult<IEnumerable<EmployeeEfficiencyDto>>> GetEmployeeEfficiency(
            [FromQuery] DateTime start,
            [FromQuery] DateTime end,
            [FromQuery] string breaks = "include")
        {
            if (end <= start) return BadRequest("Geçersiz tarih aralığı");

            var employees = await _context.Employees.AsNoTracking().ToListAsync();
            var machines = await _context.Machines.AsNoTracking().ToListAsync();

            var sessions = await _context.WorkSessions
                .AsNoTracking()
                .Where(ws => ws.StartTime < end && (ws.EndTime == null || ws.EndTime >= start))
                .ToListAsync();

            var workerEvents = await _context.WorkerEvents
                .AsNoTracking()
                .Where(we => (we.StartTime.Date >= start.Date && we.StartTime.Date <= end.Date) || 
                            (we.EndTime.HasValue && we.EndTime.Value.Date >= start.Date && we.EndTime.Value.Date <= end.Date))
                .ToListAsync();

            var machineEvents = await _context.MachineEvents
                .AsNoTracking()
                .Where(me => me.StartTime < end && (me.EndTime == null || me.EndTime >= start))
                .ToListAsync();

            // Aktif vardiya penceresi (çalışan verimliliği vardiya saatine göre hesaplanır)
            var activeShift = await _context.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.IsActive);
            TimeOnly? shiftStart = activeShift?.StartTime;
            TimeOnly? shiftEnd = activeShift?.EndTime;
            double dailyShiftHours = 0;
            if (shiftStart.HasValue && shiftEnd.HasValue)
            {
                dailyShiftHours = (shiftEnd.Value.ToTimeSpan() - shiftStart.Value.ToTimeSpan()).TotalHours;
                // Gece vardiyası (ör. 23:00-07:00) için 24 saat ekle
                if (dailyShiftHours <= 0)
                {
                    dailyShiftHours += 24;
                }
            }

            var result = new List<EmployeeEfficiencyDto>();
            var machineIdToDistinctEmployeeCount = sessions
                .Where(s => s.MachineId.HasValue) // null olmayan MachineId'leri filtrele
                .GroupBy(s => s.MachineId.Value)
                .ToDictionary(g => g.Key, g => g.Select(x => x.EmployeeId).Distinct().Count());

            foreach (var emp in employees)
            {
                var eSessions = sessions.Where(s => s.EmployeeId == emp.Id).ToList();

                // Toplam çalışma saati (oturumlar)
                double totalWorkHours = 0;
                int productionCount = 0;
                double expectedProduction = 0;
                var employeeBreakReasons = new HashSet<string>();

                foreach (var s in eSessions)
                {
                    // Açık session'lar için DateTime.Now kullan, rapor bitiş saati değil
                    var sEnd = s.EndTime ?? (DateTime.Now < end ? DateTime.Now : end);
                    if (shiftStart.HasValue && shiftEnd.HasValue)
                    {
                        // Gün gün vardiya penceresi ile kesişim
                        var dStart = start.Date;
                        var dEnd = end.Date;
                        for (var d = dStart; d <= dEnd; d = d.AddDays(1))
                        {
                            var dayShiftStart = d.Add(shiftStart.Value.ToTimeSpan());
                            var dayShiftEnd = d.Add(shiftEnd.Value.ToTimeSpan());
                            if (dayShiftEnd <= dayShiftStart)
                            {
                                dayShiftEnd = dayShiftEnd.AddDays(1);
                            }
                            var ovStart = s.StartTime < dayShiftStart ? dayShiftStart : s.StartTime;
                            if (ovStart < start) ovStart = start;
                            var ovEnd = sEnd > dayShiftEnd ? dayShiftEnd : sEnd;
                            if (ovEnd > end) ovEnd = end;
                            if (ovEnd > ovStart)
                            {
                                var overlapHours = (ovEnd - ovStart).TotalHours;
                                totalWorkHours += overlapHours;

                                // Makine arızası saatleri beklenen üretimden düşülür (Toplu mola kaldırıldı)
                                double blockedByMachineHours = 0;
                                var mEvents = machineEvents.Where(me => me.MachineId == s.MachineId && me.EventType == MachineEventType.Arıza);
                                foreach (var ev in mEvents)
                                {
                                    var eStart = ev.StartTime;
                                    var eEnd = ev.EndTime ?? end;
                                    var eOvStart = eStart < ovStart ? ovStart : eStart;
                                    var eOvEnd = eEnd > ovEnd ? ovEnd : eEnd;
                                    if (eOvEnd > eOvStart)
                                    {
                                        blockedByMachineHours += (eOvEnd - eOvStart).TotalHours;
                                    }
                                }

                                var effectiveExpectedHours = Math.Max(0, overlapHours - blockedByMachineHours);

                                // Molalar hariç istenirse, çalışan kişisel/İhtiyaç mola örtüşmeleri düşülür
                                if (breaks.Equals("exclude", StringComparison.OrdinalIgnoreCase))
                                {
                                    double personalOverlapHours = 0;
                                    foreach (var be in workerEvents.Where(w => w.EmployeeId == emp.Id && (w.EventType == WorkerEventType.KişiselMola || w.EventType == WorkerEventType.İhtiyaçMolası)))
                                    {
                                        var bStart = be.StartTime;
                                        var bEnd = be.EndTime ?? end;
                                        var bOvStart = bStart < ovStart ? ovStart : bStart;
                                        if (bOvStart < start) bOvStart = start;
                                        var bOvEnd = bEnd > ovEnd ? ovEnd : bEnd;
                                        if (bOvEnd > end) bOvEnd = end;
                                        if (bOvEnd > bOvStart)
                                        {
                                            personalOverlapHours += (bOvEnd - bOvStart).TotalHours;
                                        }
                                    }
                                    effectiveExpectedHours = Math.Max(0, effectiveExpectedHours - personalOverlapHours);
                                }

                                // Hedef hesaplama artık Üretim Emirleri üzerinden yapılacak
                                double targetPerHour = 0;

                                int concurrent = 1;
                                if (s.MachineId.HasValue && machineIdToDistinctEmployeeCount.TryGetValue(s.MachineId.Value, out var cnt))
                                {
                                    concurrent = Math.Max(1, cnt);
                                }

                                if (targetPerHour > 0 && effectiveExpectedHours > 0)
                                {
                                    expectedProduction += (effectiveExpectedHours * (targetPerHour / concurrent));
                                }
                            }
                        }
                    }
                    else
                    {
                        // Vardiya tanımlı değilse tüm aralıkta kesişim
                        var overlapStart = s.StartTime < start ? start : s.StartTime;
                        var overlapEnd = sEnd > end ? end : sEnd;
                        if (overlapEnd > overlapStart)
                        {
                            var overlapHours = (overlapEnd - overlapStart).TotalHours;
                            totalWorkHours += overlapHours;
                            // Vardiya tanımı yoksa beklenen üretimi hesaplamıyoruz
                        }
                    }
                    if (s.EndTime != null && s.ProductionCount.HasValue)
                    {
                        productionCount += s.ProductionCount.Value;
                    }
                }

                // Kişisel molalar (çalışan verimliliğinden düş)
                // Rapor aralığı ile kesişen tüm molaları hesapla
                double personalBreakHours = 0;
                double machineDowntimeHours = 0; // YENİ: Makine duruşları
                
                foreach (var e in workerEvents.Where(w => w.EmployeeId == emp.Id))
                {
                    if (e.EventType == WorkerEventType.KişiselMola || e.EventType == WorkerEventType.İhtiyaçMolası)
                    {
                        var eEnd = e.EndTime ?? DateTime.Now;
                        // Rapor aralığı ile kesişim kontrolü
                        if (e.StartTime < end && eEnd > start)
                        {
                            var overlapStart = e.StartTime < start ? start : e.StartTime;
                            var overlapEnd = eEnd > end ? end : eEnd;
                            if (overlapEnd > overlapStart)
                            {
                                // Rapor aralığına denk gelen mola süresini ekle
                                var molaSuresi = (overlapEnd - overlapStart).TotalHours;
                                personalBreakHours += molaSuresi;
                                // Reason field'ını kullan, yoksa EventType'dan oluştur
                                var reasonText = !string.IsNullOrEmpty(e.Reason) 
                                    ? e.Reason 
                                    : (e.EventType == WorkerEventType.KişiselMola ? "Kişisel Mola" : "İhtiyaç Molası");
                                employeeBreakReasons.Add(reasonText);
                            }
                        }
                    }
                    // YENİ: Makine duruşları (Reason'da "Makine Durdu:" olanlar)
                    else if (e.EventType == WorkerEventType.Diğer && e.Reason != null && e.Reason.StartsWith("Makine Durdu:"))
                    {
                        var eEnd = e.EndTime ?? DateTime.Now;
                        // Rapor aralığı ile kesişim kontrolü
                        if (e.StartTime < end && eEnd > start)
                        {
                            var overlapStart = e.StartTime < start ? start : e.StartTime;
                            var overlapEnd = eEnd > end ? end : eEnd;
                            if (overlapEnd > overlapStart)
                            {
                                var downtimeDuration = (overlapEnd - overlapStart).TotalHours;
                                var downtimeMinutes = Math.Round(downtimeDuration * 60);
                                machineDowntimeHours += downtimeDuration;
                                
                                // "Makine Durdu: İplik Değişimi" → "İplik Değişimi: 5dk" formatına çevir
                                var reasonText = e.Reason.Replace("Makine Durdu: ", "");
                                var formattedReason = $"{reasonText}: {downtimeMinutes}dk";
                                employeeBreakReasons.Add(formattedReason);
                            }
                        }
                    }
                }

                // Makine arızası çalışan verimliliğini etkilemez → düşmüyoruz
                var effectiveHours = Math.Max(0, totalWorkHours - personalBreakHours);
                double productivityPerHour = effectiveHours > 0 ? Math.Round(productionCount / effectiveHours, 2) : 0;
                
                // Vardiya süresi hesapla (gün sayısı * günlük vardiya saati)
                var dayCount = (end.Date - start.Date).Days + 1;
                var totalShiftHours = dailyShiftHours * dayCount;
                
                // Hedef üretimi Üretim Emirlerinden al (WorkSession'ların ProductionOrder'larından)
                var targetProduction = eSessions
                    .Where(s => s.ProductionOrderId.HasValue)
                    .Select(s => s.ProductionOrder)
                    .Where(po => po != null)
                    .Sum(po => po!.PlannedQuantity);
                
                // VERİMLİLİK HESABI (2 bileşenli)
                // 1. SÜRE VERİMLİLİĞİ = (Etkin Çalışma / Vardiya) × 100
                double timeEfficiency = totalShiftHours > 0 ? (effectiveHours / totalShiftHours) * 100.0 : 0;
                
                // 2. ÜRETİM VERİMLİLİĞİ = (Gerçek Üretim / Hedef Üretim) × 100
                double productionEfficiency = targetProduction > 0 ? ((double)productionCount / targetProduction) * 100.0 : 0;
                
                // TOPLAM VERİMLİLİK = Ortalama
                double efficiencyPercent = 0;
                if (targetProduction > 0 && totalShiftHours > 0)
                {
                    // Her iki faktör de varsa ortalama al
                    efficiencyPercent = Math.Round((timeEfficiency + productionEfficiency) / 2.0, 1);
                }
                else if (totalShiftHours > 0)
                {
                    // Sadece süre bazlı (hedef üretim yoksa)
                    efficiencyPercent = Math.Round(timeEfficiency, 1);
                }
                else if (totalWorkHours > 0)
                {
                    // Vardiya tanımlı değilse, etkin çalışma yüzdesini göster
                    efficiencyPercent = Math.Round((effectiveHours / totalWorkHours) * 100.0, 1);
                }
                
                // Sadece veri olan çalışanları ekle (kart okutmuş/çalışmış olanlar)
                if (totalWorkHours > 0 || personalBreakHours > 0 || productionCount > 0)
                {
                    result.Add(new EmployeeEfficiencyDto
                    {
                        EmployeeId = emp.Id,
                        EmployeeName = emp.Name,
                        TotalShiftHours = 0, // Vardiya süresi kaldırıldı - kafa karıştırıyor
                        TotalWorkHours = Math.Round(totalWorkHours, 2),
                        PersonalBreakHours = Math.Round(personalBreakHours, 2),
                        MachineDowntimeHours = Math.Round(machineDowntimeHours, 2), // YENİ
                        BreakReasons = employeeBreakReasons.Count > 0 ? string.Join("/", employeeBreakReasons) : "-",
                        EffectiveHours = Math.Round(effectiveHours, 2),
                        ProductionCount = productionCount,
                        ProductivityPerHour = productivityPerHour,
                        EfficiencyPercent = efficiencyPercent
                    });
                }
            }

            return Ok(result.OrderBy(r => r.EmployeeName));
        }
    }

    public class BreakdownDetailDto
    {
        public string Reason { get; set; } = "-";
        public double DurationHours { get; set; }
    }

    public class MachineEfficiencyDto
    {
        public int MachineId { get; set; }
        public string MachineName { get; set; } = string.Empty;
        public int TargetProduction { get; set; }
        public int ActualProduction { get; set; }
        public double EfficiencyPercent { get; set; }
        public double OperatingHours { get; set; }
        public double BreakdownHours { get; set; }
        public double TopluMolaHours { get; set; } // EKLENDİ
        public int DistinctEmployees { get; set; } // Toplam çalışan (rapor tarihinde)
        public int ActiveEmployees { get; set; } // YENİ: Şu anda aktif çalışan
        public List<BreakdownDetailDto> BreakdownDetails { get; set; } = new();
    }

    public class EmployeeEfficiencyDto
    {
        public int EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public double TotalShiftHours { get; set; }
        public double TotalWorkHours { get; set; }
        public double PersonalBreakHours { get; set; }
        public double MachineDowntimeHours { get; set; } // YENİ: Makine duruşları
        public string BreakReasons { get; set; } = string.Empty;
        public double EffectiveHours { get; set; }
        public int ProductionCount { get; set; }
        public double ProductivityPerHour { get; set; }
        public double EfficiencyPercent { get; set; }
    }
}


