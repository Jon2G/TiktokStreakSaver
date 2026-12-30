using System.Text.Json;
using TiktokStreakSaver.Services;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class StreakFlameTests
{
    private static readonly DateTime Day1 = new(2026, 12, 26, 12, 0, 0);

    // Same shape as TikTok's chat notices: the badge values live in template[].extra.
    private static object Notice(DateTime at, string level, string style, string? num = null, string? restores = null, long? until = null)
    {
        var first = new Dictionary<string, string> { ["streak_badge_streak_level"] = level, ["streak_badge_style"] = style };
        if (num != null) first["streak_badge_streak_num"] = num;
        var second = new Dictionary<string, string>();
        if (restores != null) second["streak_restores_remaining"] = restores;
        if (until != null) second["restorable_before"] = until.Value.ToString();
        var content = JsonSerializer.Serialize(new { tips = "x", template = new[] { new { extra = first }, new { extra = second } } });
        return new { t = new DateTimeOffset(at).ToUnixTimeMilliseconds(), c = content };
    }

    private static StreakFlame? Parse(params object[] notices) => StreakFlame.Parse(JsonSerializer.Serialize(notices));

    [Fact]
    public void LostStreakKeepsLengthAndDeadline()
    {
        var f = Parse(Notice(Day1, "200", "grey", num: "269", until: 1798437600))!;
        Assert.True(f.Lost);
        Assert.Equal(200, f.Level);
        Assert.Equal(269, f.EstimatedDays(Day1.AddDays(3)));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798437600).LocalDateTime, f.RestorableBefore);
    }

    [Fact]
    public void RestoredStreakContinuesFromLostLength()
    {
        var f = Parse(Notice(Day1.AddHours(2), "200", "orange", restores: "1"), Notice(Day1, "200", "grey", num: "269"))!;
        Assert.False(f.Lost);
        Assert.Equal(271, f.EstimatedDays(Day1.AddDays(2)));
    }

    [Fact]
    public void NewStreakDoesNotInheritTheLostLength()
    {
        var f = Parse(Notice(Day1, "200", "grey", num: "269"), Notice(Day1.AddDays(9), "3", "orange"))!;
        Assert.Equal(3, f.Level);
        Assert.Null(f.EstimatedDays(Day1.AddDays(10)));
    }

    [Fact]
    public void LevelNoticeKeepsTheKnownCount()
    {
        var f = Parse(Notice(Day1, "10", "orange", num: "29"), Notice(Day1.AddDays(1), "30", "orange"))!;
        Assert.Equal(30, f.Level);
        Assert.Equal(31, f.EstimatedDays(Day1.AddDays(2)));
    }

    [Fact]
    public void NewLowerLevelActiveNoticeDoesNotInheritOldCount()
    {
        var f = Parse(Notice(Day1, "200", "orange", num: "269"), Notice(Day1.AddDays(5), "3", "orange"))!;
        Assert.Equal(3, f.Level);
        Assert.Null(f.EstimatedDays(Day1.AddDays(6)));
    }

    [Fact]
    public void SingleMalformedNoticeDoesNotDiscardValidNotices()
    {
        var valid = Notice(Day1, "30", "orange", num: "45");
        var validJson = JsonSerializer.Serialize(valid);
        var mixed = $"[{{\"t\":1,\"c\":\"{{bad json\"}},{validJson}]";
        var f = StreakFlame.Parse(mixed);
        Assert.NotNull(f);
        Assert.Equal(30, f!.Level);
        Assert.Equal(45, f.Days);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("[{\"t\":1,\"c\":\"plain text\"}]")]
    [InlineData("[{\"t\":1,\"c\":\"{\\\"template\\\":5}\"}]")]
    public void UnreadableInputGivesNothing(string json) => Assert.Null(StreakFlame.Parse(json));
}

public class StreakFlameMergeTests
{
    private static readonly DateTime Day1 = new(2026, 12, 26);

    [Fact]
    public void KeepsTheSavedCountWhenHistoryNoLongerShowsIt()
    {
        var saved = new StreakFlame { Level = 200, Days = 269, DaysAsOf = Day1 };
        var merged = StreakFlame.Merge(saved, new StreakFlame { Level = 200 });
        Assert.Equal(271, merged.EstimatedDays(Day1.AddDays(2)));
    }

    [Fact]
    public void DropsTheSavedCountForANewerLowerStreak()
    {
        var saved = new StreakFlame { Level = 200, Days = 269, DaysAsOf = Day1 };
        Assert.Null(StreakFlame.Merge(saved, new StreakFlame { Level = 3 }).Days);
    }
}
