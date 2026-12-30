using System.Globalization;
using System.Text.Json;

namespace TiktokStreakSaver.Services;

public sealed record SelfProfileDisplay(
    string? ImagePath,
    string FallbackText,
    string GreetingName,
    string? HandleText);

public sealed record ParsedCurrentUser(string Username, string? AvatarUrl);

/// <summary>
/// Pure rules for choosing the current logged-in user's icon, greeting, and handle.
/// Never falls back to a friend's saved avatar.
/// </summary>
public static class SelfProfilePolicy
{
    public const string DefaultGlyph = "👤";
    public const string DefaultName = "User";

    /// <summary>
    /// Rejects any path stored inside the friend-avatars directory so a friend's picture
    /// can never be displayed as the logged-in user's own icon.
    /// </summary>
    public static bool IsSelfAvatarPathSafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var normalized = path.Replace('\\', '/');
        if (normalized.Contains("/avatars/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("avatars/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static SelfProfileDisplay ResolveDisplay(
        bool isLoggedIn,
        string? tiktokUsername,
        string? customDisplayName,
        string? selfAvatarPath,
        string? customPhotoPath,
        Func<string, bool> fileExists)
    {
        var normalizedHandle = isLoggedIn && DirectMessagePolicy.TryNormalizeUsername(tiktokUsername, out var u, out _)
            ? u
            : null;

        var cleanCustomName = string.IsNullOrWhiteSpace(customDisplayName)
            ? null
            : customDisplayName.Trim();
        var hasMeaningfulCustomName = cleanCustomName != null &&
                                      !cleanCustomName.Equals(DefaultName, StringComparison.OrdinalIgnoreCase);

        string greetingName = hasMeaningfulCustomName
            ? cleanCustomName!
            : normalizedHandle != null
                ? $"@{normalizedHandle}"
                : DefaultName;

        string? imagePath = null;
        if (IsSelfAvatarPathSafe(customPhotoPath) && fileExists(customPhotoPath!))
        {
            imagePath = customPhotoPath;
        }
        else if (isLoggedIn && IsSelfAvatarPathSafe(selfAvatarPath) && fileExists(selfAvatarPath!))
        {
            imagePath = selfAvatarPath;
        }

        string fallbackText = DefaultGlyph;
        if (imagePath == null)
        {
            var initialSource = normalizedHandle ?? (hasMeaningfulCustomName ? cleanCustomName : null);
            if (!string.IsNullOrWhiteSpace(initialSource))
                fallbackText = StringInfo.GetNextTextElement(initialSource.Trim().TrimStart('@')).ToUpperInvariant();
        }

        return new SelfProfileDisplay(
            ImagePath: imagePath,
            FallbackText: fallbackText,
            GreetingName: greetingName,
            HandleText: normalizedHandle != null ? $"@{normalizedHandle}" : null);
    }

    public static ParsedCurrentUser? ParseCurrentUserPayload(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            var rawUsername = doc.RootElement.TryGetProperty("username", out var uProp) && uProp.ValueKind == JsonValueKind.String
                ? uProp.GetString()
                : null;
            if (!DirectMessagePolicy.TryNormalizeUsername(rawUsername, out var username, out _))
                return null;

            string? avatarUrl = null;
            if (doc.RootElement.TryGetProperty("avatarUrl", out var aProp) && aProp.ValueKind == JsonValueKind.String)
            {
                var candidate = aProp.GetString();
                if (!string.IsNullOrWhiteSpace(candidate) && StreakInsights.IsTikTokImageUrl(candidate))
                    avatarUrl = candidate;
            }

            return new ParsedCurrentUser(username, avatarUrl);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
