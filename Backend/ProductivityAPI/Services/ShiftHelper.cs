using ProductivityAPI.Models;
using System;

namespace ProductivityAPI.Services
{
    public static class ShiftHelper
    {
        public static bool IsInShift(DateTime now, Shift? activeShift)
        {
            if (activeShift == null) return false;
            // Vardiya tarih aralığı kontrolü
            var today = now.Date;
            if (today < activeShift.StartDate.Date || today > activeShift.EndDate.Date)
                return false;

            // Saat ve dakika hassasiyetiyle kontrol
            var shiftStart = activeShift.StartTime;
            var shiftEnd = activeShift.EndTime;
            var nowTime = TimeOnly.FromDateTime(now);

            if (shiftStart < shiftEnd)
                return nowTime >= shiftStart && nowTime < shiftEnd;
            else // Gece vardiyası (ör: 22:00-06:00)
                return nowTime >= shiftStart || nowTime < shiftEnd;
        }
    }
}