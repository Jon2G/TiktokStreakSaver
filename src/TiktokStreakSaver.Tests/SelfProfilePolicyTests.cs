using TiktokStreakSaver.Services;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class SelfProfilePolicyTests
{
    [Fact]
    public void NotLoggedIn_NeverShowsTikTokAvatarOrHandle_UsesPersonFallback()
    {
        var result = SelfProfilePolicy.ResolveDisplay(
            isLoggedIn: false,
            tiktokUsername: "myhandle",
            selfAvatarPath: "/app/data/self_avatar.img",
            fileExists: _ => true);

        Assert.Null(result.ImagePath);
        Assert.Equal(SelfProfilePolicy.DefaultGlyph, result.FallbackText);
        Assert.Equal(SelfProfilePolicy.DefaultName, result.GreetingName);
        Assert.Null(result.HandleText);
    }

    [Fact]
    public void LoggedIn_WithSelfAvatarAndUsername_ShowsAvatarAndHandle()
    {
        var result = SelfProfilePolicy.ResolveDisplay(
            isLoggedIn: true,
            tiktokUsername: "@MyHandle",
            selfAvatarPath: "/app/data/self_avatar.img",
            fileExists: p => p == "/app/data/self_avatar.img");

        Assert.Equal("/app/data/self_avatar.img", result.ImagePath);
        Assert.Equal("@MyHandle", result.GreetingName);
        Assert.Equal("@MyHandle", result.HandleText);
    }

    [Fact]
    public void LoggedIn_AvatarUnavailable_FallsBackToInitial()
    {
        var result = SelfProfilePolicy.ResolveDisplay(
            isLoggedIn: true,
            tiktokUsername: "alex.dev",
            selfAvatarPath: "/app/data/self_avatar.img",
            fileExists: _ => false);

        Assert.Null(result.ImagePath);
        Assert.Equal("A", result.FallbackText);
        Assert.Equal("@alex.dev", result.HandleText);
        Assert.Equal("@alex.dev", result.GreetingName);
    }

    [Fact]
    public void LoggedIn_NoAvatarPath_FallsBackToUsernameInitial()
    {
        var result = SelfProfilePolicy.ResolveDisplay(
            isLoggedIn: true,
            tiktokUsername: "@zoe_k",
            selfAvatarPath: null,
            fileExists: _ => true);

        Assert.Null(result.ImagePath);
        Assert.Equal("Z", result.FallbackText);
        Assert.Equal("@zoe_k", result.GreetingName);
        Assert.Equal("@zoe_k", result.HandleText);
    }

    [Fact]
    public void LoggedIn_MissingUsername_UsesDefaultNameAndGlyph()
    {
        var result = SelfProfilePolicy.ResolveDisplay(
            isLoggedIn: true,
            tiktokUsername: null,
            selfAvatarPath: null,
            fileExists: _ => true);

        Assert.Null(result.ImagePath);
        Assert.Equal(SelfProfilePolicy.DefaultGlyph, result.FallbackText);
        Assert.Equal(SelfProfilePolicy.DefaultName, result.GreetingName);
        Assert.Null(result.HandleText);
    }

    [Theory]
    [InlineData("/data/user/0/app/files/avatars/friend123.img")]
    [InlineData("/data/user/0/app/files/avatars/direct:someone.img")]
    [InlineData("avatars/abc.img")]
    [InlineData("C:\\app\\avatars\\abc.img")]
    public void NeverAcceptsFriendAvatarDirectoryAsSelf(string friendAvatarPath)
    {
        Assert.False(SelfProfilePolicy.IsSelfAvatarPathSafe(friendAvatarPath));

        var result = SelfProfilePolicy.ResolveDisplay(
            isLoggedIn: true,
            tiktokUsername: "selfuser",
            selfAvatarPath: friendAvatarPath,
            fileExists: _ => true);

        Assert.Null(result.ImagePath);
        Assert.Equal("S", result.FallbackText);
    }

    [Fact]
    public void ParseCurrentUserPayload_ValidatesUsernameAndTikTokImageHost()
    {
        var valid = SelfProfilePolicy.ParseCurrentUserPayload(
            """{"username":"@self_user","avatarUrl":"https://p16-sign.tiktokcdn.com/self.jpeg"}""");
        Assert.NotNull(valid);
        Assert.Equal("self_user", valid!.Username);
        Assert.Equal("https://p16-sign.tiktokcdn.com/self.jpeg", valid.AvatarUrl);

        var untrustedHost = SelfProfilePolicy.ParseCurrentUserPayload(
            """{"username":"self_user","avatarUrl":"https://evil.example/a.png"}""");
        Assert.NotNull(untrustedHost);
        Assert.Null(untrustedHost!.AvatarUrl);

        Assert.Null(SelfProfilePolicy.ParseCurrentUserPayload("""{"username":"a","avatarUrl":""}"""));
        Assert.Null(SelfProfilePolicy.ParseCurrentUserPayload("not json"));
    }
}
