using TiktokStreakSaver.Services;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class UpdateChannelPolicyTests
{
    private static UpdateCandidate Candidate(
        string tag,
        bool isPrerelease = false,
        bool isDraft = false,
        bool hasApk = true,
        bool hasIpa = false)
    {
        var version = ParsedAppVersion.TryParse(tag, out var parsed) ? parsed.NormalizedString : tag;
        return new UpdateCandidate(
            TagName: tag,
            Version: version,
            IsPrerelease: isPrerelease,
            IsDraft: isDraft,
            Body: $"Notes for {tag}",
            HtmlUrl: $"https://github.com/Jon2G/TiktokStreakSaver/releases/tag/{tag}",
            ApkDownloadUrl: hasApk ? $"https://example.com/{tag}.apk" : null,
            IpaDownloadUrl: hasIpa ? $"https://example.com/{tag}.ipa" : null);
    }

    private static bool HasApk(UpdateCandidate candidate) => !string.IsNullOrEmpty(candidate.ApkDownloadUrl);

    [Theory]
    [InlineData(null, UpdateChannel.Stable)]
    [InlineData("", UpdateChannel.Stable)]
    [InlineData("   ", UpdateChannel.Stable)]
    [InlineData("stable", UpdateChannel.Stable)]
    [InlineData("STABLE", UpdateChannel.Stable)]
    [InlineData("beta", UpdateChannel.Stable)]
    [InlineData("corrupt_value", UpdateChannel.Stable)]
    [InlineData("canary", UpdateChannel.Canary)]
    [InlineData("CANARY", UpdateChannel.Canary)]
    [InlineData("  Canary  ", UpdateChannel.Canary)]
    public void ParseChannel_DefaultsToStableExceptCanary(string? raw, UpdateChannel expected)
    {
        Assert.Equal(expected, UpdateChannelPolicy.ParseChannel(raw));
    }

    [Theory]
    [InlineData("2.5.0-canary.1", UpdateChannel.Canary)]
    [InlineData("v2.5.0-canary.10", UpdateChannel.Canary)]
    [InlineData("2.4.0", UpdateChannel.Stable)]
    [InlineData("v2.5.0", UpdateChannel.Stable)]
    [InlineData(null, UpdateChannel.Stable)]
    [InlineData("", UpdateChannel.Stable)]
    [InlineData("invalid", UpdateChannel.Stable)]
    public void GetDefaultChannelForVersion_FollowsBuildChannel(string? version, UpdateChannel expected)
    {
        Assert.Equal(expected, UpdateChannelPolicy.GetDefaultChannelForVersion(version));
    }

    [Theory]
    [InlineData(null, "2.5.0-canary.1", UpdateChannel.Canary)]
    [InlineData("", "2.5.0-canary.1", UpdateChannel.Canary)]
    [InlineData("   ", "2.5.0-canary.1", UpdateChannel.Canary)]
    [InlineData("stable", "2.5.0-canary.1", UpdateChannel.Stable)]
    [InlineData("STABLE", "2.5.0-canary.1", UpdateChannel.Stable)]
    [InlineData("corrupt", "2.5.0-canary.1", UpdateChannel.Stable)]
    [InlineData(null, "2.4.0", UpdateChannel.Stable)]
    [InlineData("canary", "2.4.0", UpdateChannel.Canary)]
    [InlineData("", "invalid", UpdateChannel.Stable)]
    public void ParseChannel_WithInstalledVersion_HonorsExplicitChoiceAndDefaultsByBuild(
        string? stored,
        string? installedVersion,
        UpdateChannel expected)
    {
        Assert.Equal(expected, UpdateChannelPolicy.ParseChannel(stored, installedVersion));
    }

    [Fact]
    public void ToStorageValue_MapsExpectedStrings()
    {
        Assert.Equal("stable", UpdateChannelPolicy.ToStorageValue(UpdateChannel.Stable));
        Assert.Equal("canary", UpdateChannelPolicy.ToStorageValue(UpdateChannel.Canary));
        Assert.Equal("stable", UpdateChannelPolicy.ToStorageValue((UpdateChannel)99));
    }

    [Theory]
    [InlineData("2.4.0", 2, 4, 0, null, "2.4.0")]
    [InlineData("v2.4.0", 2, 4, 0, null, "2.4.0")]
    [InlineData("  V2.4.0  ", 2, 4, 0, null, "2.4.0")]
    [InlineData("v2.5.0-canary.1", 2, 5, 0, 1, "2.5.0-canary.1")]
    [InlineData("2.5.0-canary.10", 2, 5, 0, 10, "2.5.0-canary.10")]
    public void TryParse_ValidVersions(
        string raw,
        int major,
        int minor,
        int patch,
        int? canary,
        string normalized)
    {
        Assert.True(ParsedAppVersion.TryParse(raw, out var parsed));
        Assert.Equal(major, parsed.Major);
        Assert.Equal(minor, parsed.Minor);
        Assert.Equal(patch, parsed.Patch);
        Assert.Equal(canary, parsed.CanaryNumber);
        Assert.Equal(canary.HasValue, parsed.IsPrerelease);
        Assert.Equal(normalized, parsed.NormalizedString);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("2.4")]
    [InlineData("2.4.0.0")]
    [InlineData("-1.0.0")]
    [InlineData("2.-1.0")]
    [InlineData("2.0.-1")]
    [InlineData("v2.5.0-beta.1")]
    [InlineData("v2.5.0-rc.1")]
    [InlineData("ios-v0.1.5")]
    [InlineData("v2.5.0-canary.0")]
    [InlineData("v2.5.0-canary.abc")]
    [InlineData("v2.5.0-canary.-1")]
    [InlineData("v2.5.0-canary.")]
    [InlineData("v2.5.0-CANARY.1")]
    public void TryParse_InvalidVersions_ReturnsFalse(string? raw)
    {
        Assert.False(ParsedAppVersion.TryParse(raw, out _));
    }

    [Fact]
    public void CompareTo_OrdersStableAndCanaryNumerically()
    {
        Assert.True(ParsedAppVersion.TryParse("2.5.0-canary.2", out var canary2));
        Assert.True(ParsedAppVersion.TryParse("2.5.0-canary.9", out var canary9));
        Assert.True(ParsedAppVersion.TryParse("2.5.0-canary.10", out var canary10));
        Assert.True(ParsedAppVersion.TryParse("2.5.0", out var stable250));
        Assert.True(ParsedAppVersion.TryParse("2.5.1-canary.1", out var nextCanary));

        Assert.True(stable250 > canary9);
        Assert.True(canary10 > canary2);
        Assert.True(nextCanary > stable250);
    }

    [Fact]
    public void ComputeAndroidVersionCode_IsStrictlyMonotonicFromLegacy()
    {
        const int legacy240 = 20400;
        var ordered = new[]
        {
            new ParsedAppVersion(2, 5, 0, 1),
            new ParsedAppVersion(2, 5, 0, 2),
            new ParsedAppVersion(2, 5, 0, null),
            new ParsedAppVersion(2, 5, 1, 1),
            new ParsedAppVersion(2, 5, 1, null)
        };

        var previous = legacy240;
        foreach (var version in ordered)
        {
            var code = UpdateChannelPolicy.ComputeAndroidVersionCode(version);
            Assert.True(code > previous, $"{version} ({code}) should exceed {previous}");
            previous = code;
        }
    }

    [Theory]
    [InlineData(-1, 0, 0, null)]
    [InlineData(2, 100, 0, null)]
    [InlineData(2, 0, 100, null)]
    [InlineData(2, 5, 0, 0)]
    [InlineData(2, 5, 0, 999)]
    [InlineData(215, 0, 0, null)]
    public void ComputeAndroidVersionCode_OutOfRange_Throws(int major, int minor, int patch, int? canary)
    {
        var version = new ParsedAppVersion(major, minor, patch, canary);
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdateChannelPolicy.ComputeAndroidVersionCode(version));
    }

    [Fact]
    public void Evaluate_Stable_IgnoresPrereleasesAndPicksHighestStable()
    {
        var releases = new[]
        {
            Candidate("v2.3.0"),
            Candidate("v2.4.0"),
            Candidate("v2.5.0-canary.1", isPrerelease: true),
            Candidate("v2.5.0-canary.2", isPrerelease: true)
        };

        var result = UpdateChannelPolicy.Evaluate(releases, "2.3.0", UpdateChannel.Stable, HasApk);

        Assert.Equal(UpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal("v2.4.0", result.TargetRelease?.TagName);
        Assert.Equal("v2.4.0", result.LatestStableRelease?.TagName);
    }

    [Fact]
    public void Evaluate_Canary_PicksHighestAcrossCanaryAndStable()
    {
        var releasesWithNewerCanary = new[]
        {
            Candidate("v2.4.0"),
            Candidate("v2.5.0-canary.2", isPrerelease: true),
            Candidate("v2.5.0-canary.10", isPrerelease: true)
        };

        var canaryResult = UpdateChannelPolicy.Evaluate(releasesWithNewerCanary, "2.4.0", UpdateChannel.Canary, HasApk);
        Assert.Equal(UpdateStatus.UpdateAvailable, canaryResult.Status);
        Assert.Equal("v2.5.0-canary.10", canaryResult.TargetRelease?.TagName);
        Assert.Equal("v2.4.0", canaryResult.LatestStableRelease?.TagName);

        var releasesWithNewerStable = new[]
        {
            Candidate("v2.4.0"),
            Candidate("v2.5.0-canary.2", isPrerelease: true),
            Candidate("v2.5.0", isPrerelease: false)
        };

        var stableSupersedesResult = UpdateChannelPolicy.Evaluate(
            releasesWithNewerStable, "2.5.0-canary.2", UpdateChannel.Canary, HasApk);
        Assert.Equal(UpdateStatus.UpdateAvailable, stableSupersedesResult.Status);
        Assert.Equal("v2.5.0", stableSupersedesResult.TargetRelease?.TagName);
        Assert.Equal("v2.5.0", stableSupersedesResult.LatestStableRelease?.TagName);
    }

    [Fact]
    public void Evaluate_IgnoresDraftsMalformedMisflaggedAndMissingAssets()
    {
        var releases = new[]
        {
            Candidate("v2.4.0"),
            Candidate("v2.6.0", isDraft: true),
            Candidate("v2.6.0-beta.1", isPrerelease: true),
            Candidate("ios-v9.9.9"),
            Candidate("v2.5.0-canary.1", isPrerelease: false),
            Candidate("v2.5.0", isPrerelease: true),
            Candidate("v2.7.0-canary.1", isPrerelease: true, hasApk: false, hasIpa: true)
        };

        var canaryResult = UpdateChannelPolicy.Evaluate(releases, "2.4.0", UpdateChannel.Canary, HasApk);
        Assert.Equal(UpdateStatus.UpToDate, canaryResult.Status);
        Assert.Null(canaryResult.TargetRelease);
        Assert.Equal("v2.4.0", canaryResult.LatestStableRelease?.TagName);
    }

    [Fact]
    public void Evaluate_SwitchBackFromCanaryToStable_AheadOfStable()
    {
        var releases = new[]
        {
            Candidate("v2.4.0"),
            Candidate("v2.5.0-canary.2", isPrerelease: true)
        };

        var result = UpdateChannelPolicy.Evaluate(releases, "2.5.0-canary.2", UpdateChannel.Stable, HasApk);

        Assert.Equal(UpdateStatus.AheadOfStable, result.Status);
        Assert.Null(result.TargetRelease);
        Assert.Equal("v2.4.0", result.LatestStableRelease?.TagName);
    }

    [Fact]
    public void Evaluate_SwitchBackFromCanaryToStable_NoStableRelease_AheadOfStableWithNullLink()
    {
        var releases = new[]
        {
            Candidate("v2.5.0-canary.2", isPrerelease: true)
        };

        var result = UpdateChannelPolicy.Evaluate(releases, "2.5.0-canary.2", UpdateChannel.Stable, HasApk);

        Assert.Equal(UpdateStatus.AheadOfStable, result.Status);
        Assert.Null(result.TargetRelease);
        Assert.Null(result.LatestStableRelease);
    }

    [Fact]
    public void Evaluate_SwitchBackFromCanaryToStable_MatchingStableAvailable_OffersUpdate()
    {
        var releases = new[]
        {
            Candidate("v2.4.0"),
            Candidate("v2.5.0-canary.1", isPrerelease: true),
            Candidate("v2.5.0")
        };

        var result = UpdateChannelPolicy.Evaluate(releases, "2.5.0-canary.1", UpdateChannel.Stable, HasApk);

        Assert.Equal(UpdateStatus.UpdateAvailable, result.Status);
        Assert.Equal("v2.5.0", result.TargetRelease?.TagName);
        Assert.Equal("v2.5.0", result.LatestStableRelease?.TagName);
    }

    [Fact]
    public void Evaluate_CanaryCurrentOnStable_NewerStableWithoutAsset_IsUpToDateNotAhead()
    {
        var releases = new[]
        {
            Candidate("v2.4.0"),
            Candidate("v2.5.0", hasApk: false)
        };

        var result = UpdateChannelPolicy.Evaluate(releases, "2.5.0-canary.2", UpdateChannel.Stable, HasApk);

        Assert.Equal(UpdateStatus.UpToDate, result.Status);
        Assert.Null(result.TargetRelease);
        Assert.Equal("v2.5.0", result.LatestStableRelease?.TagName);
    }

    [Fact]
    public void Evaluate_CanaryWithNoNewerRelease_IsUpToDate()
    {
        var releases = new[]
        {
            Candidate("v2.4.0"),
            Candidate("v2.3.0")
        };

        var result = UpdateChannelPolicy.Evaluate(releases, "2.4.0", UpdateChannel.Canary, HasApk);

        Assert.Equal(UpdateStatus.UpToDate, result.Status);
        Assert.Null(result.TargetRelease);
        Assert.Equal("v2.4.0", result.LatestStableRelease?.TagName);
    }

    [Fact]
    public void Evaluate_MalformedCurrentVersion_ReturnsUnavailable()
    {
        var releases = new[] { Candidate("v2.4.0") };

        var result = UpdateChannelPolicy.Evaluate(releases, "dev-build", UpdateChannel.Stable, HasApk);

        Assert.Equal(UpdateStatus.Unavailable, result.Status);
        Assert.Null(result.TargetRelease);
        Assert.Null(result.LatestStableRelease);
        Assert.Null(result.CurrentVersion);
    }
}
