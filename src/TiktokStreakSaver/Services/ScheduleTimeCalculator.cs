namespace TiktokStreakSaver.Services;

/// <summary>
/// Pure next-run and late-time helpers shared by settings UI and the Android scheduler.
/// </summary>
public static class ScheduleTimeCalculator
{
    /// <summary>
    /// Computes the next automatic run for fixed-daily or rolling-interval mode.
    /// </summary>
    public static DateTime ComputeNextRun(
        DateTime now,
        bool useFixedTime,
        int fixedHour,
        int fixedMinute,
        int intervalHours,
        DateTime? lastRun)
    {
        if (useFixedTime)
        {
            var hour = Math.Clamp(fixedHour, 0, 23);
            var minute = Math.Clamp(fixedMinute, 0, 59);
            var next = now.Date.AddHours(hour).AddMinutes(minute);
            if (next <= now)
                next = next.AddDays(1);
            return next;
        }

        var hours = Math.Clamp(intervalHours, 1, 23);
        if (lastRun.HasValue)
        {
            var next = lastRun.Value.AddHours(hours);
            if (next < now)
                return now.AddMinutes(1);
            return next;
        }

        return now.AddHours(hours);
    }

    /// <summary>
    /// True when the fixed daily time leaves less than <paramref name="maxRetries"/> hours
    /// before midnight, so same-day hourly retries cannot all fit after a failed primary run.
    /// </summary>
    public static bool NeedsLateFixedTimeWarning(int hour, int minute, int maxRetries)
    {
        if (maxRetries <= 0)
            return false;

        var h = Math.Clamp(hour, 0, 23);
        var m = Math.Clamp(minute, 0, 59);
        var fixedTime = new TimeSpan(h, m, 0);
        var remaining = TimeSpan.FromHours(24) - fixedTime;
        return remaining < TimeSpan.FromHours(maxRetries);
    }
}
