using TiktokStreakSaver.Services;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class ScheduleTimeCalculatorTests
{
    [Fact]
    public void ComputeNextRun_FixedTime_TodayWhenStillAhead()
    {
        var now = new DateTime(2026, 12, 7, 10, 0, 0);

        var next = ScheduleTimeCalculator.ComputeNextRun(
            now, useFixedTime: true, fixedHour: 23, fixedMinute: 30,
            intervalHours: 23, lastRun: null);

        Assert.Equal(new DateTime(2026, 12, 7, 23, 30, 0), next);
    }

    [Fact]
    public void ComputeNextRun_FixedTime_TomorrowWhenPast()
    {
        var now = new DateTime(2026, 12, 7, 23, 45, 0);

        var next = ScheduleTimeCalculator.ComputeNextRun(
            now, useFixedTime: true, fixedHour: 23, fixedMinute: 30,
            intervalHours: 23, lastRun: null);

        Assert.Equal(new DateTime(2026, 12, 8, 23, 30, 0), next);
    }

    [Fact]
    public void ComputeNextRun_Interval_UsesLastRunPlusHours()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0);
        var lastRun = new DateTime(2026, 12, 6, 14, 0, 0);

        var next = ScheduleTimeCalculator.ComputeNextRun(
            now, useFixedTime: false, fixedHour: 0, fixedMinute: 0,
            intervalHours: 23, lastRun: lastRun);

        Assert.Equal(new DateTime(2026, 12, 7, 13, 0, 0), next);
    }

    [Fact]
    public void ComputeNextRun_Interval_NoLastRun_SchedulesFromNow()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0);

        var next = ScheduleTimeCalculator.ComputeNextRun(
            now, useFixedTime: false, fixedHour: 0, fixedMinute: 0,
            intervalHours: 23, lastRun: null);

        Assert.Equal(new DateTime(2026, 12, 8, 11, 0, 0), next);
    }

    [Fact]
    public void ComputeNextRun_Interval_PastSlot_FallsBackToOneMinute()
    {
        var now = new DateTime(2026, 12, 7, 15, 0, 0);
        var lastRun = new DateTime(2026, 12, 6, 10, 0, 0);

        var next = ScheduleTimeCalculator.ComputeNextRun(
            now, useFixedTime: false, fixedHour: 0, fixedMinute: 0,
            intervalHours: 23, lastRun: lastRun);

        Assert.Equal(now.AddMinutes(1), next);
    }

    [Theory]
    [InlineData(20, 59, false)]
    [InlineData(21, 0, false)]
    [InlineData(21, 1, true)]
    [InlineData(22, 0, true)]
    [InlineData(23, 0, true)]
    [InlineData(23, 30, true)]
    public void NeedsLateFixedTimeWarning_Boundaries(int hour, int minute, bool expected)
    {
        var actual = ScheduleTimeCalculator.NeedsLateFixedTimeWarning(hour, minute, maxRetries: 3);
        Assert.Equal(expected, actual);
    }
}
