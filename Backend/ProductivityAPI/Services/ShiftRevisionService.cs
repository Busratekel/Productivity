using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Services
{
    public class ShiftRevisionLookup
    {
        private readonly Dictionary<(int ShiftId, DateTime Day), ShiftRevision> _map = new();

        public static ShiftRevisionLookup Empty { get; } = new();

        public static ShiftRevisionLookup FromRevisions(IEnumerable<ShiftRevision> revisions, DateTime rangeStart, DateTime rangeEnd)
        {
            var lookup = new ShiftRevisionLookup();
            for (var day = rangeStart.Date; day <= rangeEnd.Date; day = day.AddDays(1))
            {
                foreach (var shiftId in revisions.Select(r => r.ShiftId).Distinct())
                {
                    var revision = revisions
                        .Where(r => r.ShiftId == shiftId
                                    && r.ValidFrom.Date <= day
                                    && (r.ValidTo == null || r.ValidTo.Value.Date >= day))
                        .OrderByDescending(r => r.ValidFrom)
                        .ThenByDescending(r => r.Id)
                        .FirstOrDefault();
                    if (revision != null)
                    {
                        lookup._map[(shiftId, day)] = revision;
                    }
                }
            }

            return lookup;
        }

        public ShiftRevision? Get(int shiftId, DateTime day)
        {
            _map.TryGetValue((shiftId, day.Date), out var revision);
            return revision;
        }
    }

    public class ShiftRevisionService
    {
        private readonly ProductivityDbContext _context;

        public ShiftRevisionService(ProductivityDbContext context)
        {
            _context = context;
        }

        public async Task EnsureInitialRevisionsAsync()
        {
            var shiftIdsWithRevision = await _context.ShiftRevisions
                .Select(r => r.ShiftId)
                .Distinct()
                .ToListAsync();

            var shiftsWithoutRevision = await _context.Shifts
                .Include(s => s.ShiftBreaks)
                .Where(s => !shiftIdsWithRevision.Contains(s.Id))
                .ToListAsync();

            foreach (var shift in shiftsWithoutRevision)
            {
                await CreateRevisionSnapshotAsync(shift, shift.StartDate.Date, closePrevious: false);
            }

            if (shiftsWithoutRevision.Count > 0)
            {
                await _context.SaveChangesAsync();
            }
        }

        public async Task SnapshotAfterDefinitionChangeAsync(int shiftId, DateTime? effectiveFrom = null)
        {
            var shift = await _context.Shifts
                .Include(s => s.ShiftBreaks)
                .FirstOrDefaultAsync(s => s.Id == shiftId);
            if (shift == null)
            {
                return;
            }

            var from = (effectiveFrom ?? DateTime.Today).Date;
            var openRevision = await _context.ShiftRevisions
                .Include(r => r.Breaks)
                .Where(r => r.ShiftId == shiftId && r.ValidTo == null)
                .OrderByDescending(r => r.ValidFrom)
                .FirstOrDefaultAsync();

            if (openRevision != null && RevisionsMatch(shift, openRevision) && from <= openRevision.ValidFrom.Date)
            {
                return;
            }

            if (openRevision != null && from > openRevision.ValidFrom.Date)
            {
                openRevision.ValidTo = from.AddDays(-1);
            }

            await CreateRevisionSnapshotAsync(shift, from, closePrevious: false);
            await _context.SaveChangesAsync();
        }

        public async Task<List<ShiftRevision>> LoadRevisionsForRangeAsync(
            IEnumerable<int> shiftIds,
            DateTime rangeStart,
            DateTime rangeEnd)
        {
            var ids = shiftIds.Distinct().ToList();
            if (ids.Count == 0)
            {
                return new List<ShiftRevision>();
            }

            var start = rangeStart.Date;
            var end = rangeEnd.Date;
            return await _context.ShiftRevisions
                .AsNoTracking()
                .Include(r => r.Breaks)
                .Where(r => ids.Contains(r.ShiftId)
                            && r.ValidFrom <= end
                            && (r.ValidTo == null || r.ValidTo >= start))
                .OrderBy(r => r.ShiftId)
                .ThenBy(r => r.ValidFrom)
                .ToListAsync();
        }

        public static List<ShiftBreak> ToShiftBreaksForPolicy(ShiftRevision revision)
        {
            return revision.Breaks
                .Where(b => b.IsActive)
                .Select(b => new ShiftBreak
                {
                    Id = b.ShiftBreakId ?? b.Id,
                    ShiftId = revision.ShiftId,
                    Name = b.Name,
                    StartTime = b.StartTime,
                    EndTime = b.EndTime,
                    IsActive = true
                })
                .ToList();
        }

        public static Shift AsShiftSnapshot(ShiftRevision revision)
        {
            return new Shift
            {
                Id = revision.ShiftId,
                Name = revision.Name,
                StartTime = revision.StartTime,
                EndTime = revision.EndTime,
                Description = revision.Description,
                IsActive = true
            };
        }

        private async Task CreateRevisionSnapshotAsync(Shift shift, DateTime validFrom, bool closePrevious)
        {
            if (closePrevious)
            {
                var open = await _context.ShiftRevisions
                    .Where(r => r.ShiftId == shift.Id && r.ValidTo == null)
                    .ToListAsync();
                foreach (var r in open)
                {
                    r.ValidTo = validFrom.AddDays(-1);
                }
            }

            var revision = new ShiftRevision
            {
                ShiftId = shift.Id,
                Name = shift.Name,
                StartTime = shift.StartTime,
                EndTime = shift.EndTime,
                Description = shift.Description,
                ValidFrom = validFrom.Date,
                ValidTo = null,
                CreatedAt = DateTime.Now
            };

            foreach (var sb in shift.ShiftBreaks.Where(b => b.IsActive))
            {
                revision.Breaks.Add(new ShiftRevisionBreak
                {
                    ShiftBreakId = sb.Id,
                    Name = sb.Name,
                    StartTime = sb.StartTime,
                    EndTime = sb.EndTime,
                    IsActive = true
                });
            }

            _context.ShiftRevisions.Add(revision);
        }

        private static bool RevisionsMatch(Shift shift, ShiftRevision revision)
        {
            if (revision.Name != shift.Name
                || revision.StartTime != shift.StartTime
                || revision.EndTime != shift.EndTime
                || revision.Description != shift.Description)
            {
                return false;
            }

            var currentBreaks = shift.ShiftBreaks
                .Where(b => b.IsActive)
                .OrderBy(b => b.Id)
                .Select(b => (b.Id, b.Name, b.StartTime, b.EndTime))
                .ToList();

            var revisionBreaks = revision.Breaks
                .Where(b => b.IsActive)
                .OrderBy(b => b.ShiftBreakId ?? b.Id)
                .Select(b => (b.ShiftBreakId ?? b.Id, b.Name, b.StartTime, b.EndTime))
                .ToList();

            if (currentBreaks.Count != revisionBreaks.Count)
            {
                return false;
            }

            for (var i = 0; i < currentBreaks.Count; i++)
            {
                if (currentBreaks[i] != revisionBreaks[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
