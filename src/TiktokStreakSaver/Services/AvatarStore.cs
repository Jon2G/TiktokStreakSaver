namespace TiktokStreakSaver.Services;

/// <summary>Keeps a local copy of each friend's profile picture (TikTok's image links expire).</summary>
public static class AvatarStore
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private static string PathFor(string friendId) =>
        Path.Combine(FileSystem.AppDataDirectory, "avatars", Path.GetFileName(friendId) + ".img");

    public static string? Find(string friendId)
    {
        var path = PathFor(friendId);
        return File.Exists(path) ? path : null;
    }

    public static async Task SaveAsync(string friendId, string url)
    {
        if (!StreakInsights.IsTikTokImageUrl(url)) return;
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            if (bytes.Length is 0 or > MaxBytes) return;
            var path = PathFor(friendId);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Avatar download failed: {ex.Message}");
        }
    }

    public static void Delete(string friendId)
    {
        try { File.Delete(PathFor(friendId)); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Avatar delete failed: {ex.Message}"); }
    }
}
