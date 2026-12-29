namespace TiktokStreakSaver.Services;

/// <summary>Pure rules behind the streak counter and reminders.</summary>
public static class StreakInsights
{
    /// <summary>Consecutive days with a message sent by this app, after a send at <paramref name="now"/>.</summary>
    public static int NextStreakDays(DateTime? lastSent, int days, DateTime now)
    {
        var current = CurrentStreakDays(lastSent, days, now);
        if (current == 0) return 1;
        return lastSent!.Value.Date == now.Date ? current : current + 1;
    }

    /// <summary>The count to show: zero once a whole day has passed without a send.</summary>
    public static int CurrentStreakDays(DateTime? lastSent, int days, DateTime now)
    {
        if (lastSent is null || lastSent.Value.Date < now.Date.AddDays(-1)) return 0;
        return Math.Max(days, 1);
    }

    /// <summary>Only https images from TikTok's own CDN are downloaded.</summary>
    public static bool IsTikTokImageUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && System.Text.RegularExpressions.Regex.IsMatch(uri.Host, @"(^|\.)tiktokcdn(-[a-z]+)?\.com$");

    public static string ProfileUrl(string username) =>
        "https://www.tiktok.com/@" + Uri.EscapeDataString(username.Trim().TrimStart('@'));
}
