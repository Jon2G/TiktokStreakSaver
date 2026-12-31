namespace TiktokStreakSaver.Services;

public sealed record SavedChatIdentity(string Id, string Username, string DisplayName, bool IsGroup);

public enum FriendProfileStatus
{
    Unknown,
    Exists,
    Private,
    NotFound
}

public enum FriendValidationError
{
    None,
    Empty,
    TooShort,
    TooLong,
    InvalidCharacters,
    Duplicate
}

/// <summary>
/// Pure validation, normalization, duplicate-detection, and profile-check classification rules
/// for adding and editing friends and groups.
/// </summary>
public static class FriendValidationPolicy
{
    public static bool ValidateFriendUsername(
        string? raw,
        IEnumerable<SavedChatIdentity> existing,
        string? editingFriendId,
        out string normalized,
        out FriendValidationError error)
    {
        if (!DirectMessagePolicy.TryNormalizeUsername(raw, out normalized, out var formatError))
        {
            error = formatError switch
            {
                DirectUsernameError.Empty => FriendValidationError.Empty,
                DirectUsernameError.TooShort => FriendValidationError.TooShort,
                DirectUsernameError.TooLong => FriendValidationError.TooLong,
                _ => FriendValidationError.InvalidCharacters
            };
            return false;
        }

        var candidate = normalized;
        var isDuplicate = existing.Any(entry =>
            !entry.IsGroup &&
            !string.Equals(entry.Id, editingFriendId, StringComparison.Ordinal) &&
            DirectMessagePolicy.IsSameTarget(entry.Username, candidate));

        if (isDuplicate)
        {
            error = FriendValidationError.Duplicate;
            return false;
        }

        error = FriendValidationError.None;
        return true;
    }

    public static bool ValidateGroupName(
        string? raw,
        IEnumerable<SavedChatIdentity> existing,
        string? editingGroupId,
        out string normalized,
        out FriendValidationError error)
    {
        normalized = (raw ?? string.Empty).Trim();
        if (normalized.Length == 0)
        {
            error = FriendValidationError.Empty;
            return false;
        }

        var candidate = normalized;
        var isDuplicate = existing.Any(entry =>
            entry.IsGroup &&
            !string.Equals(entry.Id, editingGroupId, StringComparison.Ordinal) &&
            (entry.DisplayName ?? string.Empty).Trim().Equals(candidate, StringComparison.OrdinalIgnoreCase));

        if (isDuplicate)
        {
            error = FriendValidationError.Duplicate;
            return false;
        }

        error = FriendValidationError.None;
        return true;
    }

    public static string ToResourceKey(FriendValidationError error, bool isGroup = false) => error switch
    {
        FriendValidationError.Empty => isGroup ? "Please_enter_a_group_chat" : "Please_enter_a_username",
        FriendValidationError.TooShort => "Username_too_short",
        FriendValidationError.TooLong => "Username_too_long",
        FriendValidationError.InvalidCharacters => "Username_invalid_characters",
        FriendValidationError.Duplicate => isGroup ? "This_group_is_already_in" : "This_friend_is_already_in",
        _ => string.Empty
    };

    /// <summary>
    /// Classifies a single best-effort TikTok profile HTTP response.
    /// Any anti-bot challenge, captcha, timeout, or ambiguous payload returns <see cref="FriendProfileStatus.Unknown"/>
    /// so we never falsely reject a valid account or attempt to bypass a gate.
    /// </summary>
    public static FriendProfileStatus ClassifyProfileCheckResponse(
        int? statusCode,
        string? body,
        bool failedOrTimedOut)
    {
        if (failedOrTimedOut || statusCode == null)
            return FriendProfileStatus.Unknown;

        if (statusCode == 404)
            return FriendProfileStatus.NotFound;

        if (statusCode < 200 || statusCode >= 300 || string.IsNullOrWhiteSpace(body))
            return FriendProfileStatus.Unknown;

        var lower = body.ToLowerInvariant();
        if (lower.Contains("captcha") || lower.Contains("verify you are human") || lower.Contains("waf"))
            return FriendProfileStatus.Unknown;

        if (body.Contains("\"statusCode\":10221", StringComparison.Ordinal) ||
            body.Contains("\"statusCode\":10202", StringComparison.Ordinal) ||
            lower.Contains("couldn't find this account") ||
            lower.Contains("could not find this account") ||
            lower.Contains("account not found"))
        {
            return FriendProfileStatus.NotFound;
        }

        if (body.Contains("\"privateAccount\":true", StringComparison.Ordinal) ||
            lower.Contains("this account is private"))
        {
            return FriendProfileStatus.Private;
        }

        if (body.Contains("\"uniqueId\":\"", StringComparison.Ordinal) &&
            body.Contains("\"statusCode\":0", StringComparison.Ordinal))
        {
            return FriendProfileStatus.Exists;
        }

        return FriendProfileStatus.Unknown;
    }
}
