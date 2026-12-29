using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace TiktokStreakSaver.Services;

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class GitHubAsset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class GitHubRelease
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; set; } = string.Empty;

    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    [JsonPropertyName("assets")]
    public GitHubAsset[] Assets { get; set; } = [];
}

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class UpdateInfo
{
    public bool HasUpdate { get; set; }
    public string LatestVersion { get; set; } = string.Empty;
    public string Changelog { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public string? ApkDownloadUrl { get; set; }
    public string? IpaDownloadUrl { get; set; }
    public UpdateStatus Status { get; set; } = UpdateStatus.Unavailable;
    public bool IsPrerelease { get; set; }
    public string? LatestStableVersion { get; set; }
    public string? LatestStableUrl { get; set; }
}

/// <summary>
/// Checks GitHub releases for updates (Jon2G/TiktokStreakSaver).
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class UpdateService
{
    private static readonly HttpClient HttpClient = new();
    private const string RepoOwner = "Jon2G";
    private const string RepoName = "TiktokStreakSaver";
    private const string GitHubAcceptHeader = "application/vnd.github+json";
    private static readonly string ApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=30";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private static readonly SemaphoreSlim CacheLock = new(1, 1);
    private static GitHubRelease[]? _cachedReleases;
    private static string? _cachedETag;
    private static DateTimeOffset _cacheExpiresAt;

    static UpdateService()
    {
        HttpClient.DefaultRequestHeaders.Add("User-Agent", "TiktokStreakSaver/1.0");
        HttpClient.DefaultRequestHeaders.Add("Accept", GitHubAcceptHeader);
        HttpClient.Timeout = TimeSpan.FromSeconds(10);
    }

    public Task<UpdateInfo?> CheckForUpdatesAsync() =>
        CheckForUpdatesAsync(new SettingsService().GetUpdateChannel(), forceRefresh: false);

    public async Task<UpdateInfo?> CheckForUpdatesAsync(UpdateChannel channel, bool forceRefresh = false)
    {
        try
        {
            var releases = await FetchReleasesAsync(forceRefresh).ConfigureAwait(false);
            if (releases == null)
                return null;

            var candidates = releases.Select(MapCandidate).ToArray();
            var evaluation = UpdateChannelPolicy.Evaluate(
                candidates,
                AppInfo.Current.VersionString,
                channel,
                HasPlatformAsset);

            if (evaluation.Status == UpdateStatus.Unavailable)
                return null;

            var displayRelease = evaluation.TargetRelease ?? evaluation.LatestStableRelease;

            return new UpdateInfo
            {
                HasUpdate = evaluation.Status == UpdateStatus.UpdateAvailable,
                Status = evaluation.Status,
                LatestVersion = displayRelease?.Version ?? string.Empty,
                Changelog = displayRelease?.Body ?? string.Empty,
                ReleaseUrl = displayRelease?.HtmlUrl ?? string.Empty,
                ApkDownloadUrl = displayRelease?.ApkDownloadUrl,
                IpaDownloadUrl = displayRelease?.IpaDownloadUrl,
                IsPrerelease = evaluation.TargetRelease?.IsPrerelease ?? false,
                LatestStableVersion = evaluation.LatestStableRelease?.Version,
                LatestStableUrl = evaluation.LatestStableRelease?.HtmlUrl
            };
        }
        catch
        {
            return null;
        }
    }

    private static async Task<GitHubRelease[]?> FetchReleasesAsync(bool forceRefresh)
    {
        await CacheLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _cachedReleases != null && DateTimeOffset.UtcNow < _cacheExpiresAt)
                return _cachedReleases;

            using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            // Send If-None-Match even on forceRefresh so a 304 avoids spending rate-limit quota.
            if (!string.IsNullOrEmpty(_cachedETag) && _cachedReleases != null)
                request.Headers.TryAddWithoutValidation("If-None-Match", _cachedETag);

            using var response = await HttpClient.SendAsync(request).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotModified && _cachedReleases != null)
            {
                _cacheExpiresAt = DateTimeOffset.UtcNow + CacheTtl;
                return _cachedReleases;
            }

            if (!response.IsSuccessStatusCode)
                return null;

            var releases = await response.Content
                .ReadFromJsonAsync(AppJsonContext.Default.GitHubReleaseArray)
                .ConfigureAwait(false);

            if (releases == null)
                return null;

            _cachedReleases = releases;
            _cachedETag = response.Headers.ETag?.ToString();
            _cacheExpiresAt = DateTimeOffset.UtcNow + CacheTtl;
            return releases;
        }
        finally
        {
            CacheLock.Release();
        }
    }

    private static UpdateCandidate MapCandidate(GitHubRelease release)
    {
        var assets = release.Assets ?? [];
        var apkAsset = assets.FirstOrDefault(a =>
            a.Name.StartsWith("StreakSaver-", StringComparison.OrdinalIgnoreCase) &&
            a.Name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            ?? assets.FirstOrDefault(a =>
                a.Name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase));

        var ipaAsset = assets.FirstOrDefault(a =>
            a.Name.EndsWith(".ipa", StringComparison.OrdinalIgnoreCase));

        var versionStr = ParsedAppVersion.TryParse(release.TagName, out var parsed)
            ? parsed.NormalizedString
            : release.TagName.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? release.TagName[1..]
                : release.TagName;

        return new UpdateCandidate(
            release.TagName,
            versionStr,
            release.Prerelease,
            release.Draft,
            release.Body,
            release.HtmlUrl,
            apkAsset?.BrowserDownloadUrl,
            ipaAsset?.BrowserDownloadUrl);
    }

    private static bool HasPlatformAsset(UpdateCandidate candidate)
    {
#if IOS
        return candidate.IpaDownloadUrl != null;
#else
        return !string.IsNullOrEmpty(candidate.ApkDownloadUrl);
#endif
    }

    public async Task<string?> DownloadApkAsync(string url, string version, IProgress<double> progress, CancellationToken cancellationToken = default)
    {
        try
        {
            string fileName = $"StreakSaver-{version}.apk";
            string destPath = Path.Combine(FileSystem.CacheDirectory, fileName);

            using var downloadClient = new HttpClient();
            downloadClient.DefaultRequestHeaders.Add("User-Agent", "TiktokStreakSaver/1.0");
            downloadClient.Timeout = TimeSpan.FromMinutes(10);

            using var response = await downloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? -1;
            long downloadedBytes = 0;

            using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var fileStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

            byte[] buffer = new byte[8192];
            int bytesRead;
            while ((bytesRead = await contentStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                downloadedBytes += bytesRead;
                if (totalBytes > 0)
                    progress.Report((double)downloadedBytes / totalBytes);
            }

            return destPath;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> GetChangelogForVersionAsync(string version)
    {
        try
        {
            string tag = version.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? version : $"v{version}";
            string url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/tags/{tag}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("User-Agent", "TiktokStreakSaver/1.0");

            using var response = await HttpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode) return null;

            var release = await response.Content.ReadFromJsonAsync(AppJsonContext.Default.GitHubRelease);
            return string.IsNullOrWhiteSpace(release?.Body) ? null : release.Body;
        }
        catch
        {
            return null;
        }
    }
}
