using Android.Webkit;
using System.Security.Cryptography;
using System.Text;
using TiktokStreakSaver.Services;

namespace TiktokStreakSaver.Streaks;

internal static class AndroidStreaks
{
    private static string? CurrentSession() =>
        StreakApi.SessionFrom(CookieManager.Instance?.GetCookie("https://www.tiktok.com/messages"));

    private static string CachePath => System.IO.Path.Combine(FileSystem.CacheDirectory, "friend-streaks.json");
    internal static void ClearCache() => StreakCache.Clear(CachePath);
    internal static Dictionary<string, string> Pins(IEnumerable<Models.FriendConfig> friends) =>
        friends.Where(f => !f.IsGroup && StreakRecord.IsId(f.TikTokId))
            .ToDictionary(f => f.Username, f => f.TikTokId!, StringComparer.OrdinalIgnoreCase);
    internal static StreakApi Connect() => new(CurrentSession, TikTokWebViewHelper.GetDefaultUserAgent(),
        cachePath: CachePath);

    internal static StreakRestorer Restorer(StreakApi api) =>
        new(api, Reserve, TimeProvider.System, TimeSpan.FromMilliseconds(1200));

    private const string ReadNames = """
        (() => {
            if (location.origin !== 'https://www.tiktok.com' || location.pathname !== '/messages') return [];
            const rows = document.querySelectorAll('[data-e2e="dm-new-conversation-list"] [data-e2e="dm-new-conversation-item"][data-conv-id]');
            return Array.from(rows, row => [row.getAttribute('data-conv-id'),
                (row.querySelector('[data-e2e="dm-new-conversation-nickname"]')?.innerText || '').trim()]);
        })()
        """;

    private sealed class NameCallback(TaskCompletionSource<string> result) : Java.Lang.Object, IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value) => result.TrySetResult(value?.ToString() ?? "null");
    }

    // Used only during an explicit import. Read the visible list without
    // opening conversations or installing the sender's JavaScript interface.
    internal static async Task FillFromInboxAsync(StreakImport preview, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        global::Android.Webkit.WebView? inbox = null;
        try
        {
            var context = global::Android.App.Application.Context;
            inbox = new global::Android.Webkit.WebView(context);
            TikTokWebViewHelper.ConfigureAndroidWebView(inbox,
                new SessionService().GetLoginUserAgent() ?? AppConstants.DesktopChromeUserAgent);
            inbox.SetWebViewClient(new WebViewClient());
            var density = context.Resources?.DisplayMetrics?.Density ?? 1f;
            inbox.Layout(0, 0, (int)(1440 * density), (int)(2200 * density));
            inbox.LoadUrl("https://www.tiktok.com/messages?lang=en");
            while (preview.NewFriends.Any(f => string.IsNullOrWhiteSpace(f.DisplayName)))
            {
                await Task.Delay(500, timeout.Token);
                var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                inbox.EvaluateJavascript(ReadNames, new NameCallback(result));
                preview.FillMissingNames(await result.Task.WaitAsync(timeout.Token));
            }
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // A missing nickname must not prevent importing a verified chat.
        }
        finally
        {
            inbox?.StopLoading();
            inbox?.Destroy();
            inbox?.Dispose();
        }
    }

    private static readonly object Gate = new();

    private static bool Reserve(StreakRecord streak)
    {
        lock (Gate)
        {
            var store = global::Android.App.Application.Context.GetSharedPreferences(
                "streak_attempts", global::Android.Content.FileCreationMode.Private)
                ?? throw new IOException();
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(streak.Chat)));
            if (store.GetLong(key, 0) >= streak.EndAt) return false;
            using var edit = store.Edit();
            if (edit?.PutLong(key, streak.EndAt)?.Commit() != true) throw new IOException();
            return true;
        }
    }
}
