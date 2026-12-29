using System.Text;

namespace TiktokStreakSaver.Services;

public enum DirectUsernameError
{
    None,
    Empty,
    TooShort,
    TooLong,
    InvalidCharacters
}

public enum DirectNavigationPhase
{
    None,
    LoadingProfile,
    AwaitingChat,
    SendingInChat
}

public enum DirectFailureKind
{
    Transient,
    Terminal
}

/// <summary>
/// Pure validation, URL, escaping, and retry-classification rules for direct username messaging.
/// </summary>
public static class DirectMessagePolicy
{
    public const int MinUsernameLength = 2;
    public const int MaxUsernameLength = 24;
    public const int MaxDirectAttempts = 2;
    public const string DirectFriendIdPrefix = "direct:";

    public const string ErrorProfileNotFound = "Profile not found";
    public const string ErrorAccountPrivate = "This account is private";
    public const string ErrorMessageButtonUnavailable = "Direct message button not found on profile";
    public const string ErrorChatMismatch = "Opened chat does not match target user";
    public const string ErrorProfileLoadTimeout = "Profile page did not load in time";
    public const string ErrorDirectChatTimeout = "Direct chat did not load in time";
    public const string ErrorMessageInputNotFound = "Message input not found";
    public const string ErrorMessageNotSubmitted = "Message stayed in input box (send did not submit)";
    public const string ErrorMessageBlockedByPrivacy = "Message blocked by TikTok privacy settings";
    public const string ErrorMessageSendFailed = "Message failed to send on TikTok";

    private const string TerminalProfileNotFoundPrefix = "Profile not found";
    private const string TerminalAccountPrivatePrefix = "This account is private";
    private const string TerminalMessageButtonPrefix = "Direct message button not found";
    private const string TerminalChatMismatchPrefix = "Opened chat does not match";
    private const string TerminalPrivacyBlockedPrefix = "Message blocked by TikTok privacy settings";

    public static bool TryNormalizeUsername(
        string? raw,
        out string normalized,
        out DirectUsernameError error)
    {
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(raw))
        {
            error = DirectUsernameError.Empty;
            return false;
        }

        var candidate = raw.Trim().TrimStart('@');
        if (candidate.Length == 0)
        {
            error = DirectUsernameError.Empty;
            return false;
        }

        if (candidate.Length < MinUsernameLength)
        {
            error = DirectUsernameError.TooShort;
            return false;
        }

        if (candidate.Length > MaxUsernameLength)
        {
            error = DirectUsernameError.TooLong;
            return false;
        }

        var allDots = true;
        foreach (var ch in candidate)
        {
            var isAsciiLetter = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z');
            var isAsciiDigit = ch >= '0' && ch <= '9';
            if (!isAsciiLetter && !isAsciiDigit && ch != '_' && ch != '.')
            {
                error = DirectUsernameError.InvalidCharacters;
                return false;
            }

            if (ch != '.')
                allDots = false;
        }

        if (allDots)
        {
            error = DirectUsernameError.InvalidCharacters;
            return false;
        }

        normalized = candidate;
        error = DirectUsernameError.None;
        return true;
    }

    public static string BuildDirectProfileUrl(string normalizedUsername)
    {
        if (!TryNormalizeUsername(normalizedUsername, out var normalized, out var error))
            throw new ArgumentException($"Invalid TikTok username ({error}).", nameof(normalizedUsername));

        return $"https://www.tiktok.com/@{Uri.EscapeDataString(normalized)}?lang=en";
    }

    public static bool TryExtractUsernameFromUrl(string? url, out string username)
    {
        username = string.Empty;

        if (!TryCreateTikTokUri(url, out var uri))
            return false;

        var path = uri.AbsolutePath;
        if (!path.StartsWith("/@", StringComparison.Ordinal))
            return false;

        var remainder = path[2..];
        var slashIndex = remainder.IndexOf('/');
        var segment = slashIndex >= 0 ? remainder[..slashIndex] : remainder;
        if (segment.Length == 0 || segment[0] == '@')
            return false;

        return TryNormalizeUsername(segment, out username, out _);
    }

    public static bool IsProfileUrlForUser(string? url, string targetUsername)
    {
        if (!TryNormalizeUsername(targetUsername, out var normalizedTarget, out _))
            return false;

        if (!TryCreateTikTokUri(url, out var uri))
            return false;

        var path = uri.AbsolutePath;
        if (!path.StartsWith("/@", StringComparison.Ordinal))
            return false;

        var remainder = path[2..];
        if (remainder.EndsWith('/'))
            remainder = remainder[..^1];

        if (remainder.Length == 0 || remainder[0] == '@' || remainder.Contains('/'))
            return false;

        if (!TryNormalizeUsername(remainder, out var actual, out _))
            return false;

        return string.Equals(normalizedTarget, actual, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsMessagesUrl(string? url)
    {
        if (!TryCreateTikTokUri(url, out var uri))
            return false;

        var path = uri.AbsolutePath;
        return path.Equals("/messages", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/messages/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool CanUseDirectNavigation(bool directModeEnabled, bool isGroup, string? username) =>
        directModeEnabled && !isGroup && TryNormalizeUsername(username, out _, out _);

    public static string BuildDirectFriendId(string normalizedUsername)
    {
        if (!TryNormalizeUsername(normalizedUsername, out var normalized, out var error))
            throw new ArgumentException($"Invalid TikTok username ({error}).", nameof(normalizedUsername));

        return DirectFriendIdPrefix + normalized.ToLowerInvariant();
    }

    public static string EscapeJsString(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\'':
                    sb.Append("\\'");
                    break;
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\u2028':
                    sb.Append("\\u2028");
                    break;
                case '\u2029':
                    sb.Append("\\u2029");
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        return sb.ToString();
    }

    public static DirectFailureKind ClassifyDirectFailure(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
            return DirectFailureKind.Transient;

        var trimmed = error.Trim();
        if (trimmed.Equals(ErrorProfileNotFound, StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(ErrorAccountPrivate, StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(ErrorMessageButtonUnavailable, StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(ErrorChatMismatch, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(TerminalProfileNotFoundPrefix, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(TerminalAccountPrivatePrefix, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(TerminalMessageButtonPrefix, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(TerminalChatMismatchPrefix, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(TerminalPrivacyBlockedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return DirectFailureKind.Terminal;
        }

        return DirectFailureKind.Transient;
    }

    public static bool ShouldRetryDirectAttempt(int failedAttemptsSoFar, string? error) =>
        failedAttemptsSoFar < MaxDirectAttempts &&
        ClassifyDirectFailure(error) == DirectFailureKind.Transient;

    public static bool IsSameTarget(string? expected, string? actual)
    {
        if (!TryNormalizeUsername(expected, out var normalizedExpected, out _) ||
            !TryNormalizeUsername(actual, out var normalizedActual, out _))
        {
            return false;
        }

        return string.Equals(normalizedExpected, normalizedActual, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryCreateTikTokUri(string? url, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed))
            return false;

        if (!parsed.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            !parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var host = parsed.Host;
        if (!host.Equals("tiktok.com", StringComparison.OrdinalIgnoreCase) &&
            !host.EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        uri = parsed;
        return true;
    }
}
