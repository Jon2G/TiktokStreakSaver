using Xunit;
using TiktokStreakSaver.Services;

namespace TiktokStreakSaver.Tests;

public class StreakInsightsTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 20, 30, 0);

    [Fact]
    public void FirstSendStartsAtOne() => Assert.Equal(1, StreakInsights.NextStreakDays(null, 0, Now));

    [Fact]
    public void SendAfterYesterdayAddsOne() => Assert.Equal(5, StreakInsights.NextStreakDays(Now.AddDays(-1), 4, Now));

    [Fact]
    public void SecondSendSameDayDoesNotCount() => Assert.Equal(4, StreakInsights.NextStreakDays(Now.AddHours(-3), 4, Now));

    [Fact]
    public void MissedDayRestarts() => Assert.Equal(1, StreakInsights.NextStreakDays(Now.AddDays(-2), 9, Now));

    [Fact]
    public void HistoryFromBeforeTheCounterCountsAsOneDay() => Assert.Equal(2, StreakInsights.NextStreakDays(Now.AddDays(-1), 0, Now));

    [Fact]
    public void ShownDaysDropToZeroWhenStale()
    {
        Assert.Equal(3, StreakInsights.CurrentStreakDays(Now.AddDays(-1), 3, Now));
        Assert.Equal(0, StreakInsights.CurrentStreakDays(Now.AddDays(-2), 3, Now));
        Assert.Equal(0, StreakInsights.CurrentStreakDays(null, 3, Now));
    }

    [Theory]
    [InlineData("ana", "https://www.tiktok.com/@ana")]
    [InlineData("@xari.mx", "https://www.tiktok.com/@xari.mx")]
    [InlineData("a b/c", "https://www.tiktok.com/@a%20b%2Fc")]
    public void ProfileUrl(string username, string expected) => Assert.Equal(expected, StreakInsights.ProfileUrl(username));
}

public class AvatarUrlTests
{
    [Theory]
    [InlineData("https://p16-common-sign.tiktokcdn.com/a.jpeg?x=1", true)]
    [InlineData("https://p19.tiktokcdn-us.com/a.webp", true)]
    [InlineData("http://p16.tiktokcdn.com/a.jpeg", false)]
    [InlineData("https://tiktokcdn.com.evil.example/a.jpeg", false)]
    [InlineData("https://eviltiktokcdn.com/a.jpeg", false)]
    [InlineData("data:image/png;base64,AAAA", false)]
    [InlineData("", false)]
    public void OnlyTikTokImageHosts(string url, bool expected) => Assert.Equal(expected, StreakInsights.IsTikTokImageUrl(url));
}
