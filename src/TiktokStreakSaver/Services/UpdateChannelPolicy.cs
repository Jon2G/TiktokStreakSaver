using System.Globalization;

namespace TiktokStreakSaver.Services;

public enum UpdateChannel
{
    Stable,
    Canary
}

public enum UpdateStatus
{
    UpToDate,
    UpdateAvailable,
    AheadOfStable,
    Unavailable
}

public readonly record struct ParsedAppVersion(int Major, int Minor, int Patch, int? CanaryNumber)
    : IComparable<ParsedAppVersion>
{
    private const string CanaryPrefix = "canary.";

    public bool IsPrerelease => CanaryNumber.HasValue;

    public string NormalizedString => CanaryNumber.HasValue
        ? $"{Major}.{Minor}.{Patch}-canary.{CanaryNumber.Value}"
        : $"{Major}.{Minor}.{Patch}";

    public static bool TryParse(string? raw, out ParsedAppVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var span = raw.AsSpan().Trim();
        if (span.Length > 0 && (span[0] == 'v' || span[0] == 'V'))
            span = span[1..];

        int? canaryNumber = null;
        var dashIndex = span.IndexOf('-');
        ReadOnlySpan<char> basePart;

        if (dashIndex >= 0)
        {
            basePart = span[..dashIndex];
            var suffix = span[(dashIndex + 1)..];
            if (!suffix.StartsWith(CanaryPrefix, StringComparison.Ordinal))
                return false;

            var canaryDigits = suffix[CanaryPrefix.Length..];
            if (!AllAsciiDigits(canaryDigits) ||
                !int.TryParse(canaryDigits, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedCanary) ||
                parsedCanary < 1)
            {
                return false;
            }

            canaryNumber = parsedCanary;
        }
        else
        {
            basePart = span;
        }

        if (!TryParseCoreSegments(basePart, out var major, out var minor, out var patch))
            return false;

        version = new ParsedAppVersion(major, minor, patch, canaryNumber);
        return true;
    }

    public int CompareTo(ParsedAppVersion other)
    {
        var cmp = Major.CompareTo(other.Major);
        if (cmp != 0) return cmp;

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0) return cmp;

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0) return cmp;

        // Stable outranks prereleases sharing the same X.Y.Z base.
        return (CanaryNumber, other.CanaryNumber) switch
        {
            (null, null) => 0,
            (null, not null) => 1,
            (not null, null) => -1,
            (int a, int b) => a.CompareTo(b)
        };
    }

    public static bool operator <(ParsedAppVersion left, ParsedAppVersion right) => left.CompareTo(right) < 0;
    public static bool operator >(ParsedAppVersion left, ParsedAppVersion right) => left.CompareTo(right) > 0;
    public static bool operator <=(ParsedAppVersion left, ParsedAppVersion right) => left.CompareTo(right) <= 0;
    public static bool operator >=(ParsedAppVersion left, ParsedAppVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => NormalizedString;

    private static bool TryParseCoreSegments(ReadOnlySpan<char> basePart, out int major, out int minor, out int patch)
    {
        major = minor = patch = 0;

        var firstDot = basePart.IndexOf('.');
        if (firstDot <= 0)
            return false;

        var rest = basePart[(firstDot + 1)..];
        var secondDot = rest.IndexOf('.');
        if (secondDot <= 0)
            return false;

        var patchPart = rest[(secondDot + 1)..];
        if (patchPart.IndexOf('.') >= 0)
            return false;

        var majorPart = basePart[..firstDot];
        var minorPart = rest[..secondDot];

        return AllAsciiDigits(majorPart) &&
               AllAsciiDigits(minorPart) &&
               AllAsciiDigits(patchPart) &&
               int.TryParse(majorPart, NumberStyles.None, CultureInfo.InvariantCulture, out major) &&
               int.TryParse(minorPart, NumberStyles.None, CultureInfo.InvariantCulture, out minor) &&
               int.TryParse(patchPart, NumberStyles.None, CultureInfo.InvariantCulture, out patch);
    }

    private static bool AllAsciiDigits(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
            return false;

        foreach (var ch in value)
        {
            if ((uint)(ch - '0') > 9)
                return false;
        }

        return true;
    }
}

public sealed record UpdateCandidate(
    string TagName,
    string Version,
    bool IsPrerelease,
    bool IsDraft,
    string Body,
    string HtmlUrl,
    string? ApkDownloadUrl,
    string? IpaDownloadUrl);

public sealed record UpdateEvaluation(
    UpdateStatus Status,
    UpdateCandidate? TargetRelease,
    UpdateCandidate? LatestStableRelease,
    ParsedAppVersion? CurrentVersion);

public static class UpdateChannelPolicy
{
    public const string StableStorageValue = "stable";
    public const string CanaryStorageValue = "canary";

