using TiktokStreakSaver.Services;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class DirectMessagePolicyTests
{
    [Theory]
    [InlineData("someone", "someone")]
    [InlineData("@someone", "someone")]
    [InlineData("  @someone  ", "someone")]
    [InlineData("@@someone", "someone")]
    [InlineData("user.name_123", "user.name_123")]
    [InlineData("SomeOne.Official", "SomeOne.Official")]
    [InlineData("ab", "ab")]
    [InlineData("abcdefghijklmnopqrstuvwx", "abcdefghijklmnopqrstuvwx")]
    [InlineData("@abcdefghijklmnopqrstuvwx", "abcdefghijklmnopqrstuvwx")]
    public void TryNormalizeUsername_ValidInputs_ReturnsNormalizedPreservingCase(string raw, string expected)
    {
        var ok = DirectMessagePolicy.TryNormalizeUsername(raw, out var normalized, out var error);

        Assert.True(ok);
        Assert.Equal(expected, normalized);
        Assert.Equal(DirectUsernameError.None, error);
    }

    [Theory]
    [InlineData(null, DirectUsernameError.Empty)]
    [InlineData("", DirectUsernameError.Empty)]
    [InlineData("   ", DirectUsernameError.Empty)]
    [InlineData("@", DirectUsernameError.Empty)]
    [InlineData("@@@", DirectUsernameError.Empty)]
    [InlineData("  @  ", DirectUsernameError.Empty)]
    [InlineData("a", DirectUsernameError.TooShort)]
    [InlineData("@a", DirectUsernameError.TooShort)]
    [InlineData("abcdefghijklmnopqrstuvwxy", DirectUsernameError.TooLong)]
    [InlineData("two words", DirectUsernameError.InvalidCharacters)]
    [InlineData("user/name", DirectUsernameError.InvalidCharacters)]
    [InlineData("https://tiktok.com/@foo", DirectUsernameError.InvalidCharacters)]
    [InlineData("user'quote", DirectUsernameError.InvalidCharacters)]
    [InlineData("user\"quote", DirectUsernameError.InvalidCharacters)]
    [InlineData("user\\slash", DirectUsernameError.InvalidCharacters)]
    [InlineData("user?query", DirectUsernameError.InvalidCharacters)]
    [InlineData("user#hash", DirectUsernameError.InvalidCharacters)]
    [InlineData("user\nline", DirectUsernameError.InvalidCharacters)]
    [InlineData("..", DirectUsernameError.InvalidCharacters)]
    [InlineData("...", DirectUsernameError.InvalidCharacters)]
    [InlineData("café", DirectUsernameError.InvalidCharacters)]
    [InlineData("user🔥", DirectUsernameError.InvalidCharacters)]
    public void TryNormalizeUsername_InvalidInputs_ReturnsExpectedError(string? raw, DirectUsernameError expectedError)
    {
        var ok = DirectMessagePolicy.TryNormalizeUsername(raw, out var normalized, out var error);

        Assert.False(ok);
        Assert.Equal(string.Empty, normalized);
        Assert.Equal(expectedError, error);
    }

    [Theory]
    [InlineData("someone", "https://www.tiktok.com/@someone?lang=en")]
    [InlineData("@Someone.1", "https://www.tiktok.com/@Someone.1?lang=en")]
    [InlineData("  @@user_2  ", "https://www.tiktok.com/@user_2?lang=en")]
    public void BuildDirectProfileUrl_ValidUsername_ReturnsCanonicalUrl(string input, string expectedUrl)
    {
        Assert.Equal(expectedUrl, DirectMessagePolicy.BuildDirectProfileUrl(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("bad/name")]
    [InlineData("..")]
    public void BuildDirectProfileUrl_InvalidUsername_ThrowsArgumentException(string input)
    {
        Assert.Throws<ArgumentException>(() => DirectMessagePolicy.BuildDirectProfileUrl(input));
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@someone", "someone")]
    [InlineData("https://www.tiktok.com/@SomeOne/", "SomeOne")]
    [InlineData("https://tiktok.com/@user_1?lang=en", "user_1")]
    [InlineData("https://m.tiktok.com/@user.name/video/12345", "user.name")]
    [InlineData("http://www.tiktok.com/@someone?is_from_webapp=1", "someone")]
    public void TryExtractUsernameFromUrl_ValidTikTokProfileUrls_ExtractsUsername(string url, string expected)
    {
        var ok = DirectMessagePolicy.TryExtractUsernameFromUrl(url, out var username);

        Assert.True(ok);
        Assert.Equal(expected, username);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-url")]
    [InlineData("https://evil-tiktok.com/@someone")]
    [InlineData("https://example.com/@someone")]
    [InlineData("https://www.tiktok.com/messages")]
    [InlineData("https://www.tiktok.com/messages?lang=en")]
    [InlineData("https://www.tiktok.com/@")]
    [InlineData("https://www.tiktok.com/@@someone")]
    [InlineData("https://www.tiktok.com/@a")]
    [InlineData("https://www.tiktok.com/@...")]
    [InlineData("https://www.tiktok.com/@someone%20evil")]
    [InlineData("intent://www.tiktok.com/@someone")]
    public void TryExtractUsernameFromUrl_InvalidUrls_ReturnsFalse(string? url)
    {
        Assert.False(DirectMessagePolicy.TryExtractUsernameFromUrl(url, out var username));
        Assert.Equal(string.Empty, username);
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@someone", "someone", true)]
    [InlineData("https://www.tiktok.com/@SomeOne", "@someone", true)]
    [InlineData("https://www.tiktok.com/@someone/", "someone", true)]
    [InlineData("https://www.tiktok.com/@someone?lang=en", "someone", true)]
    [InlineData("https://tiktok.com/@someone/?lang=fr#top", "SOMEONE", true)]
    [InlineData("https://www.tiktok.com/@someone/video/12345", "someone", false)]
    [InlineData("https://www.tiktok.com/@someone/live", "someone", false)]
    [InlineData("https://www.tiktok.com/@someone//", "someone", false)]
    [InlineData("https://www.tiktok.com/@other", "someone", false)]
    [InlineData("https://www.tiktok.com/@@someone", "someone", false)]
    [InlineData("https://www.tiktok.com/messages", "someone", false)]
    [InlineData("https://example.com/@someone", "someone", false)]
    [InlineData("https://www.tiktok.com/@someone", "a", false)]
    [InlineData(null, "someone", false)]
    public void IsProfileUrlForUser_ChecksStrictProfilePathAndUser(string? url, string target, bool expected)
    {
        Assert.Equal(expected, DirectMessagePolicy.IsProfileUrlForUser(url, target));
    }

    [Theory]
    [InlineData("https://www.tiktok.com/messages", true)]
    [InlineData("https://www.tiktok.com/messages/", true)]
    [InlineData("https://www.tiktok.com/messages?lang=en", true)]
    [InlineData("https://www.tiktok.com/messages/12345", true)]
    [InlineData("https://tiktok.com/MESSAGES/thread", true)]
    [InlineData("https://www.tiktok.com/messages-fake", false)]
    [InlineData("https://www.tiktok.com/@someone", false)]
    [InlineData("https://www.tiktok.com/login", false)]
    [InlineData("https://example.com/messages", false)]
    [InlineData("https://not-tiktok.com/messages", false)]
    [InlineData("tiktok://messages", false)]
    [InlineData(null, false)]
    public void IsMessagesUrl_MatchesOnlyTikTokMessagesPaths(string? url, bool expected)
    {
        Assert.Equal(expected, DirectMessagePolicy.IsMessagesUrl(url));
    }

    [Theory]
    [InlineData(false, false, "someone", false)]
    [InlineData(true, true, "someone", false)]
    [InlineData(true, false, "", false)]
    [InlineData(true, false, "a", false)]
    [InlineData(true, false, "bad/user", false)]
    [InlineData(true, false, "someone", true)]
    [InlineData(true, false, "@someone", true)]
    public void CanUseDirectNavigation_EnforcesModeGroupAndUsername(
        bool directModeEnabled,
        bool isGroup,
        string? username,
        bool expected)
    {
        Assert.Equal(expected, DirectMessagePolicy.CanUseDirectNavigation(directModeEnabled, isGroup, username));
    }

    [Theory]
    [InlineData("SomeOne", "direct:someone")]
    [InlineData("@User.Name_1", "direct:user.name_1")]
    public void BuildDirectFriendId_ReturnsLowercasePrefixedId(string input, string expected)
    {
        Assert.Equal(expected, DirectMessagePolicy.BuildDirectFriendId(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("bad name")]
    public void BuildDirectFriendId_InvalidUsername_ThrowsArgumentException(string input)
    {
        Assert.Throws<ArgumentException>(() => DirectMessagePolicy.BuildDirectFriendId(input));
    }

    [Fact]
    public void EscapeJsString_EscapesSpecialCharactersForSingleQuotedLiterals()
    {
        const string input = "a\\b'c\"d\re\nf\u2028g\u2029h";
        const string expected = "a\\\\b\\'c\\\"d\\re\\nf\\u2028g\\u2029h";

        Assert.Equal(expected, DirectMessagePolicy.EscapeJsString(input));
        Assert.Equal(string.Empty, DirectMessagePolicy.EscapeJsString(null));
        Assert.Equal(string.Empty, DirectMessagePolicy.EscapeJsString(string.Empty));
    }

    [Theory]
    [InlineData(DirectMessagePolicy.ErrorProfileNotFound, DirectFailureKind.Terminal)]
    [InlineData(DirectMessagePolicy.ErrorAccountPrivate, DirectFailureKind.Terminal)]
    [InlineData(DirectMessagePolicy.ErrorMessageButtonUnavailable, DirectFailureKind.Terminal)]
    [InlineData(DirectMessagePolicy.ErrorChatMismatch, DirectFailureKind.Terminal)]
    [InlineData("Profile not found (404)", DirectFailureKind.Terminal)]
    [InlineData("This account is private — follow first", DirectFailureKind.Terminal)]
    [InlineData("Direct message button not found after 10s", DirectFailureKind.Terminal)]
    [InlineData("Opened chat does not match @someone", DirectFailureKind.Terminal)]
    [InlineData(DirectMessagePolicy.ErrorProfileLoadTimeout, DirectFailureKind.Transient)]
    [InlineData(DirectMessagePolicy.ErrorDirectChatTimeout, DirectFailureKind.Transient)]
    [InlineData(DirectMessagePolicy.ErrorMessageInputNotFound, DirectFailureKind.Transient)]
    [InlineData("Network error", DirectFailureKind.Transient)]
    [InlineData("", DirectFailureKind.Transient)]
    [InlineData(null, DirectFailureKind.Transient)]
    public void ClassifyDirectFailure_DistinguishesTerminalAndTransient(string? error, DirectFailureKind expected)
    {
        Assert.Equal(expected, DirectMessagePolicy.ClassifyDirectFailure(error));
    }

    [Theory]
    [InlineData(0, DirectMessagePolicy.ErrorProfileNotFound, false)]
    [InlineData(0, DirectMessagePolicy.ErrorAccountPrivate, false)]
    [InlineData(0, DirectMessagePolicy.ErrorMessageButtonUnavailable, false)]
    [InlineData(0, DirectMessagePolicy.ErrorChatMismatch, false)]
    [InlineData(1, DirectMessagePolicy.ErrorProfileNotFound, false)]
    [InlineData(0, DirectMessagePolicy.ErrorProfileLoadTimeout, true)]
    [InlineData(1, DirectMessagePolicy.ErrorDirectChatTimeout, true)]
    [InlineData(1, DirectMessagePolicy.ErrorMessageInputNotFound, true)]
    [InlineData(2, DirectMessagePolicy.ErrorProfileLoadTimeout, false)]
    [InlineData(2, DirectMessagePolicy.ErrorDirectChatTimeout, false)]
    [InlineData(3, DirectMessagePolicy.ErrorMessageInputNotFound, false)]
    public void ShouldRetryDirectAttempt_CapsTransientRetriesAndNeverRetriesTerminal(
        int failedAttemptsSoFar,
        string error,
        bool expected)
    {
        Assert.Equal(expected, DirectMessagePolicy.ShouldRetryDirectAttempt(failedAttemptsSoFar, error));
    }

    [Theory]
    [InlineData("someone", "someone", true)]
    [InlineData("Someone", "@SOMEONE", true)]
    [InlineData("  @@user_1 ", "  user_1  ", true)]
    [InlineData("someone", "other", false)]
    [InlineData(null, "someone", false)]
    [InlineData("someone", null, false)]
    [InlineData("a", "a", false)]
    [InlineData("bad/name", "bad/name", false)]
    public void IsSameTarget_ComparesNormalizedCaseInsensitively(string? expected, string? actual, bool isMatch)
    {
        Assert.Equal(isMatch, DirectMessagePolicy.IsSameTarget(expected, actual));
    }
}
