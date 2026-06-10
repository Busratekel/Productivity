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

        // Belirli bir gün için vardiya süresini hesaplar.
        // upTo verilirse vardiya başlangıcından bu ana kadar (canlı), verilmezse tüm vardiya süresi hesaplanır.
        private double CalculateShiftNetHoursForDate(DateTime day, TimeOnly shiftStart, TimeOnly shiftEnd, List<ShiftBreak> shiftBreaks, DateTime? upTo = null)
        {
            var shiftStartDateTime = day.Date.Add(shiftStart.ToTimeSpan());
            var shiftEndDateTime = day.Date.Add(shiftEnd.ToTimeSpan());

            if (shiftEndDateTime <= shiftStartDateTime)
            {
                shiftEndDateTime = shiftEndDateTime.AddDays(1); // Gece vardiyası
            }

            var endPoint = upTo.HasValue
                ? (upTo.Value < shiftEndDateTime ? upTo.Value : shiftEndDateTime)
                : shiftEndDateTime;

            if (endPoint <= shiftStartDateTime)
            {
                return 0;
            }

            double netHours = (endPoint - shiftStartDateTime).TotalHours;

            return Math.Max(0, netHours);
        }

        private double CalculateShiftBreakHoursForDate(DateTime day, TimeOnly shiftStart, TimeOnly shiftEnd, List<ShiftBreak> shiftBreaks, DateTime? upTo = null)
        {
            var shiftStartDateTime = day.Date.Add(shiftStart.ToTimeSpan());
            var shiftEndDateTime = day.Date.Add(shiftEnd.ToTimeSpan());

            if (shiftEndDateTime <= shiftStartDateTime)
            {
                shiftEndDateTime = shiftEndDateTime.AddDays(1);
            }

            var endPoint = upTo.HasValue
                ? (upTo.Value < shiftEndDateTime ? upTo.Value : shiftEndDateTime)
                : shiftEndDateTime;

            if (endPoint <= shiftStartDateTime || shiftBreaks == null || shiftBreaks.Count == 0)
            {
                return 0;
            }

            double breakHours = 0;

            foreach (var shiftBreak in shiftBreaks.Where(sb => sb.IsActive))
            {
                var breakStartDateTime = day.Date.Add(shiftBreak.StartTime.ToTimeSpan());
                var breakEndDateTime = day.Date.Add(shiftBreak.EndTime.ToTimeSpan());

                if (breakEndDateTime <= breakStartDateTime)
                {
                    breakEndDateTime = breakEndDateTime.AddDays(1);
                }

                var overlapStart = breakStartDateTime > shiftStartDateTime ? breakStartDateTime : shiftStartDateTime;
                var overlapEnd = breakEndDateTime < endPoint ? breakEndDateTime : endPoint;

                if (overlapEnd > overlapStart)
                {
                    breakHours += (overlapEnd - overlapStart).TotalHours;
                }
            }

            return Math.Max(0, breakHours);
        }

        // Verimlilik için kullanılacak payda saatini seçer:
        // - Rapor aralığı halen devam ediyorsa: vardiya başlangıcından şimdiye kadar geçen süre
        // - Rapor aralığı tamamlanmışsa: toplam vardiya süresi
        private double ResolveEfficiencyReferenceHours(DateTime start, DateTime end, TimeOnly? shiftStart, TimeOnly? shiftEnd, List<ShiftBreak> shiftBreaks, double fallbackTotalShiftHours)
        {
            if (!shiftStart.HasValue || !shiftEnd.HasValue)
            {
                return fallbackTotalShiftHours;
            }

            var now = DateTime.Now;
            var isOngoingRange = end >= now && start <= now;
            if (!isOngoingRange)
            {
                return fallbackTotalShiftHours;
            }

            double elapsedShiftHours = 0;
            var currentDate = start.Date;
            var lastDate = now.Date;

            while (currentDate <= lastDate)
            {
                var upTo = currentDate == now.Date ? now : (DateTime?)null;
                elapsedShiftHours += CalculateShiftNetHoursForDate(currentDate, shiftStart.Value, shiftEnd.Value, shiftBreaks, upTo);
                currentDate = currentDate.AddDays(1);
            }

            return Math.Max(0, elapsedShiftHours);
        }

        private Shift? ResolveMachineShiftForDate(
            int machineId,
            DateTime day,
            List<MachineShiftAssignment> machineShiftAssignments,
            Shift? fallbackShift)
        {
            var assignment = machineShiftAssignments
                .Where(msa => msa.MachineId == machineId && msa.IsActive &&
                              msa.StartDate.Date <= day.Date && msa.EndDate.Date >= day.Date)
                .OrderByDescending(msa => msa.StartDate)
                .FirstOrDefault();

            return assignment?.Shift ?? fallbackShift;
        }

        private List<ShiftBreak> ResolveMachineBreaksForShift(
            int machineId,
            Shift? shift,
            List<MachineBreakPolicy> machineBreakPolicies)
        {
            if (shift == null)
            {
                return new List<ShiftBreak>();
            }

            return shift.ShiftBreaks
                .Where(sb => sb.IsActive)
                .ToList();
        }

        private bool IsMachineBreakIncludedInDenominator(
            int machineId,
            int shiftBreakId,
            List<MachineBreakPolicy> machineBreakPolicies)
        {
            var policy = machineBreakPolicies.FirstOrDefault(mbp =>
                mbp.MachineId == machineId &&
                mbp.ShiftBreakId == shiftBreakId &&
                mbp.IsActive);

            return policy?.IncludeInDenominator ?? true;
        }

        private double CalculateMachineShiftNetHoursForRange(
            int machineId,
            DateTime start,
            DateTime end,
            List<MachineShiftAssignment> machineShiftAssignments,
            List<MachineBreakPolicy> machineBreakPolicies,
            Shift? fallbackShift,
            DateTime? upTo = null)
        {
            double totalHours = 0;
            var currentDate = start.Date;
            var lastDate = (upTo ?? end).Date;

            while (currentDate <= lastDate)
            {
                var shift = ResolveMachineShiftForDate(machineId, currentDate, machineShiftAssignments, fallbackShift);
                if (shift != null)
                {
                    var breaks = ResolveMachineBreaksForShift(machineId, shift, machineBreakPolicies);
                    var dayUpTo = upTo.HasValue && currentDate == upTo.Value.Date ? upTo : null;
                    totalHours += CalculateShiftNetHoursForDate(currentDate, shift.StartTime, shift.EndTime, breaks, dayUpTo);
                }

                currentDate = currentDate.AddDays(1);
            }

            return Math.Max(0, totalHours);
        }

        private double CalculateMachineBreakHoursForRange(
            int machineId,
            DateTime start,
            DateTime end,
            List<MachineShiftAssignment> machineShiftAssignments,
            List<MachineBreakPolicy> machineBreakPolicies,
            Shift? fallbackShift,
            DateTime? upTo = null,
            bool excludedFromDenominatorOnly = false)
        {
            double totalHours = 0;
            var currentDate = start.Date;
            var lastDate = (upTo ?? end).Date;

            while (currentDate <= lastDate)
            {
                var shift = ResolveMachineShiftForDate(machineId, currentDate, machineShiftAssignments, fallbackShift);
                if (shift != null)
                {
                    var breaks = ResolveMachineBreaksForShift(machineId, shift, machineBreakPolicies);
                    var dayUpTo = upTo.HasValue && currentDate == upTo.Value.Date ? upTo : null;

                    if (excludedFromDenominatorOnly)
                    {
                        var excludedBreaks = breaks
                            .Where(sb => !IsMachineBreakIncludedInDenominator(machineId, sb.Id, machineBreakPolicies))
                            .ToList();
                        totalHours += CalculateShiftBreakHoursForDate(currentDate, shift.StartTime, shift.EndTime, excludedBreaks, dayUpTo);
                    }
                    else
                    {
                        totalHours += CalculateShiftBreakHoursForDate(currentDate, shift.StartTime, shift.EndTime, breaks, dayUpTo);
                    }
                }

                currentDate = currentDate.AddDays(1);
            }

            return Math.Max(0, totalHours);
        }

        private double CalculateEventHoursExcludingShiftBreaks(
            DateTime eventStart,
            DateTime eventEnd,
            DateTime reportStart,
            DateTime reportEnd,
            TimeOnly? shiftStart,
            TimeOnly? shiftEnd,
            List<ShiftBreak> shiftBreaks)
        {
            double totalHours = 0;

            if (!shiftStart.HasValue || !shiftEnd.HasValue)
            {
                var effectiveStart = eventStart < reportStart ? reportStart : eventStart;
                var effectiveEnd = eventEnd > reportEnd ? reportEnd : eventEnd;
                return Math.Max(0, (effectiveEnd - effectiveStart).TotalHours);
            }

            if (shiftBreaks == null || shiftBreaks.Count == 0)
            {
                var effectiveStart = eventStart < reportStart ? reportStart : eventStart;
                var effectiveEnd = eventEnd > reportEnd ? reportEnd : eventEnd;
                return Math.Max(0, (effectiveEnd - effectiveStart).TotalHours);
            }

            var currentDate = reportStart.Date;
            var lastDate = reportEnd.Date;

            while (currentDate <= lastDate)
            {
                var dayShiftStart = currentDate.Add(shiftStart.Value.ToTimeSpan());
                var dayShiftEnd = currentDate.Add(shiftEnd.Value.ToTimeSpan());
                if (dayShiftEnd <= dayShiftStart)
                {
                    dayShiftEnd = dayShiftEnd.AddDays(1);
                }

                var overlapStart = eventStart > dayShiftStart ? eventStart : dayShiftStart;
                var overlapEnd = eventEnd < dayShiftEnd ? eventEnd : dayShiftEnd;
                overlapStart = overlapStart < reportStart ? reportStart : overlapStart;
                overlapEnd = overlapEnd > reportEnd ? reportEnd : overlapEnd;

                if (overlapEnd > overlapStart)
                {
                    var netDayHours = (overlapEnd - overlapStart).TotalHours;

                    foreach (var shiftBreak in shiftBreaks.Where(sb => sb.IsActive))
                    {
                        var breakStart = currentDate.Add(shiftBreak.StartTime.ToTimeSpan());
                        var breakEnd = currentDate.Add(shiftBreak.EndTime.ToTimeSpan());
                        if (breakEnd <= breakStart)
                        {
                            breakEnd = breakEnd.AddDays(1);
                        }

                        var breakOverlapStart = overlapStart > breakStart ? overlapStart : breakStart;
                        var breakOverlapEnd = overlapEnd < breakEnd ? overlapEnd : breakEnd;
                        if (breakOverlapEnd > breakOverlapStart)
                        {
                            netDayHours -= (breakOverlapEnd - breakOverlapStart).TotalHours;
                        }
                    }

                    totalHours += Math.Max(0, netDayHours);
                }

                currentDate = currentDate.AddDays(1);
            }

            return Math.Max(0, totalHours);
        }

        private double ResolveMachineEfficiencyReferenceHours(
            int machineId,
            DateTime start,
            DateTime end,
            List<MachineShiftAssignment> machineShiftAssignments,
            List<MachineBreakPolicy> machineBreakPolicies,
            Shift? fallbackShift,
            double fallbackTotalShiftHours)
        {
            var now = DateTime.Now;
            var isOngoingRange = end >= now && start <= now;
            if (!isOngoingRange)
            {
                return fallbackTotalShiftHours;
            }

            return CalculateMachineShiftNetHoursForRange(
                machineId,
                start,
                end,
                machineShiftAssignments,
                machineBreakPolicies,
                fallbackShift,
                now);
        }

        private double CalculateMachineEfficiencyPercent(
            double effectiveHours,
            double referenceHours,
            DateTime start,
            DateTime end,
            int targetProduction,
            int actualProduction,
            double operatingHours,
            double breakdownHours)
        {
            const double minimumMeaningfulHours = 1.0 / 60.0;

            if (operatingHours < minimumMeaningfulHours)
            {
                return 0.0;
            }

            if (effectiveHours < minimumMeaningfulHours || referenceHours < minimumMeaningfulHours)
            {
                return 0.0;
            }

            double timeEfficiency;
            if (referenceHours > 0)
            {
                timeEfficiency = effectiveHours / referenceHours * 100.0;
            }
            else
            {
                var totalPeriodHours = (end - start).TotalHours;
                if (totalPeriodHours > 0)
                {
                    timeEfficiency = effectiveHours / totalPeriodHours * 100.0;
                }
                else if (operatingHours > 0 && breakdownHours == 0)
                {
                    return 100.0;
                }
                else
                {
                    return 0.0;
                }
            }
            return Math.Round(timeEfficiency, 1);
        }

        private (double TimeEfficiencyPercent, double ProductionEfficiencyPercent, double FinalEfficiencyPercent) CalculateEmployeeEfficiencies(
            double effectiveHours,
            double referenceHours,
            DateTime start,
            DateTime end,
            int targetProduction,
            int productionCount)
        {
            double timeEfficiencyPercent = 0.0;
            double productionEfficiencyPercent = 0.0;
            double productionEfficiencyOnly = 0.0;

            if (targetProduction > 0)
            {
                productionEfficiencyOnly = (double)productionCount / targetProduction * 100.0;
            }

            if (referenceHours > 0)
            {
                timeEfficiencyPercent = effectiveHours > 0
                    ? effectiveHours / referenceHours * 100.0
                    : 0.0;
            }
            else
            {
                var totalPeriodHours = (end - start).TotalHours;
                timeEfficiencyPercent = totalPeriodHours > 0 && effectiveHours > 0
                    ? effectiveHours / totalPeriodHours * 100.0
                    : 0.0;
            }

            if (targetProduction > 0 && productionCount > 0)
            {
                productionEfficiencyPercent = effectiveHours > 0
                    ? (timeEfficiencyPercent + productionEfficiencyOnly) / 2.0
                    : productionEfficiencyOnly;
            }
            else
            {
                productionEfficiencyPercent = 0.0;
            }

            timeEfficiencyPercent = Math.Round(timeEfficiencyPercent, 1);
            productionEfficiencyPercent = Math.Round(productionEfficiencyPercent, 1);

            double finalEfficiencyPercent = (targetProduction > 0 && productionCount > 0)
                ? productionEfficiencyPercent
                : timeEfficiencyPercent;

            return (timeEfficiencyPercent, productionEfficiencyPercent, finalEfficiencyPercent);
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

            var productionOrders = await _context.ProductionOrders
                .AsNoTracking()
                .Where(po => (po.Status == "InProgress" || po.Status == "Completed") &&
                             po.StartDate <= end && po.EndDate >= start)
                .ToListAsync();

            var plannedQuantityByOrderId = productionOrders
                .GroupBy(po => po.Id)
                .ToDictionary(g => g.Key, g => g.Sum(po => po.PlannedQuantity));

            // İlgili aralıktaki oturumlar ve olaylar
            var sessions = await _context.WorkSessions
                .AsNoTracking()
                .Where(ws => ws.StartTime < end && (ws.EndTime == null || ws.EndTime >= start))
                .Include(ws => ws.Employee)
                .ToListAsync();

            // İlgili tarih aralığına denk gelen vardiyaları bul
            var shiftsInRange = await _context.Shifts
                .AsNoTracking()
                .Include(s => s.ShiftBreaks)
                .Where(s => s.StartDate <= end && s.EndDate >= start)
                .ToListAsync();
            // Eğer hiç yoksa, eski aktif vardiya mantığına düş
            var activeShift = shiftsInRange.FirstOrDefault() ?? await _context.Shifts.AsNoTracking().Include(s => s.ShiftBreaks).FirstOrDefaultAsync(s => s.IsActive);
            TimeOnly? shiftStart = activeShift?.StartTime;
            TimeOnly? shiftEnd = activeShift?.EndTime;
            double totalBreakHours = 0;
            var shiftBreaks = activeShift?.ShiftBreaks?.ToList() ?? new List<ShiftBreak>();
            if (activeShift != null && shiftBreaks.Any())
            {
                foreach (var shiftBreak in shiftBreaks.Where(sb => sb.IsActive))
                {
                    var breakDuration = (shiftBreak.EndTime.ToTimeSpan() - shiftBreak.StartTime.ToTimeSpan()).TotalHours;
                    if (breakDuration <= 0)
                    {
                        breakDuration += 24; // Gece molası için
                    }
                    totalBreakHours += breakDuration;
                }
            }
            // Vardiya gün sayısı ve vardiya saatleri toplamı (rapor aralığı içinde)
            int shiftDays = 0;
            double totalShiftHours = 0;
            if (shiftStart.HasValue && shiftEnd.HasValue)
            {
                // TimeOnly'dan direkt saat farkını hesapla
                // Rapor aralığındaki gün sayısı
                shiftDays = (end.Date - start.Date).Days + 1;
                
                // Global vardiya için toplam süre
                var startHours = shiftStart.Value.Hour + (shiftStart.Value.Minute / 60.0);
                var endHours = shiftEnd.Value.Hour + (shiftEnd.Value.Minute / 60.0);
                var dailyShiftHours = endHours - startHours;
                if (dailyShiftHours <= 0)
                {
                    dailyShiftHours += 24;
                }
                dailyShiftHours = Math.Max(0, dailyShiftHours);
                totalShiftHours = dailyShiftHours * shiftDays;
            }
            else
            {
                // Aktif vardiya tanımlı değilse vardiya süresi 0 (verimlilik hesaplamasında kullanılmayacak)
                totalShiftHours = 0;
                shiftDays = Math.Max(1, (end.Date - start.Date).Days + 1);
            }

            var efficiencyReferenceHours = ResolveEfficiencyReferenceHours(
                start,
                end,
                shiftStart,
                shiftEnd,
                shiftBreaks,
                totalShiftHours);

            var result = new List<MachineEfficiencyDto>();

            var machineShiftAssignments = await _context.MachineShiftAssignments
                .AsNoTracking()
                .Include(msa => msa.Shift)
                    .ThenInclude(s => s.ShiftBreaks)
                .Where(msa => msa.IsActive && msa.StartDate <= end && msa.EndDate >= start)
                .ToListAsync();

            var machineBreakPolicies = await _context.MachineBreakPolicies
                .AsNoTracking()
                .Where(mbp => mbp.IsActive)
                .ToListAsync();

            // YENİ MANTIK: MachineSessions ve MachineEvents ayrı
            var machineSessions = await _context.MachineSessions
                .AsNoTracking()
                .Where(ms => ms.StartTime < end && (ms.EndTime == null || ms.EndTime >= start))
                .ToListAsync();

            var machineEvents = await _context.MachineEvents
                .AsNoTracking()
                .Where(me => me.StartTime < end && (me.EndTime == null || me.EndTime >= start))
                .ToListAsync();

            // Aktif WorkSessions'ları toplu olarak yükle (performans için)
            var activeWorkSessionsAll = await _context.WorkSessions
                .AsNoTracking()
                .Where(s => s.EndTime == null && s.IsActive && s.MachineId!.HasValue)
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
                var breakdownDetailsList = new List<BreakdownDetailDto>();

                // --- YENİ: Vardiya başlangıcı ile ilk session arasındaki süreyi "Makine Başlatılmadı" olarak ekle ---
                double extraMakineBaslatilmadiHours = 0.0;
                if (shiftStart.HasValue && shiftEnd.HasValue)
                {
                    var vardiyaBaslangic = start.Date.Add(shiftStart.Value.ToTimeSpan());
                    var vardiyaBitis = start.Date.Add(shiftEnd.Value.ToTimeSpan());
                    if (vardiyaBitis <= vardiyaBaslangic) vardiyaBitis = vardiyaBitis.AddDays(1); // Gece vardiyası
                    var ilkSession = mSessions.FirstOrDefault();
                    if (ilkSession != null && ilkSession.StartTime > vardiyaBaslangic)
                    {
                        // Vardiya başlangıcı ile ilk session arasında session yoksa, bu süreyi ekle
                        extraMakineBaslatilmadiHours = (ilkSession.StartTime - vardiyaBaslangic).TotalHours;
                        if (extraMakineBaslatilmadiHours > 0.0001)
                        {
                            // Breakdown detaylarına ekle
                            breakdownDetailsList.Add(new BreakdownDetailDto
                            {
                                Reason = "Makine Başlatılmadı",
                                DurationHours = extraMakineBaslatilmadiHours
                            });
                        }
                    }
                    else if (ilkSession == null)
                    {
                        // Hiç session yoksa, tüm vardiya süresi "Makine Başlatılmadı"
                        extraMakineBaslatilmadiHours = (vardiyaBitis - vardiyaBaslangic).TotalHours;
                        if (extraMakineBaslatilmadiHours > 0.0001)
                        {
                            breakdownDetailsList.Add(new BreakdownDetailDto
                            {
                                Reason = "Makine Başlatılmadı",
                                DurationHours = extraMakineBaslatilmadiHours
                            });
                        }
                    }
                }

                // 1. OPERATING HOURS: Sadece Aktif session'lar
                double operatingHours = 0;
                foreach (var session in mSessions)
                {
                    if (session.Status != MachineSessionStatus.Aktif) continue;
                    var relatedEvent = mEvents.FirstOrDefault(e => e.StartTime <= session.EndTime && e.EndTime >= session.StartTime);
                    if (relatedEvent != null &&
                        (relatedEvent.EventType == MachineEventType.UretimPlaniDegisikligi || relatedEvent.EventType == MachineEventType.OperatorMolasi))
                        continue; // Bu session'ı atla, verimlilik hesabına dahil etme
                    var sStart = session.StartTime;
                    var sEnd = session.EndTime ?? DateTime.Now;
                    double duration = 0;
                    if (shiftStart.HasValue && shiftEnd.HasValue)
                    {
                        var dStart = start.Date;
                        var dEnd = end.Date;
                        for (var d = dStart; d <= dEnd; d = d.AddDays(1))
                        {
                            var dayShiftStart = d.Add(shiftStart.Value.ToTimeSpan());
                            var dayShiftEnd = d.Add(shiftEnd.Value.ToTimeSpan());
                            if (dayShiftEnd <= dayShiftStart) dayShiftEnd = dayShiftEnd.AddDays(1);
                            var overlapStart = sStart > dayShiftStart ? sStart : dayShiftStart;
                            var overlapEnd = sEnd < dayShiftEnd ? sEnd : dayShiftEnd;
                            overlapStart = overlapStart < start ? start : overlapStart;
                            overlapEnd = overlapEnd > end ? end : overlapEnd;
                            if (overlapEnd > overlapStart)
                            {
                                var overlapDuration = (overlapEnd - overlapStart).TotalHours;
                                duration += overlapDuration;
                                Console.WriteLine($"[OperatingHours] MachineId={session.MachineId}, SessionId={session.Id}, Start={sStart}, End={sEnd}, OverlapStart={overlapStart}, OverlapEnd={overlapEnd}, Duration={overlapDuration:F2} saat");
                            }
                        }
                    }
                    else
                    {
                        var effStart = sStart < start ? start : sStart;
                        var effEnd = sEnd > end ? end : sEnd;
                        duration = (effEnd - effStart).TotalHours;
                        Console.WriteLine($"[OperatingHours] MachineId={session.MachineId}, SessionId={session.Id}, Start={sStart}, End={sEnd}, EffStart={effStart}, EffEnd={effEnd}, Duration={duration:F2} saat");
                    }
                    if (duration > 0)
                    {
                        operatingHours += duration;
                        Console.WriteLine($"[OperatingHours] MachineId={session.MachineId}, SessionId={session.Id}, Toplam Süreye Eklendi: {duration:F2} saat");
                    }
                }

                // 2. BREAKDOWN HOURS: Sadece MachineEvents
                double breakdownHours = 0;
                foreach (var ev in mEvents)
                {
                    var evStart = ev.StartTime;
                    var evEnd = ev.EndTime ?? DateTime.Now;
                    var duration = CalculateEventHoursExcludingShiftBreaks(
                        evStart,
                        evEnd,
                        start,
                        end,
                        shiftStart,
                        shiftEnd,
                        shiftBreaks);
                    if (duration > 0) breakdownHours += duration;
                }

                // 3. BREAKDOWN DETAILS: Event Type bazlı duruş süreleri
                // VARDIYA VARSA: Sadece vardiya saatleri içindeki duruşları say
                // VARDIYA YOKSA: Tüm periyot içindeki duruşları say
                foreach (var ev in mEvents)
                {
                    var evStart = ev.StartTime;
                    var evEnd = ev.EndTime ?? DateTime.Now;
                    var duration = CalculateEventHoursExcludingShiftBreaks(
                        evStart,
                        evEnd,
                        start,
                        end,
                        shiftStart,
                        shiftEnd,
                        shiftBreaks);
                    if (duration > 0.0001)
                    {
                        string reason = ev.EventType switch
                        {
                            MachineEventType.Arıza => "Makine Arızası",
                            MachineEventType.İplikDeğişimi => "İplik Değişimi",
                            MachineEventType.OperatorMolasi => "Operatör Molası",
                            MachineEventType.UretimPlaniDegisikligi => "Üretim Planı Değişikliği",
                            MachineEventType.Tanımsız => "Tanımsız Duruş",
                            MachineEventType.UrunDegisimi => "Ürün Değişimi",
                            MachineEventType.Tikanma => "Tıkanma",
                            MachineEventType.ElyafSarma => "Elyaf Sarma",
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

                var machineTotalShiftHours = CalculateMachineShiftNetHoursForRange(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    activeShift);

                var machineBreaksUpTo = end.Date == DateTime.Today ? DateTime.Now : (DateTime?)null;

                var machineBreakHours = CalculateMachineBreakHoursForRange(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    activeShift,
                    machineBreaksUpTo);

                var machineExcludedBreakHours = CalculateMachineBreakHoursForRange(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    activeShift,
                    machineBreaksUpTo,
                    true);

                // 3. MakineBaşlatılmadıHours 
                // Makine bazında makine başlatılamadı süresi hesapla (MachineSession üzerinden)
                var makineBaslatilmadiByMachine = machineSessions
                    .Where(ms => ms.Status == MachineSessionStatus.MakineBaşlatılmadı)
                    .GroupBy(ms => ms.MachineId)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Sum(ms => {
                            double total = 0;
                            var sessionStart = ms.StartTime;
                            var sessionEnd = ms.EndTime ?? DateTime.Now;
                            var dStart = start.Date;
                            var dEnd = end.Date;
                            if (!shiftStart.HasValue || !shiftEnd.HasValue) return 0;
                            for (var d = dStart; d <= dEnd; d = d.AddDays(1))
                            {
                                var dayShiftStart = d.Add(shiftStart.Value.ToTimeSpan());
                                var dayShiftEnd = d.Add(shiftEnd.Value.ToTimeSpan());
                                if (dayShiftEnd <= dayShiftStart) dayShiftEnd = dayShiftEnd.AddDays(1);
                                // Clamp session to shift window
                                var effStart = sessionStart > dayShiftStart ? sessionStart : dayShiftStart;
                                var effEnd = sessionEnd < dayShiftEnd ? sessionEnd : dayShiftEnd;
                                // Eğer EndTime null ve effEnd gün mesai bitişinden sonra ise, effEnd = dayShiftEnd;
                                if (ms.EndTime == null && effEnd > dayShiftEnd) effEnd = dayShiftEnd;
                                // Clamp to report range
                                effStart = effStart < start ? start : effStart;
                                effEnd = effEnd > end ? end : effEnd;
                                if (effEnd > effStart)
                                    total += (effEnd - effStart).TotalHours;
                            }
                            return total;
                        })
                    );
                    
                var makineBaslatilmadiHours = makineBaslatilmadiByMachine.ContainsKey(m.Id) ? makineBaslatilmadiByMachine[m.Id] : 0.0;
                // Toplam makine başlatılmadı süresine vardiya başı ile ilk session arası da eklenir
                makineBaslatilmadiHours += extraMakineBaslatilmadiHours;
                Console.WriteLine($" MachineId={m.Id}, SessionId={m.Id}, Makine Başlatılmadı Süresi: {makineBaslatilmadiHours:F2} saat (ekstra: {extraMakineBaslatilmadiHours:F2})");
                // Makine Başlatılmadı dilimini sadece MachineSessions üzerinden breakdownDetails'a ekle (ekstra süre zaten yukarıda eklendi)
                if (makineBaslatilmadiHours > 0)
                {
                    breakdownDetails.Add(new BreakdownDetailDto
                    {
                        Reason = "Makine Başlatılmadı",
                        DurationHours = makineBaslatilmadiHours
                    });
                }
                // ProductionOrders zaten tarih filtresi ile yüklenmiş (StartDate <= end && EndDate >= start)
                int targetProduction = productionOrders
                    .Where(po => po.MachineId == m.Id)
                    .Sum(po => po.PlannedQuantity);

                if (targetProduction == 0)
                {
                    var machineOrderIds = sessions
                        .Where(s => s.MachineId == m.Id && s.ProductionOrderId.HasValue)
                        .Select(s => s.ProductionOrderId!.Value)
                        .Distinct();
                    targetProduction = machineOrderIds.Sum(orderId =>
                        plannedQuantityByOrderId.TryGetValue(orderId, out var qty) ? qty : 0);
                }

                // Gerçek üretim: WorkSessions'lardan (tarih aralığında olanlar)
                // ProductionOrderId'ye göre de filtrele
                int actualProduction = sessions
                    .Where(s => s.MachineId == m.Id && 
                           s.ProductionCount.HasValue && 
                           s.ProductionCount.Value > 0)
                    .Sum(s => s.ProductionCount ?? 0);
                
                // Eğer ProductionCount yoksa, ProductionOrders'dan ActualQuantity'yi al
                // ProductionOrders zaten tarih filtresi ile yüklenmiş
                if (actualProduction == 0)
                {
                    actualProduction = productionOrders
                        .Where(po => po.MachineId == m.Id)
                        .Sum(po => po.ActualQuantity);
                }

                // ========================================================================

                // Boş süre (breakdownHours) net vardiya süresini aşmamalı
                if (totalShiftHours > 0)
                {
                    // VARDIYA VARSA: Boş süre net vardiya süresini aşamaz
                    breakdownHours = Math.Min(breakdownHours, totalShiftHours);
                }
                else
                {
                    // VARDIYA YOKSA: Boş süre toplam periyot süresini aşamaz
                    var totalPeriodHours = (end - start).TotalHours;
                    breakdownHours = Math.Min(breakdownHours, totalPeriodHours);
                }
                // Gerçek çalışan sayısı: sadece bu makinede çalışan çalışanlar (WorkSessions'dan)
                // Tarih aralığında bu makinede çalışmış tüm çalışanları say
                var actualEmployeeCount = sessions
                    .Where(s => s.MachineId.HasValue && s.MachineId.Value == m.Id)
                    .Select(s => s.EmployeeId)
                    .Distinct()
                    .Count();

                // Aktif çalışan sayısı: Şu anda bu makinede çalışan (EndTime=null ve IsActive=true)
                var activeEmployeeCount = activeEmployeeCountMap.ContainsKey(m.Id) ? activeEmployeeCountMap[m.Id] : 0;

                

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
                
                //------------------------------------------------------------------------------------------------------------------
                
                //2. ÜRETİM VERİMLİLİĞİ = (Gerçek Üretim / Hedef Üretim) × 100
                double productionEfficiency = targetProduction > 0 ? (double)actualProduction / targetProduction * 100.0 : 0;
                double capacityUtilizationPercent = targetProduction > 0
                    ? Math.Round((double)actualProduction / targetProduction * 100.0, 1)
                    : 0.0;
                
                // KULLANILABILIRLIK HESAPLAMA
                // R = Çalışma - Duruş
                // Çalışma: active session süreleri
                // Duruş: machine event'leri + makine başlatılmadı + "mola dahil değil" olan molalar
                var effectiveHours = Math.Max(0, operatingHours - breakdownHours - makineBaslatilmadiHours - machineExcludedBreakHours);

                var machineEfficiencyReferenceHours = ResolveMachineEfficiencyReferenceHours(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    activeShift,
                    machineTotalShiftHours);

                var currentEfficiencyPercent = CalculateMachineEfficiencyPercent(
                    effectiveHours,
                    machineEfficiencyReferenceHours,
                    start,
                    end,
                    targetProduction,
                    actualProduction,
                    operatingHours,
                    breakdownHours);

                var fullShiftEfficiencyPercent = CalculateMachineEfficiencyPercent(
                    effectiveHours,
                    machineTotalShiftHours,
                    start,
                    end,
                    targetProduction,
                    actualProduction,
                    operatingHours,
                    breakdownHours);

                var efficiencyPercent = currentEfficiencyPercent;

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
                        CurrentEfficiencyPercent = currentEfficiencyPercent,
                        FullShiftEfficiencyPercent = fullShiftEfficiencyPercent,
                        EffectiveHours = Math.Round(effectiveHours, 2),
                        OperatingHours = Math.Round(operatingHours, 2),
                        BreakdownHours = Math.Round(breakdownHours, 2),
                        BreakHours = Math.Round(machineBreakHours, 2),
                        ExcludedBreakHours = Math.Round(machineExcludedBreakHours, 2),
                        TotalShiftHours = Math.Round(machineTotalShiftHours, 2), // Makine bazlı vardiya süresi
                        DistinctEmployees = actualEmployeeCount, // Toplam çalışan (rapor tarihinde)
                        ActiveEmployees = activeEmployeeCount,
                        BreakdownDetails = breakdownDetails,
                        CapacityUtilizationPercent = capacityUtilizationPercent,
                        MakineBaslatilmadiHours = makineBaslatilmadiHours,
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

            var employeeProductionOrders = await _context.ProductionOrders
                .AsNoTracking()
                .Where(po => po.Status != "Cancelled" &&
                             po.StartDate <= end &&
                             po.EndDate >= start)
                .ToListAsync();

            var plannedQuantityByOrderId = employeeProductionOrders
                .GroupBy(po => po.Id)
                .ToDictionary(g => g.Key, g => g.Sum(po => po.PlannedQuantity));

            var sessions = await _context.WorkSessions
                .AsNoTracking()
                .Where(ws => ws.StartTime < end && (ws.EndTime == null || ws.EndTime >= start))
                .Include(ws => ws.ProductionOrder)
                .ToListAsync();

            var distinctEmployeesPerOrder = sessions
                .Where(s => s.ProductionOrderId.HasValue)
                .GroupBy(s => s.ProductionOrderId!.Value)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => x.EmployeeId).Distinct().Count()
                );

            // WorkerEvents: Rapor aralığı ile kesişen tüm eventleri al
            var workerEvents = await _context.WorkerEvents
                .AsNoTracking()
                .Where(we => we.StartTime < end && (we.EndTime == null || we.EndTime >= start))
                .ToListAsync();

            var machineEvents = await _context.MachineEvents
                .AsNoTracking()
                .Where(me => me.StartTime < end && (me.EndTime == null || me.EndTime >= start))
                .ToListAsync();

            // Aktif vardiya penceresi (çalışan verimliliği vardiya saatine göre hesaplanır)
            var shiftsInRange = await _context.Shifts
                .AsNoTracking()
                .Include(s => s.ShiftBreaks)
                .Where(s => s.StartDate <= end && s.EndDate >= start)
                .ToListAsync();
            var activeShift = shiftsInRange.FirstOrDefault() ?? await _context.Shifts.AsNoTracking().Include(s => s.ShiftBreaks).FirstOrDefaultAsync(s => s.IsActive);
            TimeOnly? shiftStart = activeShift?.StartTime;
            TimeOnly? shiftEnd = activeShift?.EndTime;
            double dailyShiftHours = 0;
            var shiftBreaks = activeShift?.ShiftBreaks?.ToList() ?? new List<ShiftBreak>();
            // Vardiya gün sayısı ve vardiya saatleri toplamı (rapor aralığı içinde)
            int shiftDays = 0;
            double totalShiftHours = 0;
            if (shiftStart.HasValue && shiftEnd.HasValue)
            {
                // TimeOnly'dan direkt saat farkını hesapla
                var startHours = shiftStart.Value.Hour + (shiftStart.Value.Minute / 60.0);
                var endHours = shiftEnd.Value.Hour + (shiftEnd.Value.Minute / 60.0);
                dailyShiftHours = endHours - startHours;
                
                // Gece vardiyası (ör. 23:00-07:00) için 24 saat ekle
                if (dailyShiftHours <= 0)
                {
                    dailyShiftHours += 24;
                }

                // Vardiya süresi sabit payda olarak kullanılır; mola süresi ayrıca düşülmez.
                dailyShiftHours = Math.Max(0, dailyShiftHours);

                // Rapor aralığındaki gün sayısı
                shiftDays = (end.Date - start.Date).Days + 1;

                // Toplam vardiya süresi = Günlük vardiya × Gün sayısı
                totalShiftHours = dailyShiftHours * shiftDays;
            }
            else
            {
                // Aktif vardiya tanımlı değilse vardiya süresi 0 (verimlilik hesaplamasında kullanılmayacak)
                totalShiftHours = 0;
                shiftDays = Math.Max(1, (end.Date - start.Date).Days + 1);
            }

            var efficiencyReferenceHours = ResolveEfficiencyReferenceHours(
                start,
                end,
                shiftStart,
                shiftEnd,
                shiftBreaks,
                totalShiftHours);

            var result = new List<EmployeeEfficiencyDto>();
            var machineIdToDistinctEmployeeCount = sessions
                .Where(s => s.MachineId.HasValue) // null olmayan MachineId'leri filtrele
                .GroupBy(s => s.MachineId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(x => x.EmployeeId).Distinct().Count());

            foreach (var emp in employees)
            {
                var eSessions = sessions.Where(s => s.EmployeeId == emp.Id).ToList();

                // Çalışanın vardiya/gün içindeki tüm WorkSession sürelerinin toplamı (molalar/duruşlar hariç, sadece oturum süreleri)
                double workSessionTotalHours = 0;
                foreach (var ws in eSessions)
                {
                    var wsEnd = ws.EndTime ?? (DateTime.Now < end ? DateTime.Now : end);
                    if (wsEnd <= start) continue;
                    var wsStartClamped = ws.StartTime < start ? start : ws.StartTime;
                    var wsEndClamped = wsEnd > end ? end : wsEnd;
                    if (wsEndClamped <= wsStartClamped) continue;
                    workSessionTotalHours += (wsEndClamped - wsStartClamped).TotalHours;
                }

                // DateTime? firstSessionStartTime = eSessions
                //     .Where(ws => (ws.EndTime ?? (DateTime.Now < end ? DateTime.Now : end)) > start)
                //     .OrderBy(ws => ws.StartTime)
                //     .Select(ws => ws.StartTime)
                //     .FirstOrDefault();

                // Toplam çalışma saati (oturumlar)
                double totalWorkHours = 0;
                int productionCount = 0;
                double expectedProduction = 0;
                var breakReasonDetails = new List<BreakReasonDetailDto>();
                var machineDowntimeDetails = new List<BreakReasonDetailDto>(); // Makine duruşları için ayrı liste

                // Önce tüm kişisel molaları topla (WorkSession hesaplamasında çıkarılması için)
                var employeePersonalBreaks = workerEvents
                    .Where(w => w.EmployeeId == emp.Id && 
                           (w.EventType == WorkerEventType.KişiselMola || w.EventType == WorkerEventType.İhtiyaçMolası))
                    .ToList();

                foreach (var s in eSessions)
                {
                    var sessionEnd = s.EndTime ?? (DateTime.Now < end ? DateTime.Now : end);
                    if (sessionEnd <= start) continue;

                    var sessionStartClamped = s.StartTime < start ? start : s.StartTime;
                    var sessionEndClamped = sessionEnd > end ? end : sessionEnd;
                    if (sessionEndClamped <= sessionStartClamped) continue;

                    var sessionTotalOverlapHours = (sessionEndClamped - sessionStartClamped).TotalHours;
                    double shiftOverlapHours = 0;

                    // Session içindeki kişisel mola sürelerini çıkar
                    double sessionBreakHours = 0;
                    foreach (var breakEvent in employeePersonalBreaks)
                    {
                        var breakEnd = breakEvent.EndTime ?? (DateTime.Now < end ? DateTime.Now : end);
                        // Mola ile session kesişimi
                        if (breakEvent.StartTime < sessionEndClamped && breakEnd > sessionStartClamped)
                        {
                            var breakOverlapStart = breakEvent.StartTime > sessionStartClamped ? breakEvent.StartTime : sessionStartClamped;
                            var breakOverlapEnd = breakEnd < sessionEndClamped ? breakEnd : sessionEndClamped;
                            if (breakOverlapEnd > breakOverlapStart)
                            {
                                sessionBreakHours += (breakOverlapEnd - breakOverlapStart).TotalHours;
                            }
                        }
                    }

                    if (shiftStart.HasValue && shiftEnd.HasValue)
                    {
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

                            var ovStart = sessionStartClamped > dayShiftStart ? sessionStartClamped : dayShiftStart;
                            var ovEnd = sessionEndClamped < dayShiftEnd ? sessionEndClamped : dayShiftEnd;

                            if (ovEnd > ovStart)
                            {
                                var overlapHours = (ovEnd - ovStart).TotalHours;
                                shiftOverlapHours += overlapHours;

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
                                    expectedProduction += effectiveExpectedHours * (targetPerHour / concurrent);
                                }
                            }
                        }
                    }

                    var hoursToAdd = shiftOverlapHours > 0 ? shiftOverlapHours : sessionTotalOverlapHours;
                    // Toplam çalışma süresine session süresini ekle (mola dahil)
                    totalWorkHours += hoursToAdd;

                    if (s.EndTime != null && s.ProductionCount.HasValue)
                    {
                        productionCount += s.ProductionCount.Value;
                    }
                }

                // Kişisel molalar (çalışan verimliliğinden düş)
                // VARDIYA VARSA: Sadece vardiya saatleri içindeki molaları say
                // VARDIYA YOKSA: Rapor aralığı ile kesişen tüm molaları say
                double personalBreakHours = 0; // Sadece kişisel molalar (verimlilik hesaplaması için)
                double machineDowntimeHoursRaw = 0; // Makine duruşları (verimlilik hesaplaması için, yuvarlanmamış)
                double totalBreakHoursForDisplay = 0; // Toplam mola süresi (gösterim için: kişisel + makine duruşu)
                
                foreach (var e in workerEvents.Where(w => w.EmployeeId == emp.Id))
                {
                    if (e.EventType == WorkerEventType.KişiselMola || e.EventType == WorkerEventType.İhtiyaçMolası)
                    {
                        var eEnd = e.EndTime ?? (DateTime.Now < end ? DateTime.Now : end);
                        double totalMolaHours = 0;
                        double displayMolaSuresi = 0;
                        if (shiftStart.HasValue && shiftEnd.HasValue)
                        {
                            var dStart = start.Date;
                            var dEnd = end.Date;
                            for (var d = dStart; d <= dEnd; d = d.AddDays(1))
                            {
                                var dayShiftStart = d.Add(shiftStart.Value.ToTimeSpan());
                                var dayShiftEnd = d.Add(shiftEnd.Value.ToTimeSpan());
                                if (dayShiftEnd <= dayShiftStart)
                                {
                                    dayShiftEnd = dayShiftEnd.AddDays(1); // Gece vardiyası
                                }
                                // Event ile vardiya kesişimi
                                var overlapStart = e.StartTime > dayShiftStart ? e.StartTime : dayShiftStart;
                                var overlapEnd = eEnd < dayShiftEnd ? eEnd : dayShiftEnd;
                                // Rapor aralığı ile de kesişim kontrolü
                                overlapStart = overlapStart < start ? start : overlapStart;
                                overlapEnd = overlapEnd > end ? end : overlapEnd;
                                if (overlapEnd > overlapStart)
                                {
                                    var overlapHours = (overlapEnd - overlapStart).TotalHours;
                                    totalMolaHours += overlapHours;
                                    displayMolaSuresi += overlapHours;
                                }
                            }
                        }
                        else
                        {
                            // Vardiya yoksa, rapor aralığı ile kesişim
                            var overlapStart = e.StartTime < start ? start : e.StartTime;
                            var overlapEnd = eEnd > end ? end : eEnd;
                            if (overlapEnd > overlapStart)
                            {
                                var overlapHours = (overlapEnd - overlapStart).TotalHours;
                                totalMolaHours += overlapHours;
                                displayMolaSuresi += overlapHours;
                            }
                        }
                        // Verimlilik hesaplaması için ekle
                        if (totalMolaHours > 0)
                        {
                            personalBreakHours += totalMolaHours;
                        }
                        // Gösterim için: Sadece displayMolaSuresi > 0 ise ekle
                        if (displayMolaSuresi > 0)
                        {
                            var reasonText = !string.IsNullOrEmpty(e.Reason)
                                ? e.Reason
                                : (e.EventType == WorkerEventType.KişiselMola ? "Kişisel Mola" : "İhtiyaç Molası");
                            var breakMinutesRaw = displayMolaSuresi * 60.0;
                            var breakMinutesRounded = Math.Round(breakMinutesRaw);
                            var breakHoursFromRounded = breakMinutesRounded / 60.0;
                            totalBreakHoursForDisplay += breakHoursFromRounded;
                            breakReasonDetails.Add(new BreakReasonDetailDto { Label = reasonText, Minutes = breakMinutesRounded });
                            Console.WriteLine($"[BreakAdd] {emp.Name} -> {reasonText}: {breakMinutesRaw:F2} dk -> {breakMinutesRounded} dk (display={displayMolaSuresi:F3}h)");
                        }
                    }
                    // YENİ: Makine duruşları (Reason'da "Makine Durdu:" olanlar)
                    else if (e.Reason != null && e.Reason.StartsWith("Makine Durdu"))
                    {
                        // WorkerEvent'in StartTime ve EndTime'ından direkt duruş süresini hesapla
                        var eEnd = e.EndTime ?? (DateTime.Now < end ? DateTime.Now : end); // EndTime null ise şu anki zamanı veya rapor bitiş zamanını kullan
                        
                        // Gösterim için: Rapor aralığı ile kesişim süresini hesapla
                        double displayDowntimeDuration = 0;
                        if (e.StartTime < end && eEnd > start)
                        {
                            var overlapStart = e.StartTime < start ? start : e.StartTime;
                            var overlapEnd = eEnd > end ? end : eEnd;
                            if (overlapEnd > overlapStart)
                            {
                                displayDowntimeDuration = (overlapEnd - overlapStart).TotalHours;
                            }
                        }
                        
                        // Eğer kesişim yoksa veya 0 ise, direkt duruş süresini kullan (rapor aralığı içinde)
                        if (displayDowntimeDuration <= 0)
                        {
                            var toplamDowntimeSuresi = (eEnd - e.StartTime).TotalHours;
                            // Sadece rapor aralığı içindeyse kullan
                            if (e.StartTime >= start && e.StartTime < end)
                            {
                                displayDowntimeDuration = Math.Min(toplamDowntimeSuresi, (end - e.StartTime).TotalHours);
                            }
                        }
                        
                        // Gösterim için: Sadece displayDowntimeDuration > 0 ise ekle
                        if (displayDowntimeDuration > 0)
                        {
                            var downtimeMinutesRaw = displayDowntimeDuration * 60.0;
                            // Frontend ile uyumlu olması için tam sayıya yuvarla (frontend Math.round kullanıyor)
                            var downtimeMinutesRounded = Math.Round(downtimeMinutesRaw);
                            // Toplamı yuvarlanmış dakika değerinden hesapla (tutarlılık için)
                            var downtimeHoursFromRounded = downtimeMinutesRounded / 60.0;
                            totalBreakHoursForDisplay += downtimeHoursFromRounded;
                            machineDowntimeHoursRaw += displayDowntimeDuration; // Verimlilik hesaplaması için orijinal değeri kullan (yuvarlanmamış)
                            
                            var reasonText = e.Reason.Replace("Makine Durdu: ", "");
                            var machineDowntimeDetail = new BreakReasonDetailDto { Label = reasonText, Minutes = downtimeMinutesRounded };
                            breakReasonDetails.Add(machineDowntimeDetail); // Toplam mola listesine de ekle
                            machineDowntimeDetails.Add(machineDowntimeDetail); // Makine duruşu listesine de ekle
                            Console.WriteLine($"[BreakAdd] {emp.Name} -> {reasonText}: {downtimeMinutesRaw:F2} dk -> {downtimeMinutesRounded} dk (makine, display={displayDowntimeDuration:F3}h)");
                        }
                    }
                }

            // Eğer hâlâ mola detayı oluşmadıysa, WorkerEvents tablosundan yeniden türet
            if (breakReasonDetails.Count == 0)
            {
                var relatedEvents = workerEvents.Where(w => w.EmployeeId == emp.Id).ToList();
                foreach (var we in relatedEvents)
                {
                    bool isPersonal = we.EventType == WorkerEventType.KişiselMola || we.EventType == WorkerEventType.İhtiyaçMolası;
                    bool isMachine = !string.IsNullOrWhiteSpace(we.Reason) && we.Reason.StartsWith("Makine Durdu:");
                    if (!isPersonal && !isMachine) continue;

                    var label = !string.IsNullOrWhiteSpace(we.Reason)
                        ? we.Reason!
                        : (we.EventType == WorkerEventType.KişiselMola ? "Kişisel Mola" : "İhtiyaç Molası");
                    if (isMachine)
                    {
                        label = label.Replace("Makine Durdu: ", "");
                    }

                    // Rapor aralığı ile kesişim süresini hesapla
                    var weEnd = we.EndTime ?? (DateTime.Now < end ? DateTime.Now : end);
                    double displayDuration = 0;
                    if (we.StartTime < end && weEnd > start)
                    {
                        var overlapStart = we.StartTime < start ? start : we.StartTime;
                        var overlapEnd = weEnd > end ? end : weEnd;
                        if (overlapEnd > overlapStart)
                        {
                            displayDuration = (overlapEnd - overlapStart).TotalMinutes;
                        }
                    }
                    
                    // Eğer kesişim yoksa, direkt süreyi kullan (rapor aralığı içinde)
                    if (displayDuration <= 0)
                    {
                        var totalDuration = (weEnd - we.StartTime).TotalMinutes;
                        if (we.StartTime >= start && we.StartTime < end)
                        {
                            displayDuration = Math.Min(totalDuration, (end - we.StartTime).TotalMinutes);
                        }
                    }
                    
                    if (displayDuration <= 0.1) continue;

                    // Frontend ile uyumlu olması için tam sayıya yuvarla
                    var displayDurationRounded = Math.Round(displayDuration);
                    var displayHoursFromRounded = displayDurationRounded / 60.0;

                    var detail = new BreakReasonDetailDto
                    {
                        Label = label,
                        Minutes = displayDurationRounded
                    };
                    
                    breakReasonDetails.Add(detail);
                    
                    // Makine duruşu ise ayrı listeye de ekle
                    if (isMachine)
                    {
                        machineDowntimeDetails.Add(detail);
                        machineDowntimeHoursRaw += displayDuration / 60.0; // Verimlilik hesaplaması için orijinal değeri kullan
                    }
                    
                    totalBreakHoursForDisplay += displayHoursFromRounded;
                }
            }
                // Kişisel molaları breakReasonDetails'den hesapla (tutarlılık için)
                // breakReasonDetails içindeki kişisel molalar: Kişisel Mola ve İhtiyaç Molası
                // Makine duruşlarını (machineDowntimeDetails) hariç tut
                var personalBreakMinutesFromDetails = breakReasonDetails
                    .Where(d => !machineDowntimeDetails.Contains(d)) // Makine duruşlarını hariç tut
                    .Sum(d => d.Minutes);
                var personalBreakHoursFromDetails = personalBreakMinutesFromDetails / 60.0;
                
                // Eğer breakReasonDetails'de kişisel mola varsa, onu kullan; yoksa eski hesaplamayı kullan
                if (personalBreakMinutesFromDetails > 0)
                {
                    personalBreakHours = personalBreakHoursFromDetails;
                }
                
                // Kişisel molalar (personalBreakHours) net vardiya süresini aşmamalı
                if (totalShiftHours > 0)
                {
                    // VARDIYA VARSA: Kişisel molalar net vardiya süresini aşamaz
                    personalBreakHours = Math.Min(personalBreakHours, totalShiftHours);
                }
                else
                {
                    // VARDIYA YOKSA: Kişisel molalar toplam periyot süresini aşamaz
                    var totalPeriodHours = (end - start).TotalHours;
                    personalBreakHours = Math.Min(personalBreakHours, totalPeriodHours);
                }
                
                // NOT: Makine duruşu sırasında çalışanın başka yerde çalışıp çalışmadığını kontrol etme kaldırıldı
                // Çünkü makine duruşu ne etkin süreyi ne de verimliliği etkiler
                // Makine duruşu sadece gösterim için "Toplam Mola Süresi" ve "BreakReasonDetails" içinde yer alır
                
                // Etkin süre: Toplam çalışma - Kişisel molalar
                // ÖNEMLİ: Makine duruşu ne etkin süreyi ne de verimliliği etkiler (sadece kişisel molalar etkiler)
                // Makine duruşu sadece gösterim için "Toplam Mola Süresi" içinde yer alır
                // Makine başlatılamadı süresi de düşülmeli

                // Çalışan bazında makine başlatılamadı süresi hesapla (WorkSessionSession üzerinden)
                var makineBaslatilmadiByEmployee = sessions
                    .Where(ws => ws.Status == WorkSessionStatus.MakineBaşlatılmadı)
                    .GroupBy(ws => ws.EmployeeId)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Sum(ws => {
                            double total = 0;
                            var sessionStart = ws.StartTime;
                            var sessionEnd = ws.EndTime ?? DateTime.Now;
                            var dStart = start.Date;
                            var dEnd = end.Date;
                            if (!shiftStart.HasValue || !shiftEnd.HasValue) return 0;
                            for (var d = dStart; d <= dEnd; d = d.AddDays(1))
                            {
                                var dayShiftStart = d.Add(shiftStart.Value.ToTimeSpan());
                                var dayShiftEnd = d.Add(shiftEnd.Value.ToTimeSpan());
                                if (dayShiftEnd <= dayShiftStart) dayShiftEnd = dayShiftEnd.AddDays(1);
                                // Clamp session to shift window
                                var effStart = sessionStart > dayShiftStart ? sessionStart : dayShiftStart;
                                var effEnd = sessionEnd < dayShiftEnd ? sessionEnd : dayShiftEnd;
                                // Eğer EndTime null ve effEnd gün mesai bitişinden sonra ise, effEnd = dayShiftEnd;
                                if (ws.EndTime == null && effEnd > dayShiftEnd) effEnd = dayShiftEnd;
                                // Clamp to report range
                                effStart = effStart < start ? start : effStart;
                                effEnd = effEnd > end ? end : effEnd;
                                if (effEnd > effStart)
                                    total += (effEnd - effStart).TotalHours;
                            }
                            return total;
                        })
                    );
                var makineBaslatilmadiHours = makineBaslatilmadiByEmployee.ContainsKey(emp.Id) ? makineBaslatilmadiByEmployee[emp.Id] : 0.0;

                // Verimlilik hesaplaması için: Kişisel molalar ve makine başlatılamadı çıkarılır
                // Etkin süre: Sadece aktif çalışma (work session) sürelerinden kişisel molalar çıkarılır
                var effectiveHours = Math.Max(0, totalWorkHours - (makineBaslatilmadiHours + personalBreakHours + machineDowntimeHoursRaw));
                var idleHours = Math.Max(0, totalShiftHours - effectiveHours);

                double productivityPerHour = effectiveHours > 0 ? Math.Round(productionCount / effectiveHours, 2) : 0;

                
                // Hedef üretimi Üretim Emirlerinden al (WorkSession'ların ProductionOrder'larından)
                var employeeOrderIds = eSessions
                    .Where(s => s.ProductionOrderId.HasValue)
                    .Select(s => s.ProductionOrderId!.Value)
                    .Distinct()
                    .ToList();

                var targetProduction = employeeOrderIds.Sum(orderId =>
                    plannedQuantityByOrderId.TryGetValue(orderId, out var qty) ? qty : 0);

                var plannedEmployeeSum = employeeOrderIds.Sum(orderId =>
                {
                    var order = employeeProductionOrders.FirstOrDefault(po => po.Id == orderId);
                    var plannedCount = order?.PlannedEmployeeCount ?? 0;
                    if (plannedCount <= 0 && distinctEmployeesPerOrder.TryGetValue(orderId, out var actualDistinct))
                    {
                        plannedCount = actualDistinct;
                    }
                    return plannedCount;
                });

                double plannedPerEmployee = 0;
                if (targetProduction > 0)
                {
                    var divisor = plannedEmployeeSum > 0 ? plannedEmployeeSum : 1;
                    plannedPerEmployee = (double)targetProduction / divisor;
                }

                double perEmployeePerformancePercent = (plannedPerEmployee > 0)
                    ? Math.Round(productionCount / plannedPerEmployee * 100.0, 1)
                    : 0.0;
                
                var currentEfficiency = CalculateEmployeeEfficiencies(
                    effectiveHours,
                    efficiencyReferenceHours,
                    start,
                    end,
                    targetProduction,
                    productionCount);

                var fullShiftEfficiency = CalculateEmployeeEfficiencies(
                    effectiveHours,
                    totalShiftHours,
                    start,
                    end,
                    targetProduction,
                    productionCount);

                double efficiencyPercent = currentEfficiency.FinalEfficiencyPercent;
                
                var plannedProductionForEmployee = targetProduction;
                var capacityUtilizationForEmployee = plannedProductionForEmployee > 0
                    ? Math.Round((double)productionCount / plannedProductionForEmployee * 100.0, 1)
                    : 0.0;

                // Sadece veri olan çalışanları ekle (kart okutmuş/çalışmış olanlar)
                if (totalWorkHours > 0 || personalBreakHours > 0 || productionCount > 0 || eSessions.Count > 0)
                {
                    // Toplam mola süresini breakReasonDetails'deki dakika değerlerinin toplamından hesapla
                    // Bu şekilde frontend'de gösterilen toplam, bireysel mola sürelerinin toplamıyla eşleşir
                    var totalBreakMinutesFromDetails = breakReasonDetails.Sum(d => d.Minutes);
                    var totalBreakHoursFromDetails = totalBreakMinutesFromDetails / 60.0;
                    
                    // Makine duruşu dakika değerlerini de breakReasonDetails'den hesapla (yuvarlama tutarlılığı için)
                    var machineDowntimeMinutesFromDetails = machineDowntimeDetails.Sum(d => d.Minutes);
                    var machineDowntimeHoursFromDetails = machineDowntimeMinutesFromDetails / 60.0;
                    
                    // Eğer breakReasonDetails boşsa, orijinal değerleri kullan
                    var finalTotalBreakHours = breakReasonDetails.Count > 0 
                        ? totalBreakHoursFromDetails 
                        : totalBreakHoursForDisplay;
                    
                    var finalMachineDowntimeHours = machineDowntimeDetails.Count > 0
                        ? machineDowntimeHoursFromDetails
                        : machineDowntimeHoursRaw;
                    
                    var breakReasonStr = breakReasonDetails.Count > 0 
                        ? string.Join("/", breakReasonDetails.Select(d => $"{d.Label}: {d.Minutes}dk"))
                        : "-";
          
                    result.Add(new EmployeeEfficiencyDto
                    {
                        EmployeeId = emp.Id,
                        EmployeeName = emp.Name,
                        TotalShiftHours = Math.Round(totalShiftHours, 2), // Vardiya süresi
                        TotalWorkHours = Math.Round(totalWorkHours, 2),
                        WorkSessionTotalHours = Math.Round(workSessionTotalHours, 2), // Tüm WorkSession sürelerinin toplamı
                        PersonalBreakHours = Math.Round(personalBreakHours, 2), // Sadece kişisel molalar (hesaplamalar için)
                        TotalBreakHoursForDisplay = Math.Round(finalTotalBreakHours, 2), // Kişisel + makine duruşu (gösterim için)
                        MachineDowntimeHours = Math.Round(finalMachineDowntimeHours, 2), // Makine duruşu (breakReasonDetails'den hesaplanmış, tutarlılık için)
                        //FirstSessionStartTime = firstSessionStartTime,
                        BreakReasons = breakReasonStr,
                        BreakReasonDetails = breakReasonDetails,
                        EffectiveHours = Math.Round(effectiveHours, 2),
                        ProductionCount = productionCount,
                        ProductivityPerHour = productivityPerHour,
                        EfficiencyPercent = efficiencyPercent, // Üretim varsa üretim verimliliği, yoksa süre verimliliği
                        CurrentEfficiencyPercent = currentEfficiency.FinalEfficiencyPercent,
                        FullShiftEfficiencyPercent = fullShiftEfficiency.FinalEfficiencyPercent,
                        PlannedProduction = plannedProductionForEmployee,
                        CapacityUtilizationPercent = capacityUtilizationForEmployee,
                        PlannedProductionPerEmployee = Math.Round(plannedPerEmployee, 2),
                        PerEmployeePerformancePercent = perEmployeePerformancePercent,
                        MakineBaslatilmadiHours = makineBaslatilmadiHours, // Makine başlatılmadı süresi (breakReasonDetails'den "Makine Başlatılmadı" olanların toplam süresi)
                        IdleHours = Math.Round(idleHours, 2) // Boş Süre (Vardiya)
                           
                    });
                }
            }

            return Ok(result.OrderBy(r => r.EmployeeName));
        }

     // GET: api/reports/machine-status/{machineId}
    [HttpGet("machine-status/{machineId}")]
    public async Task<ActionResult<object>> GetMachineStatus(int machineId)
    {
        var now = DateTime.Now;
        var machine = await _context.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Id == machineId);
        if (machine == null) return NotFound();

        // Son MachineSession (çalışıyor mu?)
        var lastSession = await _context.MachineSessions
            .Where(ms => ms.MachineId == machineId)
            .OrderByDescending(ms => ms.StartTime)
            .FirstOrDefaultAsync();

        bool isRunning = lastSession != null && lastSession.EndTime == null && lastSession.Status == MachineSessionStatus.Aktif;
        DateTime? lastStateChange = lastSession?.StartTime;
        if (!isRunning && lastSession?.EndTime != null) lastStateChange = lastSession.EndTime;

        // Son arıza veya duruş eventi (null ise bir önceki sebebi al)
        var lastFault = await _context.MachineEvents
            .Where(me => me.MachineId == machineId && me.Reason != null && me.Reason != "")
            .OrderByDescending(me => me.StartTime)
            .FirstOrDefaultAsync();
        if (lastFault == null)
        {
            lastFault = await _context.MachineEvents
                .Where(me => me.MachineId == machineId)
                .OrderByDescending(me => me.StartTime)
                .Skip(1)
                .FirstOrDefaultAsync();
        }

        // Verimlilik (örnek: son 1 saatlik OEE veya çalışma oranı)
        var oneHourAgo = now.AddHours(-1);
        var sessions = await _context.MachineSessions
            .Where(ms => ms.MachineId == machineId && ms.StartTime >= oneHourAgo)
            .ToListAsync();
        double totalWork = sessions.Where(s => s.Status == MachineSessionStatus.Aktif)
            .Sum(s => ((s.EndTime ?? now) - s.StartTime).TotalMinutes);
        double totalPeriod = 60.0;
        double efficiency = Math.Round(totalWork / totalPeriod * 100, 1);
        if (efficiency > 100) efficiency = 100;

        // Makine başlatılmadı session süresi (örnek: son açık statü 0 session)
        var notStartedSession = await _context.MachineSessions
            .Where(ms => ms.MachineId == machineId && ms.Status == MachineSessionStatus.MakineBaşlatılmadı && ms.EndTime == null)
            .OrderByDescending(ms => ms.StartTime)
            .FirstOrDefaultAsync();
        double? notStartedDuration = null;
        if (notStartedSession != null)
        {
            // Vardiya ve mola bilgilerini çek
            var shift = await _context.Shifts.AsNoTracking().Include(s => s.ShiftBreaks).FirstOrDefaultAsync(s => s.IsActive);
            TimeOnly? shiftStart = shift?.StartTime;
            TimeOnly? shiftEnd = shift?.EndTime;
            List<ShiftBreak> shiftBreaks = (shift != null && shift.ShiftBreaks != null) ? shift.ShiftBreaks.ToList() : new List<ShiftBreak>();
            var sessionStart = notStartedSession.StartTime;
            var sessionEnd = now;
            double totalMinutes = 0;
            if (shiftStart.HasValue && shiftEnd.HasValue)
            {
                var dStart = sessionStart.Date;
                var dEnd = sessionEnd.Date;
                for (var d = dStart; d <= dEnd; d = d.AddDays(1))
                {
                    var dayShiftStart = d.Add(shiftStart.Value.ToTimeSpan());
                    var dayShiftEnd = d.Add(shiftEnd.Value.ToTimeSpan());
                    if (dayShiftEnd <= dayShiftStart) dayShiftEnd = dayShiftEnd.AddDays(1);
                    var overlapStart = sessionStart > dayShiftStart ? sessionStart : dayShiftStart;
                    var overlapEnd = sessionEnd < dayShiftEnd ? sessionEnd : dayShiftEnd;
                    if (overlapEnd > overlapStart)
                    {
                        var overlapMinutes = (overlapEnd - overlapStart).TotalMinutes;
                        // Molaları çıkar
                        if (shiftBreaks.Any())
                        {
                            foreach (var sb in shiftBreaks.Where(b => b.IsActive))
                            {
                                var breakStart = d.Add(sb.StartTime.ToTimeSpan());
                                var breakEnd = d.Add(sb.EndTime.ToTimeSpan());
                                if (breakEnd <= breakStart) breakEnd = breakEnd.AddDays(1);
                                var breakOverlapStart = breakStart > overlapStart ? breakStart : overlapStart;
                                var breakOverlapEnd = breakEnd < overlapEnd ? breakEnd : overlapEnd;
                                if (breakOverlapEnd > breakOverlapStart)
                                    overlapMinutes -= (breakOverlapEnd - breakOverlapStart).TotalMinutes;
                            }
                        }
                        totalMinutes += Math.Max(0, overlapMinutes);
                    }
                }
            }
            else
            {
                totalMinutes = (sessionEnd - sessionStart).TotalMinutes;
            }
            // +2 dakika eklemek istiyorsan buraya ekle
            notStartedDuration = totalMinutes + 2;
        }

        return Ok(new {
            machineId = machine.Id,
            name = machine.Name,
            isRunning,
            lastStateChange,
            runningDurationMinutes = isRunning && lastStateChange != null ? (now - lastStateChange.Value).TotalMinutes : 0,
            stoppedDurationMinutes = !isRunning && lastStateChange != null ? (now - lastStateChange.Value).TotalMinutes : 0,
            efficiency,
            notStartedDuration,
            lastFault = lastFault == null ? null : new {
                reason = lastFault.Reason,
                startTime = lastFault.StartTime,
                durationMinutes = ((lastFault.EndTime ?? now) - lastFault.StartTime).TotalMinutes
            }
        });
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
        public double CurrentEfficiencyPercent { get; set; }
        public double FullShiftEfficiencyPercent { get; set; }
        public double EffectiveHours { get; set; }
        public double CapacityUtilizationPercent { get; set; }
        public double OperatingHours { get; set; }
        public double BreakdownHours { get; set; }
        public double BreakHours { get; set; }
        public double ExcludedBreakHours { get; set; }
        public double IdleHours { get; set; }
        public double MakineBaslatilmadiHours { get; set; } // Makine başlatılmadı süresi
        public double TotalShiftHours { get; set; } // Net vardiya süresi (mola çıkarılmış)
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
        //public DateTime? FirstSessionStartTime { get; set; }
        public double WorkSessionTotalHours { get; set; }
        public double PersonalBreakHours { get; set; }
        public double TotalBreakHoursForDisplay { get; set; }
        public double MachineDowntimeHours { get; set; } // YENİ: Makine duruşları
        public double MakineBaslatilmadiHours { get; set; } // Makine başlatılmadı süresi
        public double IdleHours { get; set; }
        public string BreakReasons { get; set; } = string.Empty;
        public List<BreakReasonDetailDto> BreakReasonDetails { get; set; } = new();
        public double EffectiveHours { get; set; }
        public int ProductionCount { get; set; }
        public double ProductivityPerHour { get; set; }
        public double EfficiencyPercent { get; set; } // Üretim varsa üretim verimliliği, yoksa süre verimliliği
        public double CurrentEfficiencyPercent { get; set; }
        public double FullShiftEfficiencyPercent { get; set; }
        public int PlannedProduction { get; set; }
        public double CapacityUtilizationPercent { get; set; }
        public double PlannedProductionPerEmployee { get; set; }
        public double PerEmployeePerformancePercent { get; set; }
    }

    public class BreakReasonDetailDto
    {
        public string Label { get; set; } = string.Empty;
        public double Minutes { get; set; }
    }
    }
}