    public static UpdateChannel GetDefaultChannelForVersion(string? installedVersionRaw) =>
        ParsedAppVersion.TryParse(installedVersionRaw, out var parsed) && parsed.IsPrerelease
            ? UpdateChannel.Canary
            : UpdateChannel.Stable;

    public static UpdateChannel ParseChannel(string? raw) => ParseChannel(raw, null);

    public static UpdateChannel ParseChannel(string? raw, string? installedVersionRaw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return GetDefaultChannelForVersion(installedVersionRaw);

        var trimmed = raw.Trim();
        if (trimmed.Equals(CanaryStorageValue, StringComparison.OrdinalIgnoreCase))
            return UpdateChannel.Canary;

        if (trimmed.Equals(StableStorageValue, StringComparison.OrdinalIgnoreCase))
            return UpdateChannel.Stable;

        return UpdateChannel.Stable;
    }

    public static string ToStorageValue(UpdateChannel channel) =>
        channel == UpdateChannel.Canary ? CanaryStorageValue : StableStorageValue;

    public static int ComputeAndroidVersionCode(ParsedAppVersion version)
    {
        if (version.Major < 0)
            throw new ArgumentOutOfRangeException(nameof(version), version.Major, "Major version must be non-negative.");
        if (version.Minor is < 0 or > 99)
            throw new ArgumentOutOfRangeException(nameof(version), version.Minor, "Minor version must be between 0 and 99.");
        if (version.Patch is < 0 or > 99)
            throw new ArgumentOutOfRangeException(nameof(version), version.Patch, "Patch version must be between 0 and 99.");
        if (version.CanaryNumber is < 1 or > 998)
            throw new ArgumentOutOfRangeException(nameof(version), version.CanaryNumber, "Canary number must be between 1 and 998.");

        long code = (long)version.Major * 10_000_000L
                    + (long)version.Minor * 100_000L
                    + (long)version.Patch * 1_000L
                    + (version.CanaryNumber ?? 999);

        if (code > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(version), version.NormalizedString, "Computed Android versionCode exceeds Int32.MaxValue.");

        return (int)code;
    }

    public static UpdateEvaluation Evaluate(
        IEnumerable<UpdateCandidate> releases,
        string? currentVersionRaw,
        UpdateChannel channel,
        Func<UpdateCandidate, bool> hasPlatformAsset)
    {
        ArgumentNullException.ThrowIfNull(releases);
        ArgumentNullException.ThrowIfNull(hasPlatformAsset);

        if (!ParsedAppVersion.TryParse(currentVersionRaw, out var current))
            return new UpdateEvaluation(UpdateStatus.Unavailable, null, null, null);

        UpdateCandidate? highestStable = null;
        ParsedAppVersion highestStableVersion = default;
        bool highestStableHasAsset = false;

        UpdateCandidate? highestInstallableStable = null;
        ParsedAppVersion highestInstallableStableVersion = default;

        UpdateCandidate? highestInstallableAny = null;
        ParsedAppVersion highestInstallableAnyVersion = default;

        foreach (var candidate in releases)
        {
            if (candidate.IsDraft)
                continue;

            if (!ParsedAppVersion.TryParse(candidate.TagName, out var parsed))
                continue;

            // Reject tags whose GitHub prerelease flag disagrees with the tag suffix.
            if (candidate.IsPrerelease != parsed.IsPrerelease)
                continue;

            var hasAsset = hasPlatformAsset(candidate);

            if (!parsed.IsPrerelease)
            {
                if (highestStable is null ||
                    parsed > highestStableVersion ||
                    (parsed == highestStableVersion && hasAsset && !highestStableHasAsset))
                {
                    highestStable = candidate;
                    highestStableVersion = parsed;
                    highestStableHasAsset = hasAsset;
                }

                if (hasAsset && (highestInstallableStable is null || parsed > highestInstallableStableVersion))
                {
                    highestInstallableStable = candidate;
                    highestInstallableStableVersion = parsed;
                }
            }

            if (hasAsset && (highestInstallableAny is null || parsed > highestInstallableAnyVersion))
            {
                highestInstallableAny = candidate;
                highestInstallableAnyVersion = parsed;
            }
        }

        if (channel == UpdateChannel.Canary)
        {
            if (highestInstallableAny is not null && highestInstallableAnyVersion > current)
                return new UpdateEvaluation(UpdateStatus.UpdateAvailable, highestInstallableAny, highestStable, current);

            return new UpdateEvaluation(UpdateStatus.UpToDate, null, highestStable, current);
        }

        if (highestInstallableStable is not null && highestInstallableStableVersion > current)
            return new UpdateEvaluation(UpdateStatus.UpdateAvailable, highestInstallableStable, highestStable, current);

        if (current.IsPrerelease && (highestStable is null || current > highestStableVersion))
            return new UpdateEvaluation(UpdateStatus.AheadOfStable, null, highestStable, current);

        return new UpdateEvaluation(UpdateStatus.UpToDate, null, highestStable, current);
    }
}
