using TiktokStreakSaver.Services;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class FriendValidationPolicyTests
{
    private static readonly SavedChatIdentity[] Existing =
    [
        new("id-1", "Alice.One", "Alice", false),
        new("id-2", "@bob_2", "Bob", false),
        new("grp-1", "", "Study Group", true)
    ];

    [Theory]
    [InlineData("  @New_User.9  ", "New_User.9")]
    [InlineData("@@charlie", "charlie")]
    [InlineData("DAVE", "DAVE")]
    public void ValidateFriendUsername_NormalizesPrefixWhitespaceAndPreservesCase(string raw, string expected)
    {
        var ok = FriendValidationPolicy.ValidateFriendUsername(raw, Existing, null, out var normalized, out var error);

        Assert.True(ok);
        Assert.Equal(expected, normalized);
        Assert.Equal(FriendValidationError.None, error);
    }

    [Theory]
    [InlineData("", FriendValidationError.Empty)]
    [InlineData("  @  ", FriendValidationError.Empty)]
    [InlineData("a", FriendValidationError.TooShort)]
    [InlineData("abcdefghijklmnopqrstuvwxy", FriendValidationError.TooLong)]
    [InlineData("has space", FriendValidationError.InvalidCharacters)]
    [InlineData("https://tiktok.com/@foo", FriendValidationError.InvalidCharacters)]
    [InlineData("bad/name", FriendValidationError.InvalidCharacters)]
    [InlineData("...", FriendValidationError.InvalidCharacters)]
    [InlineData("user🔥", FriendValidationError.InvalidCharacters)]
    public void ValidateFriendUsername_RejectsInvalidFormats(string raw, FriendValidationError expectedError)
    {
        var ok = FriendValidationPolicy.ValidateFriendUsername(raw, Existing, null, out var normalized, out var error);

        Assert.False(ok);
        Assert.Equal(string.Empty, normalized);
        Assert.Equal(expectedError, error);
    }

    [Theory]
    [InlineData("alice.one")]
    [InlineData("  @ALICE.ONE  ")]
    [InlineData("bob_2")]
    public void ValidateFriendUsername_DetectsDuplicatesCaseInsensitively(string raw)
    {
        var ok = FriendValidationPolicy.ValidateFriendUsername(raw, Existing, null, out _, out var error);

        Assert.False(ok);
        Assert.Equal(FriendValidationError.Duplicate, error);
    }

    [Fact]
    public void ValidateFriendUsername_AllowsKeepingSameUsernameWhenEditingSelf_RejectsOtherDuplicate()
    {
        Assert.True(FriendValidationPolicy.ValidateFriendUsername("@alice.one", Existing, "id-1", out var normalized, out var err));
        Assert.Equal("alice.one", normalized);
        Assert.Equal(FriendValidationError.None, err);

        Assert.False(FriendValidationPolicy.ValidateFriendUsername("bob_2", Existing, "id-1", out _, out var dupErr));
        Assert.Equal(FriendValidationError.Duplicate, dupErr);
    }

    [Fact]
    public void ValidateGroupName_ValidatesEmptyAndCaseInsensitiveDuplicate()
    {
        Assert.False(FriendValidationPolicy.ValidateGroupName("   ", Existing, null, out _, out var emptyErr));
        Assert.Equal(FriendValidationError.Empty, emptyErr);

        Assert.False(FriendValidationPolicy.ValidateGroupName(" study group ", Existing, null, out _, out var dupErr));
        Assert.Equal(FriendValidationError.Duplicate, dupErr);

        Assert.True(FriendValidationPolicy.ValidateGroupName("Study Group", Existing, "grp-1", out var kept, out var okErr));
        Assert.Equal("Study Group", kept);
        Assert.Equal(FriendValidationError.None, okErr);

        // Group name matching a friend's display name is allowed since groups are isolated from DMs.
        Assert.True(FriendValidationPolicy.ValidateGroupName("Alice", Existing, null, out var okName, out _));
        Assert.Equal("Alice", okName);
    }

    [Theory]
    [InlineData(404, "", false, FriendProfileStatus.NotFound)]
    [InlineData(200, "{\"statusCode\":10221}", false, FriendProfileStatus.NotFound)]
    [InlineData(200, "{\"statusCode\":10202}", false, FriendProfileStatus.NotFound)]
    [InlineData(200, "<html>Couldn't find this account</html>", false, FriendProfileStatus.NotFound)]
    [InlineData(200, "{\"statusCode\":0,\"user\":{\"uniqueId\":\"alice\",\"privateAccount\":true}}", false, FriendProfileStatus.Private)]
    [InlineData(200, "{\"statusCode\":0,\"user\":{\"uniqueId\":\"alice\",\"privateAccount\":false}}", false, FriendProfileStatus.Exists)]
    [InlineData(200, "<html>Please complete captcha verification</html>", false, FriendProfileStatus.Unknown)]
    [InlineData(429, "rate limited", false, FriendProfileStatus.Unknown)]
    [InlineData(null, null, true, FriendProfileStatus.Unknown)]
    public void ClassifyProfileCheckResponse_HandlesNotFoundPrivateRenamedAndAntiBotGracefully(
        int? statusCode,
        string? body,
        bool failed,
        FriendProfileStatus expected)
    {
        Assert.Equal(expected, FriendValidationPolicy.ClassifyProfileCheckResponse(statusCode, body, failed));
    }

    [Fact]
    public void FriendUsernameCannotBeMaskedByGroupEntry()
    {
        // Even if a group has DisplayName "some_user", ValidateFriendUsername treats only non-groups as duplicates.
        var onlyGroup = new[] { new SavedChatIdentity("g-1", "some_user", "some_user", true) };
        Assert.True(FriendValidationPolicy.ValidateFriendUsername("some_user", onlyGroup, null, out _, out var error));
        Assert.Equal(FriendValidationError.None, error);
    }
}
