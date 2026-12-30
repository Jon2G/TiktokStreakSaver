namespace TiktokStreakSaver.Services;

/// <summary>
/// Best-effort single check against TikTok's public profile URL to catch typos before saving.
/// Never retries, never sends cookies, and degrades to Unknown on network errors or anti-bot pages.
/// </summary>
public static class FriendUsernameResolver
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = true })
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    public static async Task<FriendProfileStatus> CheckAsync(string normalizedUsername, CancellationToken cancellationToken = default)
    {
        if (!DirectMessagePolicy.TryNormalizeUsername(normalizedUsername, out var normalized, out _))
            return FriendProfileStatus.NotFound;

        try
        {
            var url = DirectMessagePolicy.BuildDirectProfileUrl(normalized);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", AppConstants.DesktopChromeUserAgent);

            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            var finalHost = response.RequestMessage?.RequestUri?.Host ?? string.Empty;
            if (!finalHost.Equals("tiktok.com", StringComparison.OrdinalIgnoreCase) &&
                !finalHost.EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase))
            {
                return FriendProfileStatus.Unknown;
            }

            if ((int)response.StatusCode == 404)
                return FriendProfileStatus.NotFound;

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return FriendValidationPolicy.ClassifyProfileCheckResponse((int)response.StatusCode, body, failedOrTimedOut: false);
        }
        catch
        {
            return FriendProfileStatus.Unknown;
        }
    }
}
