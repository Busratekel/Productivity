using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;
using ProductivityAPI.Services;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ReportsController : ControllerBase
    {
        private readonly ProductivityDbContext _context;
        private readonly ShiftRevisionService _shiftRevisionService;

        public ReportsController(ProductivityDbContext context, ShiftRevisionService shiftRevisionService)
        {
            _context = context;
            _shiftRevisionService = shiftRevisionService;
        }

        private static (Shift ShiftForWindow, DateTime WindowStart, DateTime WindowEnd, List<ShiftBreak> Breaks)
            ResolveShiftWindowForDay(Shift shift, DateTime day, ShiftRevisionLookup revisionLookup)
        {
            var revision = revisionLookup.Get(shift.Id, day);
            if (revision != null)
            {
                return (
                    ShiftRevisionService.AsShiftSnapshot(revision),
                    ShiftHelper.GetShiftWindow(day, revision).Start,
                    ShiftHelper.GetShiftWindow(day, revision).End,
                    ShiftRevisionService.ToShiftBreaksForPolicy(revision));
            }

            var (windowStart, windowEnd) = ShiftHelper.GetShiftWindow(day, shift);
            var breaks = shift.ShiftBreaks?.Where(sb => sb.IsActive).ToList() ?? new List<ShiftBreak>();
            return (shift, windowStart, windowEnd, breaks);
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

        private sealed class MachineShiftWindow
        {
            public Shift Shift { get; init; } = null!;
            public DateTime Start { get; init; }
            public DateTime End { get; init; }
            public List<ShiftBreak> Breaks { get; init; } = new();
        }

        private sealed class MachineWindowMetrics
        {
            public double ShiftHours { get; set; }
            public double OperatingHours { get; set; }
            public double BreakdownHours { get; set; }
            public double MakineBaslatilmadiHours { get; set; }
            public double PlannedNonWorkingBreakHours { get; set; }
            public double AvailableHours { get; set; }
            public double WorkingHours { get; set; }
            public double EffectiveHours { get; set; }
            public double EfficiencyPercent { get; set; }
            public List<BreakdownDetailDto> BreakdownDetails { get; set; } = new();
            public List<BreakdownDetailDto> NetBreakdownDetails { get; set; } = new();
        }

        // "Mola dahil değil" molaları: planlı çalışılmayan süre, yalnızca paydaydan düşülür.
        private double CalculatePlannedNonWorkingBreakHoursForWindows(
            int machineId,
            List<MachineShiftWindow> windows,
            List<MachineBreakPolicy> machineBreakPolicies)
        {
            double totalHours = 0;
            foreach (var window in windows)
            {
                foreach (var shiftBreak in window.Breaks.Where(sb => sb.IsActive && IsPlannedNonWorkingBreak(machineId, sb.Id, machineBreakPolicies)))
                {
                    var breakStart = window.Start.Date.Add(shiftBreak.StartTime.ToTimeSpan());
                    var breakEnd = window.Start.Date.Add(shiftBreak.EndTime.ToTimeSpan());
                    if (breakEnd <= breakStart)
                    {
                        breakEnd = breakEnd.AddDays(1);
                    }

                    totalHours += CalculateOverlapHours(breakStart, breakEnd, window.Start, window.End);
                }
            }

            return Math.Max(0, totalHours);
        }

        private static double CalculateUnionHoursForIntervals(List<(DateTime Start, DateTime End)> intervals)
        {
            if (intervals.Count == 0)
            {
                return 0;
            }

            intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
            var merged = new List<(DateTime Start, DateTime End)> { intervals[0] };
            for (var i = 1; i < intervals.Count; i++)
            {
                var last = merged[^1];
                if (intervals[i].Start <= last.End)
                {
                    merged[^1] = (last.Start, intervals[i].End > last.End ? intervals[i].End : last.End);
                }
                else
                {
                    merged.Add(intervals[i]);
                }
            }

            return merged.Sum(iv => (iv.End - iv.Start).TotalHours);
        }

        // Planlı mola = mola penceresinde ne çalışma ne duruş kaydı olan kalan süre (çift sayım yok).
        private static double CalculateRemainingPlanliMolaHoursForWindows(
            List<MachineShiftWindow> windows,
            List<MachineSession> mSessions,
            List<MachineEvent> mEvents,
            DateTime reportNow)
        {
            double totalHours = 0;
            foreach (var window in windows)
            {
                foreach (var shiftBreak in window.Breaks.Where(sb => sb.IsActive))
                {
                    var breakStart = window.Start.Date.Add(shiftBreak.StartTime.ToTimeSpan());
                    var breakEnd = window.Start.Date.Add(shiftBreak.EndTime.ToTimeSpan());
                    if (breakEnd <= breakStart)
                    {
                        breakEnd = breakEnd.AddDays(1);
                    }

                    var segmentStart = breakStart > window.Start ? breakStart : window.Start;
                    var segmentEnd = breakEnd < window.End ? breakEnd : window.End;
                    if (segmentEnd <= segmentStart)
                    {
                        continue;
                    }

                    var segmentEndLive = segmentEnd > reportNow ? reportNow : segmentEnd;
                    if (segmentEndLive <= segmentStart)
                    {
                        continue;
                    }

                    var breakHours = (segmentEndLive - segmentStart).TotalHours;
                    var intervals = new List<(DateTime Start, DateTime End)>();

                    foreach (var session in mSessions)
                    {
                        var sessionEnd = session.EndTime ?? reportNow;
                        var start = session.StartTime > segmentStart ? session.StartTime : segmentStart;
                        var end = sessionEnd < segmentEndLive ? sessionEnd : segmentEndLive;
                        if (end > start)
                        {
                            intervals.Add((start, end));
                        }
                    }

                    foreach (var ev in mEvents)
                    {
                        var evEnd = ev.EndTime ?? reportNow;
                        var start = ev.StartTime > segmentStart ? ev.StartTime : segmentStart;
                        var end = evEnd < segmentEndLive ? evEnd : segmentEndLive;
                        if (end > start)
                        {
                            intervals.Add((start, end));
                        }
                    }

                    var accountedHours = CalculateUnionHoursForIntervals(intervals);
                    totalHours += Math.Max(0, breakHours - accountedHours);
                }
            }

            return Math.Max(0, totalHours);
        }

        private MachineWindowMetrics CalculateMetricsForWindows(
            int machineId,
            List<MachineSession> mSessions,
            List<MachineEvent> mEvents,
            List<MachineShiftWindow> windows,
            DateTime rangeStart,
            DateTime rangeEnd,
            List<MachineBreakPolicy> machineBreakPolicies,
            DateTime reportNow)
        {
            var metrics = new MachineWindowMetrics();
            if (windows.Count == 0)
            {
                return metrics;
            }

            metrics.ShiftHours = windows.Sum(w => (w.End - w.Start).TotalHours);

            foreach (var session in mSessions)
            {
                if (session.Status != MachineSessionStatus.Aktif)
                {
                    continue;
                }

                var sStart = session.StartTime;
                var sEnd = session.EndTime ?? reportNow;
                metrics.OperatingHours += windows.Sum(window => CalculateOverlapHours(sStart, sEnd, window.Start, window.End));
            }

            var breakdownDetailsList = new List<BreakdownDetailDto>();
            var netBreakdownDetailsList = new List<BreakdownDetailDto>();
            foreach (var ev in mEvents)
            {
                var evStart = ev.StartTime;
                var evEnd = ev.EndTime ?? reportNow;
                var grossDuration = CalculateEventHoursForShiftWindows(evStart, evEnd, rangeStart, rangeEnd, windows, machineId, machineBreakPolicies, subtractPlannedBreaks: false);
                if (grossDuration <= 0)
                {
                    continue;
                }

                var netDuration = CalculateEventHoursForShiftWindows(evStart, evEnd, rangeStart, rangeEnd, windows, machineId, machineBreakPolicies, subtractPlannedBreaks: true);
                metrics.BreakdownHours += netDuration;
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
                breakdownDetailsList.Add(new BreakdownDetailDto { Reason = reason, DurationHours = grossDuration });
                if (netDuration > 0.0001)
                {
                    netBreakdownDetailsList.Add(new BreakdownDetailDto { Reason = reason, DurationHours = netDuration });
                }
            }

            metrics.PlannedNonWorkingBreakHours = CalculatePlannedNonWorkingBreakHoursForWindows(machineId, windows, machineBreakPolicies);
            var plannedBreakHours = CalculateRemainingPlanliMolaHoursForWindows(windows, mSessions, mEvents, reportNow);

            if (metrics.ShiftHours > 0)
            {
                metrics.BreakdownHours = Math.Min(metrics.BreakdownHours, metrics.ShiftHours);
                metrics.PlannedNonWorkingBreakHours = Math.Min(metrics.PlannedNonWorkingBreakHours, metrics.ShiftHours);
            }

            metrics.MakineBaslatilmadiHours = CalculateMakineBaslatilmadiHoursForWindows(
                mSessions,
                mEvents,
                windows,
                reportNow,
                metrics.OperatingHours,
                metrics.BreakdownHours);

            if (metrics.ShiftHours > 0)
            {
                metrics.MakineBaslatilmadiHours = Math.Min(metrics.MakineBaslatilmadiHours, metrics.ShiftHours);
            }

            // Verimlilik = çalışma süresi / kullanılabilir süre
            // Kullanılabilir = vardiya penceresi − planlı çalışılmayan molalar
            // Çalışma = brüt çalışma − plansız duruşlar (planlı molalar paydayı düşer, payı değil)
            metrics.WorkingHours = Math.Max(0, metrics.OperatingHours - metrics.BreakdownHours - metrics.MakineBaslatilmadiHours);
            metrics.AvailableHours = Math.Max(0, metrics.ShiftHours - metrics.PlannedNonWorkingBreakHours);
            metrics.EffectiveHours = metrics.WorkingHours;
            metrics.EfficiencyPercent = CalculateMachineEfficiencyPercent(
                metrics.WorkingHours,
                metrics.AvailableHours,
                metrics.OperatingHours);

            metrics.BreakdownDetails = breakdownDetailsList
                .GroupBy(bd => bd.Reason)
                .Select(g => new BreakdownDetailDto { Reason = g.Key, DurationHours = g.Sum(x => x.DurationHours) })
                .ToList();

            metrics.NetBreakdownDetails = netBreakdownDetailsList
                .GroupBy(bd => bd.Reason)
                .Select(g => new BreakdownDetailDto { Reason = g.Key, DurationHours = g.Sum(x => x.DurationHours) })
                .ToList();

            if (metrics.MakineBaslatilmadiHours > 0.0001)
            {
                metrics.BreakdownDetails.Add(new BreakdownDetailDto
                {
                    Reason = "Makine Başlatılmadı",
                    DurationHours = metrics.MakineBaslatilmadiHours
                });
                metrics.NetBreakdownDetails.Add(new BreakdownDetailDto
                {
                    Reason = "Makine Başlatılmadı",
                    DurationHours = metrics.MakineBaslatilmadiHours
                });
            }

            if (plannedBreakHours > 0.0001)
            {
                if (metrics.ShiftHours > 0)
                {
                    plannedBreakHours = Math.Min(plannedBreakHours, metrics.ShiftHours);
                }

                metrics.BreakdownDetails.Add(new BreakdownDetailDto
                {
                    Reason = "Planlı Mola",
                    DurationHours = plannedBreakHours
                });
            }

            return metrics;
        }

        // Drill-down için tüm atanmış vardiyaları listeler (henüz başlamamış vardiyalar dahil).
        private List<MachineShiftWindow> BuildMachineShiftBreakdownWindows(
            int machineId,
            DateTime rangeStart,
            DateTime rangeEnd,
            List<MachineShiftAssignment> machineShiftAssignments,
            List<MachineBreakPolicy> machineBreakPolicies,
            Shift? fallbackShift,
            DateTime reportNow,
            bool isLiveReport,
            ShiftRevisionLookup revisionLookup)
        {
            var windows = new List<MachineShiftWindow>();

            var lastDay = rangeEnd.Date;
            if (isLiveReport)
            {
                // Canlı raporda gece vardiyası ve çok günlü aralığın son günündeki taşmaları da listele
                lastDay = rangeEnd.Date.AddDays(1);
            }
            else if (rangeStart.Date < rangeEnd.Date)
            {
                // Geçmiş çok günlü raporda son günün gece vardiyasını da yakala
                lastDay = rangeEnd.Date.AddDays(1);
            }

            for (var day = rangeStart.Date; day <= lastDay; day = day.AddDays(1))
            {
                var shifts = ResolveMachineShiftsForDate(machineId, day, machineShiftAssignments, fallbackShift);
                foreach (var shift in shifts)
                {
                    var (shiftForWindow, windowStart, windowEnd, breaks) =
                        ResolveShiftWindowForDay(shift, day, revisionLookup);
                    if (windowEnd <= rangeStart || windowStart >= rangeEnd.AddDays(isLiveReport ? 1 : 0))
                    {
                        continue;
                    }

                    var clipStart = windowStart < rangeStart ? rangeStart : windowStart;
                    var clipEnd = windowEnd > rangeEnd ? rangeEnd : windowEnd;
                    var isFutureShift = isLiveReport && windowStart > reportNow;

                    if (isFutureShift)
                    {
                        clipStart = windowStart < rangeStart ? rangeStart : windowStart;
                        clipEnd = windowEnd > rangeEnd ? rangeEnd : windowEnd;
                    }
                    else if (isLiveReport && clipEnd > reportNow)
                    {
                        clipEnd = reportNow;
                    }

                    if (clipEnd <= clipStart)
                    {
                        continue;
                    }

                    windows.Add(new MachineShiftWindow
                    {
                        Shift = shiftForWindow,
                        Start = clipStart,
                        End = clipEnd,
                        Breaks = breaks
                    });
                }
            }

            return windows;
        }

        private List<MachineShiftEfficiencyDto> BuildMachineShiftBreakdown(
            int machineId,
            List<MachineSession> mSessions,
            List<MachineEvent> mEvents,
            DateTime start,
            DateTime end,
            List<MachineShiftAssignment> machineShiftAssignments,
            List<MachineBreakPolicy> machineBreakPolicies,
            Shift? fallbackShift,
            DateTime reportNow,
            bool isLiveReport,
            ShiftRevisionLookup revisionLookup)
        {
            var breakdownWindows = BuildMachineShiftBreakdownWindows(
                machineId,
                start,
                end,
                machineShiftAssignments,
                machineBreakPolicies,
                fallbackShift,
                reportNow,
                isLiveReport,
                revisionLookup);

            var shiftBreakdown = new List<MachineShiftEfficiencyDto>();
            foreach (var window in breakdownWindows)
            {
                if (window.End <= window.Start)
                {
                    continue;
                }

                var plannedShiftHours = Math.Round((window.End - window.Start).TotalHours, 2);
                var isFutureShift = isLiveReport && window.Start > reportNow;

                if (isFutureShift)
                {
                    shiftBreakdown.Add(new MachineShiftEfficiencyDto
                    {
                        ShiftId = window.Shift.Id,
                        ShiftName = window.Shift.Name,
                        ShiftDate = window.Start.Date,
                        WindowStart = window.Start,
                        WindowEnd = window.End,
                        ShiftHours = plannedShiftHours,
                        OperatingHours = 0,
                        BreakdownHours = 0,
                        MakineBaslatilmadiHours = 0,
                        ExcludedBreakHours = 0,
                        AvailableHours = 0,
                        EffectiveHours = 0,
                        EfficiencyPercent = 0,
                        BreakdownDetails = new List<BreakdownDetailDto>()
                    });
                    continue;
                }

                var windowMetrics = CalculateMetricsForWindows(
                    machineId,
                    mSessions,
                    mEvents,
                    new List<MachineShiftWindow> { window },
                    start,
                    end,
                    machineBreakPolicies,
                    reportNow);

                shiftBreakdown.Add(new MachineShiftEfficiencyDto
                {
                    ShiftId = window.Shift.Id,
                    ShiftName = window.Shift.Name,
                    ShiftDate = window.Start.Date,
                    WindowStart = window.Start,
                    WindowEnd = window.End,
                    ShiftHours = Math.Round(windowMetrics.ShiftHours, 2),
                    OperatingHours = Math.Round(windowMetrics.OperatingHours, 2),
                    BreakdownHours = Math.Round(windowMetrics.BreakdownHours, 2),
                    MakineBaslatilmadiHours = Math.Round(windowMetrics.MakineBaslatilmadiHours, 2),
                    ExcludedBreakHours = Math.Round(windowMetrics.PlannedNonWorkingBreakHours, 2),
                    AvailableHours = Math.Round(windowMetrics.AvailableHours, 2),
                    EffectiveHours = Math.Round(windowMetrics.EffectiveHours, 2),
                    EfficiencyPercent = windowMetrics.EfficiencyPercent,
                    BreakdownDetails = windowMetrics.BreakdownDetails,
                    NetBreakdownDetails = windowMetrics.NetBreakdownDetails
                });
            }

            return shiftBreakdown;
        }

        private static List<MachineShiftSummaryDto> BuildMachineShiftSummaries(List<MachineShiftEfficiencyDto> shiftBreakdown)
        {
            return shiftBreakdown
                .GroupBy(sb => sb.ShiftId)
                .Select(g => new MachineShiftSummaryDto
                {
                    ShiftId = g.Key,
                    ShiftName = g.First().ShiftName,
                    WindowCount = g.Count(),
                    AvgEfficiencyPercent = g.Any()
                        ? Math.Round(g.Average(x => x.EfficiencyPercent), 1)
                        : 0,
                    TotalShiftHours = Math.Round(g.Sum(x => x.ShiftHours), 2),
                    TotalOperatingHours = Math.Round(g.Sum(x => x.OperatingHours), 2),
                    TotalBreakdownHours = Math.Round(g.Sum(x => x.BreakdownHours), 2),
                    TotalMakineBaslatilmadiHours = Math.Round(g.Sum(x => x.MakineBaslatilmadiHours), 2)
                })
                .OrderBy(s => s.ShiftName)
                .ToList();
        }

        // Grafik vardiya filtresi: rapor penceresi + henüz başlamamış aktif atamalar + varsayılan vardiya
        private static List<MachineShiftSummaryDto> MergeConfiguredShiftSummaries(
            List<MachineShiftSummaryDto> fromBreakdown,
            int machineId,
            IReadOnlyList<MachineShiftAssignment> machineShiftAssignments,
            Shift? defaultShift,
            DateTime rangeStart,
            DateTime rangeEnd)
        {
            var map = fromBreakdown.ToDictionary(s => s.ShiftId, s => s);

            foreach (var msa in machineShiftAssignments
                         .Where(a => a.MachineId == machineId && a.IsActive && a.Shift != null))
            {
                if (msa.EndDate.Date < rangeStart.Date)
                    continue;

                var shift = msa.Shift!;
                if (map.ContainsKey(shift.Id))
                    continue;

                map[shift.Id] = new MachineShiftSummaryDto
                {
                    ShiftId = shift.Id,
                    ShiftName = shift.Name,
                    WindowCount = 0,
                    AvgEfficiencyPercent = 0,
                    TotalShiftHours = 0,
                    TotalOperatingHours = 0,
                    TotalBreakdownHours = 0,
                    TotalMakineBaslatilmadiHours = 0
                };
            }

            var hasAnyActiveAssignment = machineShiftAssignments.Any(a =>
                a.MachineId == machineId && a.IsActive && a.EndDate.Date >= rangeStart.Date);

            if (!hasAnyActiveAssignment && defaultShift != null && defaultShift.IsActive && !map.ContainsKey(defaultShift.Id))
            {
                map[defaultShift.Id] = new MachineShiftSummaryDto
                {
                    ShiftId = defaultShift.Id,
                    ShiftName = defaultShift.Name,
                    WindowCount = 0,
                    AvgEfficiencyPercent = 0,
                    TotalShiftHours = 0,
                    TotalOperatingHours = 0,
                    TotalBreakdownHours = 0,
                    TotalMakineBaslatilmadiHours = 0
                };
            }

            return map.Values.OrderBy(s => s.ShiftName).ToList();
        }

        private List<Shift> ResolveMachineShiftsForDate(
            int machineId,
            DateTime day,
            List<MachineShiftAssignment> machineShiftAssignments,
            Shift? fallbackShift)
        {
            var shifts = machineShiftAssignments
                .Where(msa => msa.MachineId == machineId && msa.IsActive &&
                              msa.StartDate.Date <= day.Date && msa.EndDate.Date >= day.Date &&
                              msa.Shift != null)
                .Select(msa => msa.Shift!)
                .GroupBy(s => s.Id)
                .Select(g => g.First())
                .ToList();

            if (shifts.Count > 0)
            {
                return ShiftHelper.OrderShiftsByStart(shifts);
            }

            // Makineye aktif atama varsa varsayılan vardiya kullanılmaz (atama başlamadan önce de).
            var hasAnyActiveAssignment = machineShiftAssignments.Any(msa =>
                msa.MachineId == machineId && msa.IsActive && msa.EndDate.Date >= day.Date);

            if (hasAnyActiveAssignment)
            {
                return new List<Shift>();
            }

            if (fallbackShift != null
                && fallbackShift.IsActive
                && fallbackShift.StartDate.Date <= day.Date
                && fallbackShift.EndDate.Date >= day.Date)
            {
                return new List<Shift> { fallbackShift };
            }

            return new List<Shift>();
        }

        private Shift? ResolveMachineShiftForDate(
            int machineId,
            DateTime day,
            List<MachineShiftAssignment> machineShiftAssignments,
            Shift? fallbackShift)
        {
            return ResolveMachineShiftsForDate(machineId, day, machineShiftAssignments, fallbackShift).FirstOrDefault();
        }

        private List<MachineShiftWindow> BuildMachineShiftWindows(
            int machineId,
            DateTime rangeStart,
            DateTime rangeEnd,
            List<MachineShiftAssignment> machineShiftAssignments,
            List<MachineBreakPolicy> machineBreakPolicies,
            Shift? fallbackShift,
            DateTime? upTo,
            bool liveCurrentShiftOnly,
            ShiftRevisionLookup revisionLookup)
        {
            var windows = new List<MachineShiftWindow>();
            var now = DateTime.Now;
            var effectiveUpTo = upTo ?? rangeEnd;

            for (var day = rangeStart.Date; day <= rangeEnd.Date; day = day.AddDays(1))
            {
                var shifts = ResolveMachineShiftsForDate(machineId, day, machineShiftAssignments, fallbackShift);
                if (shifts.Count == 0)
                {
                    continue;
                }

                if (liveCurrentShiftOnly && day == now.Date)
                {
                    var currentShift = ShiftHelper.ResolveShiftAt(now, shifts, revisionLookup);
                    if (currentShift == null)
                    {
                        continue;
                    }

                    var revision = revisionLookup.Get(currentShift.Id, now.Date);
                    var containingWindow = revision != null
                        ? ShiftHelper.GetContainingShiftWindow(now, revision)
                        : ShiftHelper.GetContainingShiftWindow(now, currentShift);
                    if (containingWindow == null)
                    {
                        continue;
                    }

                    var liveEnd = containingWindow.Value.End < effectiveUpTo
                        ? containingWindow.Value.End
                        : effectiveUpTo;
                    if (liveEnd <= containingWindow.Value.Start)
                    {
                        continue;
                    }

                    var shiftForWindow = revision != null
                        ? ShiftRevisionService.AsShiftSnapshot(revision)
                        : currentShift;
                    var breaks = revision != null
                        ? ShiftRevisionService.ToShiftBreaksForPolicy(revision)
                        : ResolveMachineBreaksForShift(machineId, currentShift, machineBreakPolicies);

                    windows.Add(new MachineShiftWindow
                    {
                        Shift = shiftForWindow,
                        Start = containingWindow.Value.Start,
                        End = liveEnd,
                        Breaks = breaks
                    });
                    continue;
                }

                foreach (var shift in shifts)
                {
                    var (shiftForWindow, windowStart, windowEnd, breaks) =
                        ResolveShiftWindowForDay(shift, day, revisionLookup);
                    if (windowEnd <= rangeStart || windowStart >= rangeEnd)
                    {
                        continue;
                    }

                    var clipStart = windowStart < rangeStart ? rangeStart : windowStart;
                    var clipEnd = windowEnd > rangeEnd ? rangeEnd : windowEnd;
                    if (upTo.HasValue)
                    {
                        if (clipStart >= upTo.Value)
                        {
                            continue;
                        }

                        if (clipEnd > upTo.Value)
                        {
                            clipEnd = upTo.Value;
                        }
                    }

                    if (clipEnd <= clipStart)
                    {
                        continue;
                    }

                    windows.Add(new MachineShiftWindow
                    {
                        Shift = shiftForWindow,
                        Start = clipStart,
                        End = clipEnd,
                        Breaks = breaks
                    });
                }
            }

            return windows;
        }

        private static double CalculateOverlapHours(DateTime periodStart, DateTime periodEnd, DateTime windowStart, DateTime windowEnd)
        {
            var overlapStart = periodStart > windowStart ? periodStart : windowStart;
            var overlapEnd = periodEnd < windowEnd ? periodEnd : windowEnd;
            return overlapEnd > overlapStart ? (overlapEnd - overlapStart).TotalHours : 0;
        }

        // Makine başlatılmadı: statü 0 MachineSession kayıtları + vardiya penceresinde hiç kaydı olmayan boşluklar.
        private static List<(DateTime Start, DateTime End)> GetActiveBreakSegmentsInWindow(
            MachineShiftWindow window,
            DateTime reportNow)
        {
            var segments = new List<(DateTime Start, DateTime End)>();
            foreach (var shiftBreak in window.Breaks.Where(sb => sb.IsActive))
            {
                var breakStart = window.Start.Date.Add(shiftBreak.StartTime.ToTimeSpan());
                var breakEnd = window.Start.Date.Add(shiftBreak.EndTime.ToTimeSpan());
                if (breakEnd <= breakStart)
                {
                    breakEnd = breakEnd.AddDays(1);
                }

                var segStart = breakStart > window.Start ? breakStart : window.Start;
                var segEnd = breakEnd < window.End ? breakEnd : window.End;
                if (segEnd > reportNow)
                {
                    segEnd = reportNow;
                }

                if (segEnd > segStart)
                {
                    segments.Add((segStart, segEnd));
                }
            }

            return segments;
        }

        private static List<(DateTime Start, DateTime End)> GetWorkSegmentsOutsideBreaks(
            DateTime windowStart,
            DateTime windowEnd,
            List<(DateTime Start, DateTime End)> breakSegments)
        {
            if (windowEnd <= windowStart)
            {
                return new List<(DateTime Start, DateTime End)>();
            }

            if (breakSegments.Count == 0)
            {
                return new List<(DateTime Start, DateTime End)> { (windowStart, windowEnd) };
            }

            breakSegments.Sort((a, b) => a.Start.CompareTo(b.Start));
            var mergedBreaks = new List<(DateTime Start, DateTime End)> { breakSegments[0] };
            for (var i = 1; i < breakSegments.Count; i++)
            {
                var last = mergedBreaks[^1];
                if (breakSegments[i].Start <= last.End)
                {
                    mergedBreaks[^1] = (last.Start, breakSegments[i].End > last.End ? breakSegments[i].End : last.End);
                }
                else
                {
                    mergedBreaks.Add(breakSegments[i]);
                }
            }

            var workSegments = new List<(DateTime Start, DateTime End)>();
            var cursor = windowStart;
            foreach (var (breakStart, breakEnd) in mergedBreaks)
            {
                if (breakStart > cursor)
                {
                    workSegments.Add((cursor, breakStart));
                }

                if (breakEnd > cursor)
                {
                    cursor = breakEnd;
                }
            }

            if (cursor < windowEnd)
            {
                workSegments.Add((cursor, windowEnd));
            }

            return workSegments;
        }

        private static double CalculateUncoveredGapHoursInRange(
            DateTime rangeStart,
            DateTime rangeEnd,
            List<MachineSession> mSessions,
            List<MachineEvent> mEvents,
            DateTime reportNow)
        {
            if (rangeEnd <= rangeStart)
            {
                return 0;
            }

            var intervals = new List<(DateTime Start, DateTime End)>();

            foreach (var session in mSessions)
            {
                var sessionEnd = session.EndTime ?? reportNow;
                var start = session.StartTime > rangeStart ? session.StartTime : rangeStart;
                var end = sessionEnd < rangeEnd ? sessionEnd : rangeEnd;
                if (end > start)
                {
                    intervals.Add((start, end));
                }
            }

            foreach (var ev in mEvents)
            {
                var evEnd = ev.EndTime ?? reportNow;
                var start = ev.StartTime > rangeStart ? ev.StartTime : rangeStart;
                var end = evEnd < rangeEnd ? evEnd : rangeEnd;
                if (end > start)
                {
                    intervals.Add((start, end));
                }
            }

            if (intervals.Count == 0)
            {
                return (rangeEnd - rangeStart).TotalHours;
            }

            intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
            var merged = new List<(DateTime Start, DateTime End)> { intervals[0] };
            for (var i = 1; i < intervals.Count; i++)
            {
                var last = merged[^1];
                if (intervals[i].Start <= last.End)
                {
                    merged[^1] = (last.Start, intervals[i].End > last.End ? intervals[i].End : last.End);
                }
                else
                {
                    merged.Add(intervals[i]);
                }
            }

            double gapHours = 0;
            var cursor = rangeStart;
            foreach (var (start, end) in merged)
            {
                if (start > cursor)
                {
                    gapHours += (start - cursor).TotalHours;
                }

                if (end > cursor)
                {
                    cursor = end;
                }
            }

            if (cursor < rangeEnd)
            {
                gapHours += (rangeEnd - cursor).TotalHours;
            }

            return Math.Max(0, gapHours);
        }

        private static double CalculateShiftUncoveredGapHoursOutsideBreaks(
            List<MachineSession> mSessions,
            List<MachineEvent> mEvents,
            List<MachineShiftWindow> windows,
            DateTime reportNow)
        {
            double totalGapHours = 0;

            foreach (var window in windows)
            {
                var windowEnd = window.End > reportNow ? reportNow : window.End;
                if (windowEnd <= window.Start)
                {
                    continue;
                }

                var breakSegments = GetActiveBreakSegmentsInWindow(window, reportNow);
                var workSegments = GetWorkSegmentsOutsideBreaks(window.Start, windowEnd, breakSegments);
                foreach (var (workStart, workEnd) in workSegments)
                {
                    totalGapHours += CalculateUncoveredGapHoursInRange(
                        workStart,
                        workEnd,
                        mSessions,
                        mEvents,
                        reportNow);
                }
            }

            return Math.Max(0, totalGapHours);
        }

        private static double CalculateMakineBaslatilmadiHoursForWindows(
            List<MachineSession> mSessions,
            List<MachineEvent> mEvents,
            List<MachineShiftWindow> windows,
            DateTime reportNow,
            double operatingHours,
            double breakdownHours)
        {
            if (windows.Count == 0)
            {
                return 0;
            }

            double explicitStatus0 = 0;
            foreach (var window in windows)
            {
                var windowStart = window.Start;
                var windowEnd = window.End;
                if (windowEnd <= windowStart)
                {
                    continue;
                }

                explicitStatus0 += mSessions
                    .Where(s => s.Status == MachineSessionStatus.MakineBaşlatılmadı)
                    .Sum(s =>
                    {
                        var sessionEnd = s.EndTime ?? reportNow;
                        var sessionHours = CalculateOverlapHours(s.StartTime, sessionEnd, windowStart, windowEnd);
                        var breakSegments = GetActiveBreakSegmentsInWindow(window, reportNow);
                        var breakOverlap = breakSegments.Sum(seg =>
                            CalculateOverlapHours(s.StartTime, sessionEnd, seg.Start, seg.End));
                        return Math.Max(0, sessionHours - breakOverlap);
                    });
            }

            var uncoveredGapHours = CalculateShiftUncoveredGapHoursOutsideBreaks(mSessions, mEvents, windows, reportNow);
            var shiftHours = windows.Sum(w => Math.Max(0, (w.End - w.Start).TotalHours));
            var maxAllowed = Math.Max(0, shiftHours - operatingHours - breakdownHours);
            return Math.Min(explicitStatus0 + uncoveredGapHours, maxAllowed);
        }

        private static double CalculateShiftUncoveredGapHours(
            List<MachineSession> mSessions,
            List<MachineEvent> mEvents,
            List<MachineShiftWindow> windows,
            DateTime reportNow)
        {
            double totalGapHours = 0;

            foreach (var window in windows)
            {
                var windowEnd = window.End > reportNow ? reportNow : window.End;
                if (windowEnd <= window.Start)
                {
                    continue;
                }

                var intervals = new List<(DateTime Start, DateTime End)>();

                foreach (var session in mSessions)
                {
                    var sessionEnd = session.EndTime ?? reportNow;
                    var start = session.StartTime > window.Start ? session.StartTime : window.Start;
                    var end = sessionEnd < windowEnd ? sessionEnd : windowEnd;
                    if (end > start)
                    {
                        intervals.Add((start, end));
                    }
                }

                foreach (var ev in mEvents)
                {
                    var evEnd = ev.EndTime ?? reportNow;
                    var start = ev.StartTime > window.Start ? ev.StartTime : window.Start;
                    var end = evEnd < windowEnd ? evEnd : windowEnd;
                    if (end > start)
                    {
                        intervals.Add((start, end));
                    }
                }

                if (intervals.Count == 0)
                {
                    totalGapHours += (windowEnd - window.Start).TotalHours;
                    continue;
                }

                intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
                var merged = new List<(DateTime Start, DateTime End)> { intervals[0] };
                for (var i = 1; i < intervals.Count; i++)
                {
                    var last = merged[^1];
                    if (intervals[i].Start <= last.End)
                    {
                        merged[^1] = (last.Start, intervals[i].End > last.End ? intervals[i].End : last.End);
                    }
                    else
                    {
                        merged.Add(intervals[i]);
                    }
                }

                var cursor = window.Start;
                foreach (var (start, end) in merged)
                {
                    if (start > cursor)
                    {
                        totalGapHours += (start - cursor).TotalHours;
                    }

                    if (end > cursor)
                    {
                        cursor = end;
                    }
                }

                if (cursor < windowEnd)
                {
                    totalGapHours += (windowEnd - cursor).TotalHours;
                }
            }

            return Math.Max(0, totalGapHours);
        }

        private double CalculateEventHoursForShiftWindows(
            DateTime eventStart,
            DateTime eventEnd,
            DateTime reportStart,
            DateTime reportEnd,
            List<MachineShiftWindow> shiftWindows,
            int machineId,
            List<MachineBreakPolicy> machineBreakPolicies,
            bool subtractPlannedBreaks = true)
        {
            if (shiftWindows.Count == 0)
            {
                var effectiveStart = eventStart < reportStart ? reportStart : eventStart;
                var effectiveEnd = eventEnd > reportEnd ? reportEnd : eventEnd;
                return Math.Max(0, (effectiveEnd - effectiveStart).TotalHours);
            }

            double totalHours = 0;
            foreach (var window in shiftWindows)
            {
                var overlapStart = eventStart > window.Start ? eventStart : window.Start;
                var overlapEnd = eventEnd < window.End ? eventEnd : window.End;
                overlapStart = overlapStart < reportStart ? reportStart : overlapStart;
                overlapEnd = overlapEnd > reportEnd ? reportEnd : overlapEnd;

                if (overlapEnd <= overlapStart)
                {
                    continue;
                }

                var segmentHours = (overlapEnd - overlapStart).TotalHours;
                if (subtractPlannedBreaks)
                {
                    foreach (var shiftBreak in window.Breaks.Where(sb =>
                        sb.IsActive &&
                        IsPlannedNonWorkingBreak(machineId, sb.Id, machineBreakPolicies)))
                    {
                        var breakStart = overlapStart.Date.Add(shiftBreak.StartTime.ToTimeSpan());
                        var breakEnd = overlapStart.Date.Add(shiftBreak.EndTime.ToTimeSpan());
                        if (breakEnd <= breakStart)
                        {
                            breakEnd = breakEnd.AddDays(1);
                        }

                        var breakOverlapStart = overlapStart > breakStart ? overlapStart : breakStart;
                        var breakOverlapEnd = overlapEnd < breakEnd ? overlapEnd : breakEnd;
                        if (breakOverlapEnd > breakOverlapStart)
                        {
                            segmentHours -= (breakOverlapEnd - breakOverlapStart).TotalHours;
                        }
                    }
                }

                totalHours += Math.Max(0, segmentHours);
            }

            return Math.Max(0, totalHours);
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

        // IncludeInDenominator=true  → Mola dahil çalışma (makine molada çalışabilir, mola paydaya dahil)
        // IncludeInDenominator=false → Mola dahil değil (planlı duruş, kullanılabilir süreden düşülür)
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

        private bool IsPlannedNonWorkingBreak(
            int machineId,
            int shiftBreakId,
            List<MachineBreakPolicy> machineBreakPolicies)
        {
            return !IsMachineBreakIncludedInDenominator(machineId, shiftBreakId, machineBreakPolicies);
        }

        private double CalculateMachineShiftNetHoursForRange(
            int machineId,
            DateTime start,
            DateTime end,
            List<MachineShiftAssignment> machineShiftAssignments,
            List<MachineBreakPolicy> machineBreakPolicies,
            Shift? fallbackShift,
            ShiftRevisionLookup revisionLookup,
            DateTime? upTo = null,
            bool liveCurrentShiftOnly = false)
        {
            var windows = BuildMachineShiftWindows(
                machineId,
                start,
                end,
                machineShiftAssignments,
                machineBreakPolicies,
                fallbackShift,
                upTo,
                liveCurrentShiftOnly,
                revisionLookup);

            return Math.Max(0, windows.Sum(w => (w.End - w.Start).TotalHours));
        }

        private double CalculateMachineBreakHoursForRange(
            int machineId,
            DateTime start,
            DateTime end,
            List<MachineShiftAssignment> machineShiftAssignments,
            List<MachineBreakPolicy> machineBreakPolicies,
            Shift? fallbackShift,
            ShiftRevisionLookup revisionLookup,
            DateTime? upTo = null,
            bool excludedFromDenominatorOnly = false,
            bool liveCurrentShiftOnly = false)
        {
            var windows = BuildMachineShiftWindows(
                machineId,
                start,
                end,
                machineShiftAssignments,
                machineBreakPolicies,
                fallbackShift,
                upTo,
                liveCurrentShiftOnly,
                revisionLookup);

            double totalHours = 0;
            foreach (var window in windows)
            {
                var breaks = excludedFromDenominatorOnly
                    ? window.Breaks.Where(sb => !IsMachineBreakIncludedInDenominator(machineId, sb.Id, machineBreakPolicies)).ToList()
                    : window.Breaks;

                foreach (var shiftBreak in breaks.Where(sb => sb.IsActive))
                {
                    var breakStart = window.Start.Date.Add(shiftBreak.StartTime.ToTimeSpan());
                    var breakEnd = window.Start.Date.Add(shiftBreak.EndTime.ToTimeSpan());
                    if (breakEnd <= breakStart)
                    {
                        breakEnd = breakEnd.AddDays(1);
                    }

                    totalHours += CalculateOverlapHours(breakStart, breakEnd, window.Start, window.End);
                }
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
            ShiftRevisionLookup revisionLookup,
            double fallbackTotalShiftHours)
        {
            var now = DateTime.Now;
            var isOngoingRange = end >= now && start <= now;
            if (!isOngoingRange)
            {
                return fallbackTotalShiftHours;
            }

            // Canlı raporda yalnızca o anki vardiyanın geçen süresi kullanılır
            return CalculateMachineShiftNetHoursForRange(
                machineId,
                start,
                end,
                machineShiftAssignments,
                machineBreakPolicies,
                fallbackShift,
                revisionLookup,
                now,
                liveCurrentShiftOnly: true);
        }

        // Verimlilik (%) = Çalışma Süresi / Kullanılabilir Süre × 100
        private double CalculateMachineEfficiencyPercent(
            double workingHours,
            double availableHours,
            double grossOperatingHours)
        {
            const double minimumMeaningfulHours = 1.0 / 60.0;

            if (grossOperatingHours < minimumMeaningfulHours)
            {
                return 0.0;
            }

            if (workingHours < minimumMeaningfulHours || availableHours < minimumMeaningfulHours)
            {
                return 0.0;
            }

            return Math.Round(workingHours / availableHours * 100.0, 1);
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
            if (shiftsInRange.Count == 0)
            {
                shiftsInRange = await _context.Shifts
                    .AsNoTracking()
                    .Include(s => s.ShiftBreaks)
                    .Where(s => s.IsActive)
                    .ToListAsync();
            }
            var defaultShift = ShiftHelper.ResolveDefaultShift(shiftsInRange, start.Date);
            var activeShift = defaultShift;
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
                .Where(msa => msa.IsActive && msa.EndDate >= start)
                .ToListAsync();

            var machineBreakPolicies = await _context.MachineBreakPolicies
                .AsNoTracking()
                .Where(mbp => mbp.IsActive)
                .ToListAsync();

            var reportNow = DateTime.Now;
            var isLiveReport = end >= reportNow && start <= reportNow;
            var revisionLoadEnd = end.Date;
            if (isLiveReport || start.Date < end.Date)
            {
                revisionLoadEnd = end.Date.AddDays(1);
            }

            var revisionShiftIds = shiftsInRange.Select(s => s.Id)
                .Concat(machineShiftAssignments.Select(msa => msa.ShiftId))
                .Distinct()
                .ToList();
            var shiftRevisions = await _shiftRevisionService.LoadRevisionsForRangeAsync(
                revisionShiftIds,
                start,
                revisionLoadEnd);
            var revisionLookup = revisionShiftIds.Count > 0
                ? ShiftRevisionLookup.FromRevisions(shiftRevisions, start, revisionLoadEnd)
                : ShiftRevisionLookup.Empty;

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

            foreach (var m in machines.Where(m => m.IsActive))
            {
                // Bu makineye ait MachineSessions (çalışma kayıtları)
                var mSessions = machineSessions.Where(s => s.MachineId == m.Id).OrderBy(s => s.StartTime).ToList();
                // Bu makineye ait MachineEvents (duruş sebepleri)
                var mEvents = machineEvents.Where(e => e.MachineId == m.Id).OrderBy(e => e.StartTime).ToList();
                var breakdownDetailsList = new List<BreakdownDetailDto>();
                var netBreakdownDetailsList = new List<BreakdownDetailDto>();

                // Canlı raporda yalnızca o anki vardiya penceresi; tam gün raporunda tüm vardiyalar
                var reportWindows = BuildMachineShiftWindows(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    defaultShift,
                    isLiveReport ? reportNow : null,
                    isLiveReport,
                    revisionLookup);

                var machineShiftsToday = ResolveMachineShiftsForDate(m.Id, reportNow.Date, machineShiftAssignments, defaultShift);
                var currentShift = ShiftHelper.ResolveShiftAt(reportNow, machineShiftsToday, revisionLookup)
                    ?? reportWindows.FirstOrDefault()?.Shift;
                var currentShiftWindow = currentShift != null
                    ? reportWindows.FirstOrDefault(w => w.Shift.Id == currentShift.Id)
                    : reportWindows.FirstOrDefault();

                // 1. OPERATING HOURS: Sadece Aktif session'lar (atanmış vardiya pencereleri içinde)
                double operatingHours = 0;
                foreach (var session in mSessions)
                {
                    if (session.Status != MachineSessionStatus.Aktif) continue;
                    var sStart = session.StartTime;
                    var sEnd = session.EndTime ?? reportNow;
                    double duration = 0;
                    if (reportWindows.Count > 0)
                    {
                        foreach (var window in reportWindows)
                        {
                            duration += CalculateOverlapHours(sStart, sEnd, window.Start, window.End);
                        }
                    }
                    else
                    {
                        var effStart = sStart < start ? start : sStart;
                        var effEnd = sEnd > end ? end : sEnd;
                        duration = (effEnd - effStart).TotalHours;
                    }

                    if (duration > 0)
                    {
                        operatingHours += duration;
                    }
                }

                // 2. BREAKDOWN HOURS: MachineEvents (vardiya içi, planlı mola hariç — verimlilik)
                double breakdownHours = 0;
                foreach (var ev in mEvents)
                {
                    var evStart = ev.StartTime;
                    var evEnd = ev.EndTime ?? reportNow;
                    var duration = CalculateEventHoursForShiftWindows(evStart, evEnd, start, end, reportWindows, m.Id, machineBreakPolicies, subtractPlannedBreaks: true);
                    if (duration > 0) breakdownHours += duration;
                }

                // 3. BREAKDOWN DETAILS: brüt (grafik) ve net (duruş kartı / verimlilik)
                foreach (var ev in mEvents)
                {
                    var evStart = ev.StartTime;
                    var evEnd = ev.EndTime ?? reportNow;
                    var grossDuration = CalculateEventHoursForShiftWindows(evStart, evEnd, start, end, reportWindows, m.Id, machineBreakPolicies, subtractPlannedBreaks: false);
                    if (grossDuration <= 0.0001)
                    {
                        continue;
                    }

                    var netDuration = CalculateEventHoursForShiftWindows(evStart, evEnd, start, end, reportWindows, m.Id, machineBreakPolicies, subtractPlannedBreaks: true);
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
                        DurationHours = grossDuration
                    });
                    if (netDuration > 0.0001)
                    {
                        netBreakdownDetailsList.Add(new BreakdownDetailDto
                        {
                            Reason = reason,
                            DurationHours = netDuration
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

                var netBreakdownDetails = netBreakdownDetailsList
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
                    defaultShift,
                    revisionLookup);

                var machineBreaksUpTo = isLiveReport ? reportNow : (DateTime?)null;

                var machineBreakHours = CalculateMachineBreakHoursForRange(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    defaultShift,
                    revisionLookup,
                    machineBreaksUpTo,
                    excludedFromDenominatorOnly: false,
                    liveCurrentShiftOnly: isLiveReport);

                var machineExcludedBreakHours = CalculateMachineBreakHoursForRange(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    defaultShift,
                    revisionLookup,
                    machineBreaksUpTo,
                    excludedFromDenominatorOnly: true,
                    liveCurrentShiftOnly: isLiveReport);

                var makineBaslatilmadiHours = CalculateMakineBaslatilmadiHoursForWindows(
                    mSessions,
                    mEvents,
                    reportWindows,
                    reportNow,
                    operatingHours,
                    breakdownHours);
                Console.WriteLine($" MachineId={m.Id}, Makine Başlatılmadı Süresi: {makineBaslatilmadiHours:F2} saat");
                // Makine Başlatılmadı dilimini sadece MachineSessions üzerinden breakdownDetails'a ekle (ekstra süre zaten yukarıda eklendi)
                if (makineBaslatilmadiHours > 0)
                {
                    breakdownDetails.Add(new BreakdownDetailDto
                    {
                        Reason = "Makine Başlatılmadı",
                        DurationHours = makineBaslatilmadiHours
                    });
                    netBreakdownDetails.Add(new BreakdownDetailDto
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

                var machineEfficiencyReferenceHours = ResolveMachineEfficiencyReferenceHours(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    defaultShift,
                    revisionLookup,
                    machineTotalShiftHours);

                var elapsedCapHours = machineEfficiencyReferenceHours > 0
                    ? machineEfficiencyReferenceHours
                    : reportWindows.Sum(w => (w.End - w.Start).TotalHours);

                if (elapsedCapHours > 0)
                {
                    breakdownHours = Math.Min(breakdownHours, elapsedCapHours);
                    makineBaslatilmadiHours = Math.Min(makineBaslatilmadiHours, elapsedCapHours);
                    machineExcludedBreakHours = Math.Min(machineExcludedBreakHours, elapsedCapHours);
                }
                else if (totalShiftHours > 0)
                {
                    breakdownHours = Math.Min(breakdownHours, totalShiftHours);
                }
                else
                {
                    var totalPeriodHours = (end - start).TotalHours;
                    breakdownHours = Math.Min(breakdownHours, totalPeriodHours);
                }

                var planliMolaHours = CalculateRemainingPlanliMolaHoursForWindows(
                    reportWindows,
                    mSessions,
                    mEvents,
                    reportNow);
                if (elapsedCapHours > 0)
                {
                    planliMolaHours = Math.Min(planliMolaHours, elapsedCapHours);
                }

                if (planliMolaHours > 0.0001)
                {
                    breakdownDetails.Add(new BreakdownDetailDto
                    {
                        Reason = "Planlı Mola",
                        DurationHours = planliMolaHours
                    });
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
                
                // Verimlilik = çalışma süresi / kullanılabilir süre
                // Çalışma: brüt çalışma − plansız duruşlar (arıza, makine başlatılmadı vb.)
                // Kullanılabilir: referans süre − "mola dahil değil" planlı molalar
                var workingHours = Math.Max(0, operatingHours - breakdownHours - makineBaslatilmadiHours);
                var currentAvailableHours = Math.Max(0, elapsedCapHours - machineExcludedBreakHours);
                var fullPlannedNonWorkingBreakHours = CalculateMachineBreakHoursForRange(
                    m.Id,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    defaultShift,
                    revisionLookup,
                    upTo: null,
                    excludedFromDenominatorOnly: true,
                    liveCurrentShiftOnly: false);
                var fullAvailableHours = Math.Max(0, machineTotalShiftHours - fullPlannedNonWorkingBreakHours);

                var currentEfficiencyPercent = CalculateMachineEfficiencyPercent(
                    workingHours,
                    currentAvailableHours,
                    operatingHours);

                var fullShiftEfficiencyPercent = CalculateMachineEfficiencyPercent(
                    workingHours,
                    fullAvailableHours,
                    operatingHours);

                var efficiencyPercent = currentEfficiencyPercent;

                var shiftBreakdown = BuildMachineShiftBreakdown(
                    m.Id,
                    mSessions,
                    mEvents,
                    start,
                    end,
                    machineShiftAssignments,
                    machineBreakPolicies,
                    defaultShift,
                    reportNow,
                    isLiveReport,
                    revisionLookup);
                var shiftSummaries = MergeConfiguredShiftSummaries(
                    BuildMachineShiftSummaries(shiftBreakdown),
                    m.Id,
                    machineShiftAssignments,
                    defaultShift,
                    start,
                    end);

                var openSession = mSessions.LastOrDefault(s => s.EndTime == null);
                var openEvent = mEvents.LastOrDefault(e => e.EndTime == null);
                var machineDto = new MachineEfficiencyDto
                    {
                        MachineId = m.Id,
                        MachineName = m.Name,
                        TargetProduction = targetProduction,
                        ActualProduction = actualProduction,
                        EfficiencyPercent = efficiencyPercent,
                        CurrentEfficiencyPercent = currentEfficiencyPercent,
                        FullShiftEfficiencyPercent = fullShiftEfficiencyPercent,
                        EffectiveHours = Math.Round(workingHours, 2),
                        AvailableHours = Math.Round(currentAvailableHours, 2),
                        OperatingHours = Math.Round(operatingHours, 2),
                        BreakdownHours = Math.Round(breakdownHours, 2),
                        BreakHours = Math.Round(machineBreakHours, 2),
                        ExcludedBreakHours = Math.Round(machineExcludedBreakHours, 2),
                        TotalShiftHours = Math.Round(machineTotalShiftHours, 2), // Günlük tüm atanmış vardiyalar
                        ElapsedShiftHours = Math.Round(elapsedCapHours, 2),
                        CurrentShiftName = currentShift?.Name ?? string.Empty,
                        CurrentShiftStart = currentShiftWindow?.Start,
                        CurrentShiftEnd = currentShiftWindow?.End,
                        DistinctEmployees = actualEmployeeCount, // Toplam çalışan (rapor tarihinde)
                        ActiveEmployees = activeEmployeeCount,
                        BreakdownDetails = breakdownDetails,
                        NetBreakdownDetails = netBreakdownDetails,
                        CapacityUtilizationPercent = capacityUtilizationPercent,
                        MakineBaslatilmadiHours = makineBaslatilmadiHours,
                        ShiftBreakdown = shiftBreakdown,
                        ShiftSummaries = shiftSummaries,
                    };
                ApplyMachineLiveStatus(machineDto, openSession, openEvent);
                result.Add(machineDto);
            }

            return Ok(result.OrderBy(r => r.MachineName));
        }

        private static void ApplyMachineLiveStatus(
            MachineEfficiencyDto dto,
            MachineSession? openSession,
            MachineEvent? openEvent)
        {
            if (openSession != null && openSession.EndTime == null && openSession.Status == MachineSessionStatus.Aktif)
            {
                dto.IsRunning = true;
                dto.LiveStatusLabel = "Çalışıyor";
                dto.LiveStatusSince = openSession.StartTime;
                return;
            }

            if (openEvent != null && openEvent.EndTime == null)
            {
                dto.IsRunning = false;
                dto.LiveStatusLabel = string.IsNullOrWhiteSpace(openEvent.Reason)
                    ? "Duruş (sebep bekleniyor)"
                    : openEvent.Reason!;
                dto.LiveStatusReason = openEvent.Reason;
                dto.LiveStatusSince = openEvent.StartTime;
                return;
            }

            if (openSession != null && openSession.EndTime == null && openSession.Status == MachineSessionStatus.MakineBaşlatılmadı)
            {
                dto.IsRunning = false;
                dto.LiveStatusLabel = "Makine Başlatılmadı";
                dto.LiveStatusSince = openSession.StartTime;
                return;
            }

            dto.IsRunning = false;
            dto.LiveStatusLabel = "Duruyor";
            if (openSession?.EndTime != null)
                dto.LiveStatusSince = openSession.EndTime;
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

    public class MachineShiftEfficiencyDto
    {
        public int ShiftId { get; set; }
        public string ShiftName { get; set; } = string.Empty;
        public DateTime ShiftDate { get; set; }
        public DateTime WindowStart { get; set; }
        public DateTime WindowEnd { get; set; }
        public double ShiftHours { get; set; }
        public double OperatingHours { get; set; }
        public double BreakdownHours { get; set; }
        public double MakineBaslatilmadiHours { get; set; }
        public double ExcludedBreakHours { get; set; }
        public double AvailableHours { get; set; }
        public double EffectiveHours { get; set; }
        public double EfficiencyPercent { get; set; }
        public List<BreakdownDetailDto> BreakdownDetails { get; set; } = new();
        public List<BreakdownDetailDto> NetBreakdownDetails { get; set; } = new();
    }

    public class MachineShiftSummaryDto
    {
        public int ShiftId { get; set; }
        public string ShiftName { get; set; } = string.Empty;
        public int WindowCount { get; set; }
        public double AvgEfficiencyPercent { get; set; }
        public double TotalShiftHours { get; set; }
        public double TotalOperatingHours { get; set; }
        public double TotalBreakdownHours { get; set; }
        public double TotalMakineBaslatilmadiHours { get; set; }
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
        public double AvailableHours { get; set; }
        public double IdleHours { get; set; }
        public double MakineBaslatilmadiHours { get; set; } // Makine başlatılmadı süresi
        public double TotalShiftHours { get; set; } // Günlük tüm atanmış vardiya süresi
        public double ElapsedShiftHours { get; set; } // Canlı raporda aktif vardiyanın geçen süresi
        public string CurrentShiftName { get; set; } = string.Empty;
        public DateTime? CurrentShiftStart { get; set; }
        public DateTime? CurrentShiftEnd { get; set; }
        public int DistinctEmployees { get; set; } // Toplam çalışan (rapor tarihinde)
        public int ActiveEmployees { get; set; } // YENİ: Şu anda aktif çalışan
        public List<BreakdownDetailDto> BreakdownDetails { get; set; } = new();
        public List<BreakdownDetailDto> NetBreakdownDetails { get; set; } = new();
        public List<MachineShiftEfficiencyDto> ShiftBreakdown { get; set; } = new();
        public List<MachineShiftSummaryDto> ShiftSummaries { get; set; } = new();
        public bool IsRunning { get; set; }
        public string LiveStatusLabel { get; set; } = string.Empty;
        public string? LiveStatusReason { get; set; }
        public DateTime? LiveStatusSince { get; set; }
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


