namespace TiktokStreakSaver.Services;

/// <summary>
/// Keeps a local copy of each friend's profile picture (TikTok's image links expire),
/// and a strictly separate local file for the logged-in user's own profile picture.
/// </summary>
public static class AvatarStore
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private static string PathFor(string friendId) =>
        Path.Combine(FileSystem.AppDataDirectory, "avatars", Path.GetFileName(friendId) + ".img");

    public static string SelfPath =>
        Path.Combine(FileSystem.AppDataDirectory, "self_avatar.img");

    public static string? Find(string friendId)
    {
        if (string.IsNullOrWhiteSpace(friendId)) return null;
        var path = PathFor(friendId);
        return File.Exists(path) ? path : null;
    }

    public static string? FindSelf()
    {
        var path = SelfPath;
        return File.Exists(path) ? path : null;
    }

    public static Task SaveAsync(string friendId, string url)
    {
        if (string.IsNullOrWhiteSpace(friendId)) return Task.CompletedTask;
        return SaveToPathAsync(PathFor(friendId), url);
    }

    public static async Task<string?> SaveSelfAsync(string url)
    {
        var saved = await SaveToPathInternalAsync(SelfPath, url);
        return saved ? SelfPath : null;
    }

    private static Task SaveToPathAsync(string path, string url) => SaveToPathInternalAsync(path, url);

    private static async Task<bool> SaveToPathInternalAsync(string path, string url)
    {
        if (!StreakInsights.IsTikTokImageUrl(url)) return false;
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode) return false;
            if (response.Content.Headers.ContentLength > MaxBytes) return false;

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var ms = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0)
            {
                if (ms.Length + read > MaxBytes) return false;
                ms.Write(buffer, 0, read);
            }
            if (ms.Length == 0) return false;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, ms.ToArray());
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Avatar download failed: {ex.Message}");
            return false;
        }
    }

    public static void Delete(string friendId)
    {
        if (string.IsNullOrWhiteSpace(friendId)) return;
        try { File.Delete(PathFor(friendId)); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Avatar delete failed: {ex.Message}"); }
    }

    public static void DeleteSelf()
    {
        try { File.Delete(SelfPath); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Self avatar delete failed: {ex.Message}"); }
    }
}
