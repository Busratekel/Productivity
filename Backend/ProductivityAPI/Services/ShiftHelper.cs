using ProductivityAPI.Models;

namespace ProductivityAPI.Services
{
    public static class ShiftHelper
    {
        public static (DateTime Start, DateTime End) GetShiftWindow(DateTime anchorDay, TimeOnly startTime, TimeOnly endTime)
        {
            var start = anchorDay.Date.Add(startTime.ToTimeSpan());
            var end = anchorDay.Date.Add(endTime.ToTimeSpan());
            if (end <= start)
            {
                end = end.AddDays(1);
            }

            return (start, end);
        }

        public static (DateTime Start, DateTime End) GetShiftWindow(DateTime anchorDay, Shift shift)
            => GetShiftWindow(anchorDay, shift.StartTime, shift.EndTime);

        public static (DateTime Start, DateTime End) GetShiftWindow(DateTime anchorDay, ShiftRevision revision)
            => GetShiftWindow(anchorDay, revision.StartTime, revision.EndTime);

        public static bool IsMomentInShiftWindow(DateTime moment, Shift shift)
            => GetContainingShiftWindow(moment, shift.StartTime, shift.EndTime) != null;

        public static bool IsMomentInShiftWindow(DateTime moment, ShiftRevision revision)
            => GetContainingShiftWindow(moment, revision.StartTime, revision.EndTime) != null;

        public static (DateTime Start, DateTime End)? GetContainingShiftWindow(DateTime moment, Shift shift)
            => GetContainingShiftWindow(moment, shift.StartTime, shift.EndTime);

        public static (DateTime Start, DateTime End)? GetContainingShiftWindow(DateTime moment, ShiftRevision revision)
            => GetContainingShiftWindow(moment, revision.StartTime, revision.EndTime);

        public static (DateTime Start, DateTime End)? GetContainingShiftWindow(DateTime moment, TimeOnly startTime, TimeOnly endTime)
        {
            foreach (var anchorDay in new[] { moment.Date, moment.Date.AddDays(-1) })
            {
                var window = GetShiftWindow(anchorDay, startTime, endTime);
                if (moment >= window.Start && moment < window.End)
                {
                    return window;
                }
            }

            return null;
        }

        public static Shift? ResolveShiftAt(DateTime moment, IEnumerable<Shift> shifts)
        {
            foreach (var shift in shifts)
            {
                if (IsMomentInShiftWindow(moment, shift))
                {
                    return shift;
                }
            }

            return null;
        }

        public static Shift? ResolveShiftAt(DateTime moment, IEnumerable<Shift> shifts, ShiftRevisionLookup revisionLookup)
        {
            foreach (var shift in shifts)
            {
                var revision = revisionLookup.Get(shift.Id, moment.Date);
                if (revision != null)
                {
                    if (IsMomentInShiftWindow(moment, revision))
                    {
                        return shift;
                    }
                    continue;
                }

                if (IsMomentInShiftWindow(moment, shift))
                {
                    return shift;
                }
            }

            return null;
        }

        public static double GetElapsedHoursInShift(DateTime moment, Shift shift)
        {
            var window = GetContainingShiftWindow(moment, shift);
            if (window == null)
            {
                return 0;
            }

            var elapsedEnd = moment < window.Value.End ? moment : window.Value.End;
            return Math.Max(0, (elapsedEnd - window.Value.Start).TotalHours);
        }

        public static List<Shift> OrderShiftsByStart(IEnumerable<Shift> shifts)
            => shifts.OrderBy(s => s.StartTime).ThenBy(s => s.Id).ToList();

        // Makineye özel atama yoksa IsDefault=true olan vardiya; yoksa en erken başlayan aktif vardiya
        public static Shift? ResolveDefaultShift(IEnumerable<Shift> candidates, DateTime day)
        {
            var valid = candidates
                .Where(s => s.IsActive && s.StartDate.Date <= day.Date && s.EndDate.Date >= day.Date)
                .ToList();
            if (valid.Count == 0)
            {
                return null;
            }

            var markedDefault = valid
                .Where(s => s.IsDefault)
                .OrderBy(s => s.StartTime)
                .ThenBy(s => s.Id)
                .FirstOrDefault();
            if (markedDefault != null)
            {
                return markedDefault;
            }

            return OrderShiftsByStart(valid).FirstOrDefault();
        }

        public static bool IsInShift(DateTime now, Shift? activeShift)
        {
            if (activeShift == null)
            {
                return false;
            }

            var today = now.Date;
            if (today < activeShift.StartDate.Date || today > activeShift.EndDate.Date)
            {
                return false;
            }

            return IsMomentInShiftWindow(now, activeShift);
        }
    }
}
