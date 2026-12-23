using Android.Webkit;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TiktokStreakSaver.Services;
using TiktokStreakSaver.Streaks;
using NativeWebView = Android.Webkit.WebView;

namespace TiktokStreakSaver.Platforms.Android.Services;

internal sealed record TikTokAccountProfile(string Username, string DisplayName, byte[]? Photo);

internal static class AndroidTikTokAccount
{
    private const string ReadProfile = """
        (() => {
            if (location.origin !== 'https://www.tiktok.com') return null;
            try {
                const data = JSON.parse(document.getElementById('__UNIVERSAL_DATA_FOR_REHYDRATION__')?.textContent || '{}').__DEFAULT_SCOPE__;
                const path = location.pathname.replace(/\/$/, '') || '/';
                const owner = path === '/foryou' || path === '/';
                if (!owner && !path.startsWith('/@')) return null;
                const user = owner ? data?.['webapp.app-context']?.user : data?.['webapp.user-detail']?.userInfo?.user;
                if (!user) return null;
                const str = (...values) => values.find(v => typeof v === 'string' && v.length) || '';
                return [owner ? 'owner' : 'profile', str(user.uniqueId, user.unique_id),
                    str(user.nickName, user.nickname, user.displayName),
                    str(user.avatarLarger, user.avatarMedium, user.avatarThumb, user.avatarUrl, user.avatar)];
            } catch (_) { return null; }
        })()
        """;

    private static readonly HttpClient Photos = new(new HttpClientHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false
    }) { MaxResponseContentBufferSize = 4 * 1024 * 1024 };

    private sealed class ValueCallback(TaskCompletionSource<string> result) : Java.Lang.Object, IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value) => result.TrySetResult(value?.ToString() ?? "null");
    }

    private static string? Session() =>
        StreakApi.SessionFrom(CookieManager.Instance?.GetCookie("https://www.tiktok.com/foryou"));

    // Both tabs use the same short-lived, in-memory result. Never cache the cookie.
    private static (string Scope, DateTime Expires, TikTokAccountProfile Profile)? _cached;
    internal static void Clear() => _cached = null;
    internal static bool HasSession => Session() != null;

    private static bool IsHandle(string value) => value.Length is > 0 and <= 64 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_');

    private static bool IsPhotoUrl(Uri uri)
    {
        string[] domains = ["tiktokcdn.com", "tiktokcdn-us.com", "tiktokcdn-eu.com", "byteimg.com", "ibyteimg.com"];
        return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
            domains.Any(d => uri.Host.Equals(d, StringComparison.OrdinalIgnoreCase) ||
                uri.Host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<byte[]?> DownloadPhotoAsync(string url, CancellationToken token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsPhotoUrl(uri)) return null;
        try
        {
            using var response = await Photos.GetAsync(uri, token);
            if (!response.IsSuccessStatusCode ||
                response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                return null;
            return await response.Content.ReadAsByteArrayAsync(token);
        }
        catch (Exception) when (!token.IsCancellationRequested) { return null; }
    }

    // The WebView shares the login session. The app-context identifies the signed-in
    // account, and the matching profile page supplies its photo when needed.
    internal static async Task<TikTokAccountProfile?> LoadAsync(CancellationToken token, bool refresh = false)
    {
        string? session = Session();
        if (session == null) { Clear(); return null; }
        var scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(session)));
        if (_cached?.Scope != scope) Clear();
        if (!refresh && _cached is { } cached && cached.Expires > DateTime.UtcNow)
            return cached.Profile;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        NativeWebView? web = null;
        string? handle = null, name = null, photo = null;
        try
        {
            web = new NativeWebView(global::Android.App.Application.Context);
            web.ResumeTimers();
            TikTokWebViewHelper.ConfigureAndroidWebView(web,
                new SessionService().GetLoginUserAgent() ?? AppConstants.DesktopChromeUserAgent);
            web.Settings.MediaPlaybackRequiresUserGesture = true;
            web.SetWebViewClient(new WebViewClient());
            var density = global::Android.App.Application.Context.Resources?.DisplayMetrics?.Density ?? 1f;
            web.Layout(0, 0, (int)(1440 * density), (int)(2200 * density));
            web.LoadUrl("https://www.tiktok.com/foryou");
            while (!timeout.IsCancellationRequested && Session() == session)
            {
                await Task.Delay(500, timeout.Token);
                var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                web.EvaluateJavascript(ReadProfile, new ValueCallback(result));
                var json = await result.Task.WaitAsync(timeout.Token);
                var row = JsonSerializer.Deserialize<string[]>(json);
                if (row is not { Length: 4 } || !IsHandle(row[1])) continue;
                if (handle == null && row[0] == "owner")
                {
                    handle = row[1];
                    name = row[2];
                    photo = row[3];
                    if (!string.IsNullOrWhiteSpace(name) && Uri.TryCreate(photo, UriKind.Absolute, out var uri)
                        && IsPhotoUrl(uri)) break;
                    web.LoadUrl("https://www.tiktok.com/@" + handle);
                }
                else if (handle != null && row[0] == "profile" &&
                         handle.Equals(row[1], StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(row[2])) name = row[2];
                    if (!string.IsNullOrWhiteSpace(row[3])) photo = row[3];
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        catch (JsonException) { }
        finally
        {
            web?.StopLoading();
            web?.Destroy();
            web?.Dispose();
        }

        token.ThrowIfCancellationRequested();
        if (Session() != session) return null;
        if (handle == null) return _cached?.Profile;
        byte[]? image = null;
        if (!string.IsNullOrWhiteSpace(photo))
        {
            using var photoTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            photoTimeout.CancelAfter(TimeSpan.FromSeconds(8));
            try { image = await DownloadPhotoAsync(photo, photoTimeout.Token); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }
        token.ThrowIfCancellationRequested();
        if (Session() != session) return null;
        var account = new TikTokAccountProfile(handle, string.IsNullOrWhiteSpace(name) ? handle : name, image);
        _cached = (scope, DateTime.UtcNow.AddMinutes(5), account);
        return account;
    }
}
