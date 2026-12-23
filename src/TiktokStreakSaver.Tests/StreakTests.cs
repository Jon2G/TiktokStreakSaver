using System.Net;
using System.Text;
using TiktokStreakSaver.Streaks;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class StreakTests
{
    private const string Chat = "0:1:321:123";
    private static readonly StreakRecord Old = new(Chat, 40, 600, 1000, 4000, 2);

    private static byte[] Row(string chat = Chat, int end = 1000, int? remaining = 2, int days = 40)
    {
        byte[] allowance = remaining is int count ? [48, (byte)count] : [];
        byte[] data = [24, (byte)days, 40, 160, 31, .. allowance,
            88, 216, 4, 96, (byte)((end & 127) | 128), (byte)(end >> 7),
            160, 6, 1, 170, 6, (byte)chat.Length, .. Encoding.UTF8.GetBytes(chat)];
        return [10, (byte)data.Length, .. data];
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void DistinguishesOmittedRestoreCountsFromZero(int? remaining, bool eligible)
    {
        var row = Assert.Single(StreakList.Decode(Row(remaining: remaining)));
        Assert.Equal(remaining, row.Remaining);
        Assert.Equal(eligible, row.CanRestore(1100));
    }

    [Theory]
    [InlineData(599, "Bright", false)]
    [InlineData(600, "Gray", false)]
    [InlineData(999, "Gray", false)]
    [InlineData(1000, "Ended", true)]
    [InlineData(3999, "Ended", true)]
    [InlineData(4000, "Ended", false)]
    public void MatchesServerBoundaries(long now, string expected, bool canRestore)
    {
        var row = Assert.Single(StreakList.Decode(Row()));
        Assert.Equal(Old, row);
        Assert.Equal(expected, row.At(now).ToString());
        Assert.Equal(canRestore, row.CanRestore(now));
    }

    [Fact]
    public void MissingFieldsAndSmallCountersDoNotProduceGrayOrRestorableBadges()
    {
        Assert.Equal(Flame.Unknown, (Old with { ActiveBefore = 0 }).At(950));
        Assert.Equal(Flame.Unknown, (Old with { EndAt = 0 }).At(950));
        Assert.Equal(Flame.None, (Old with { Days = 2 }).At(950));
        Assert.False((Old with { Remaining = 0 }).CanRestore(1100));
        Assert.False((Old with { Days = 2 }).CanRestore(1100));
        Assert.Equal(Flame.Unknown, new FriendStreak("test", null, null).At(950));
    }

    [Fact]
    public void RequiresExactUniqueParticipantAndPrivateChat()
    {
        var rows = StreakList.Decode([..Row("0:1:321:1234"), ..Row("0:2:321:123"), ..Row()]);
        Assert.Equal(Old, StreakRecord.Match(rows, "123"));
        Assert.Null(StreakRecord.Match(rows, "1"));
        Assert.Null(StreakRecord.Match(rows, "12"));
        Assert.Throws<InvalidDataException>(() => StreakRecord.Match([Old, Old], "123"));
    }

    [Fact]
    public void RejectsBrokenWireData()
    {
        Assert.Throws<InvalidDataException>(() => StreakList.Decode(Row()[..^1]));
        Assert.Throws<InvalidDataException>(() => StreakList.Decode([10, 1, 128]));
        Assert.Throws<InvalidDataException>(() => StreakList.Decode([10, 4, 24, 1, 24, 1]));
    }

    [Fact]
    public void RejectsMissingAndAmbiguousLogins()
    {
        Assert.Null(StreakApi.SessionFrom("other_sessionid=abc"));
        Assert.Null(StreakApi.SessionFrom("sessionid=a; sessionid=b"));
        Assert.Null(StreakApi.SessionFrom("sessionid=a\r\nother"));
        Assert.Equal("test", StreakApi.SessionFrom("other=a; sessionid=test; id=123"));
    }

    private sealed class Fixture : HttpMessageHandler
    {
        internal string Handle = "test";
        internal string ProfileId = "123";
        internal bool EmptyProfile;
        internal int PublicRequests;
        internal string Session = "fixture";
        internal int Posts, Lists, Info;
        internal byte[] Before = Row();
        internal byte[] After = Row(end: 3000, remaining: 1);
        internal int Status;
        internal string Link = "https://www.tiktok.com/@test";
        internal bool Disconnect;
        internal bool Reserved;
        internal int Attempts;
        internal StreakRestorer Restorer() => new(Api(), row =>
        {
            Attempts++;
            if (Reserved) return false;
            return Reserved = row == Old;
        }, new FixedClock(), TimeSpan.Zero);
        internal StreakApi Api(string? cachePath = null) =>
            new(() => Session, "Test/1.0", new HttpClient(this), cachePath);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var uri = req.RequestUri!;
            Assert.Equal("https", uri.Scheme);
            if (uri.Host == "www.tiktok.com")
            {
                Interlocked.Increment(ref PublicRequests);
                Assert.False(req.Headers.Contains("Cookie"));
                if (EmptyProfile && uri.AbsolutePath == "/share/user/321") return new(HttpStatusCode.NotFound);
                if (uri.AbsolutePath.StartsWith("/share/user/"))
                    return new(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri(Link) } };
                Assert.Equal("/@test", uri.AbsolutePath);
                if (EmptyProfile) return new(HttpStatusCode.OK) { Content = new StringContent("<html></html>") };
                return new(HttpStatusCode.OK) { Content = new StringContent(
                    """<script id="__UNIVERSAL_DATA_FOR_REHYDRATION__">{"__DEFAULT_SCOPE__":{"webapp.user-detail":{"userInfo":{"user":{"id":"USER_ID","uniqueId":"HANDLE","nickname":"June 🌱"}}}}}</script>"""
                    .Replace("HANDLE", Handle).Replace("USER_ID", ProfileId)) };
            }
            Assert.Equal("api-va.tiktokv.com", uri.Host);
            Assert.Equal("sessionid=fixture", req.Headers.GetValues("Cookie").Single());
            if (uri.AbsolutePath.EndsWith("/get"))
            {
                Lists++;
                Assert.Equal(HttpMethod.Get, req.Method);
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Posts == 0 ? Before : After)
                    { Headers = { ContentType = new("application/x-protobuf") } } };
            }
            if (uri.AbsolutePath.EndsWith("/info"))
            {
                Info++;
                Assert.Equal(HttpMethod.Get, req.Method);
                Assert.Contains("peer_user_id=123", uri.Query);
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"status_code":0}""") };
            }
            Assert.Equal("/tiktok/v1/im/streaks/restore", uri.AbsolutePath);
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("peer_user_id=123", await req.Content!.ReadAsStringAsync(ct));
            Posts++;
            if (Disconnect) throw new HttpRequestException();
            return new(HttpStatusCode.OK) { Content = new StringContent($"{{\"status_code\":{Status}}}") };
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1500);
    }

    private static readonly FriendStreak Candidate = new("test", "123", Old);

    [Fact]
    public async Task RestoresOnceAndRequiresAnIndependentStateCheck()
    {
        var fixture = new Fixture();
        var result = await fixture.Restorer().TryAsync(Candidate, () => true, default);
        Assert.Equal(RestoreResult.Restored, result);
        Assert.True(fixture.Reserved);
        Assert.Equal(1, fixture.Info);
        Assert.Equal(1, fixture.Posts);
        Assert.Equal(2, fixture.Lists);
    }

    [Fact]
    public async Task InterruptedRequestStaysOnHoldAcrossRuns()
    {
        var fixture = new Fixture { Disconnect = true, After = Row() };
        Assert.Equal(RestoreResult.Unconfirmed, await fixture.Restorer().TryAsync(Candidate, () => true, default));
        Assert.Equal(RestoreResult.AlreadyAttempted, await fixture.Restorer().TryAsync(Candidate, () => true, default));
        Assert.Equal(1, fixture.Posts);
        Assert.Equal(2, fixture.Attempts);
    }

    [Fact]
    public async Task RejectionIsNotReportedAsRestored()
    {
        var fixture = new Fixture { Status = 123 };
        Assert.Equal(RestoreResult.Declined, await fixture.Restorer().TryAsync(Candidate, () => true, default));
        Assert.Equal(1, fixture.Posts);
        Assert.Equal(1, fixture.Lists);
    }

    [Fact]
    public async Task StatusZeroWithStaleOrMismatchedStateIsUnconfirmed()
    {
        foreach (var after in new[] {Row(), Row("0:1:444:123", end: 3000), Row(end: 3000, days: 3)})
        {
            var fixture = new Fixture { After = after };
            Assert.Equal(RestoreResult.Unconfirmed, await fixture.Restorer().TryAsync(Candidate, () => true, default));
            Assert.Equal(1, fixture.Posts);
        }
    }

    [Fact]
    public async Task ChangedWindowChatOrAllowancePreventsPost()
    {
        foreach (var before in new[] {Row("0:1:444:123"), Row(remaining: 0), Row(end: 1100), Row(end: 3000)})
        {
            var fixture = new Fixture { Before = before };
            Assert.Equal(RestoreResult.Skipped, await fixture.Restorer().TryAsync(Candidate, () => true, default));
            Assert.Equal(0, fixture.Posts);
            Assert.False(fixture.Reserved);
        }
    }

    [Fact]
    public async Task ChangedSessionOrHandleBlocksRequest()
    {
        var fixture = new Fixture();
        var restorer = fixture.Restorer();
        fixture.Session = "changed";
        Assert.Equal(RestoreResult.Unavailable, await restorer.TryAsync(Candidate, () => true, default));
        fixture.Handle = "other";
        Assert.Equal(RestoreResult.Unavailable, await restorer.TryAsync(Candidate, () => true, default));
        Assert.Equal(0, fixture.Posts);
        Assert.False(fixture.Reserved);
    }

    [Fact]
    public async Task OptOutEvenDuringLookupStopsDispatch()
    {
        var fixture = new Fixture();
        var restorer = fixture.Restorer();
        Assert.Equal(RestoreResult.Skipped, await restorer.TryAsync(Candidate, () => false, default));
        Assert.Equal(0, fixture.Info);
        int checks = 0;
        Assert.Equal(RestoreResult.Skipped, await restorer.TryAsync(Candidate, () => ++checks == 1, default));
        Assert.Equal(1, fixture.Info);
        Assert.False(fixture.Reserved);
        Assert.Equal(0, fixture.Posts);
    }

    [Fact]
    public async Task ViewingFriendsNeverRestoresOrUsesPartialNames()
    {
        var handler = new Fixture();
        var api = handler.Api();
        var results = await api.CheckAsync(["test", "TEST"], default);
        Assert.Single(results);
        Assert.Equal(40, results["test"].Record!.Days);
        Assert.Equal(1, handler.Lists);
        handler.Handle = "test_extra";
        Assert.Equal(Flame.Unknown, (await api.CheckAsync(["test"], default))["test"].At(900));
        Assert.Equal(0, handler.Posts);
        Assert.Equal(0, handler.Info);
    }

    [Fact]
    public async Task ImportExcludesSelfEndedGroupsAndSavedNamesEvenIfOrderChanges()
    {
        var rows = new List<StreakRecord> { Old, Old with { Chat = "0:1:456:321", ActiveBefore = 800 },
            Old with { Chat = "0:1:321:555", EndAt = 690 }, Old with { Chat = "0:1:777:321" },
            Old with { Chat = "0:2:222:321" } };
        var lookup = new Dictionary<string, string?> { ["123"] = "Saved", ["456"] = "new", ["777"] = null };
        var result = await StreakImport.FindAsync(rows, ["SAVED"], 700,
            (id, _) => Task.FromResult(lookup[id] is string name ? new StreakProfile(id, name) : null),
            _ => throw new Exception(), default);
        Assert.Equal("new", Assert.Single(result.NewFriends).Handle);
        Assert.Equal(1, result.Existing);
        Assert.Equal(2, result.Unverified);
    }

    [Fact]
    public async Task SingleChatRequiresAnExplicitChoiceAndSupportsCancel()
    {
        Task<StreakProfile?> Lookup(string id, CancellationToken _) =>
            Task.FromResult<StreakProfile?>(new(id, id == "123" ? "friend" : "self"));
        var result = await StreakImport.FindAsync([Old], [], 700, Lookup,
            choices => Task.FromResult<string?>(choices.Single(h => h == "friend")), default);
        var item = Assert.Single(result.NewFriends);
        Assert.Equal("123", item.Peer);
        Assert.Equal(Flame.Gray, item.At(700));
        await Assert.ThrowsAsync<OperationCanceledException>(() => StreakImport.FindAsync(
            [Old], [], 700, Lookup, _ => Task.FromResult<string?>(null), default));
    }

    [Fact]
    public async Task ConflictingOrRepeatedPairsCannotBeImported()
    {
        foreach (var other in new[] { Old, Old with { Chat = "0:1:74:93" } })
        {
            var result = await StreakImport.FindAsync([Old, other], [], 700,
                (_, _) => throw new Exception(), _ => throw new Exception(), default);
            Assert.Empty(result.NewFriends);
            Assert.Equal(2, result.Unverified);
        }
    }

    [Fact]
    public async Task ImportOfAnExistingListIsIdempotent()
    {
        var rows = new List<StreakRecord> { Old, Old with { Chat = "0:1:456:321", ActiveBefore = 800 } };
        Task<StreakImport> Scan(IEnumerable<string> saved) => StreakImport.FindAsync(rows, saved, 700,
            (id, _) => Task.FromResult<StreakProfile?>(new(id, "user" + id)), _ => throw new Exception(), default);
        var first = await Scan([]);
        Assert.Equal(2, first.NewFriends.Count);
        var again = await Scan(first.NewFriends.Select(f => f.Handle));
        Assert.Empty(again.NewFriends);
        Assert.Equal(2, again.Existing);
    }

    [Fact]
    public async Task ImportVerifiesTheIdBehindEachCanonicalLinkWithoutSending()
    {
        var handler = new Fixture { Before = [..Row(), ..Row("0:1:456:321")] };
        var result = await handler.Api().DiscoverAsync([], 700, _ => throw new Exception(), default);
        Assert.Equal("123", Assert.Single(result.NewFriends).Peer);
        Assert.Equal(1, result.Unverified);
        Assert.Equal(0, handler.Posts);
        Assert.Equal(0, handler.Info);
        Assert.Equal(1, handler.Lists);
    }

    [Theory]
    [InlineData("https://example.com/@test")]
    [InlineData("http://www.tiktok.com/@test")]
    [InlineData("https://www.tiktok.com/login")]
    [InlineData("https://www.tiktok.com/@test/unexpected")]
    public async Task ImportRejectsUntrustedLinks(string url)
    {
        var handler = new Fixture { Link = url };
        var result = await handler.Api().DiscoverAsync([], 700, _ => throw new Exception(), default);
        Assert.Empty(result.NewFriends);
        Assert.Equal(1, result.Unverified);
        Assert.Equal(0, handler.Posts);
    }

    [Fact]
    public async Task TwelvePinnedFriendsUseOneRequestEvenIfHandlesAreUnavailable()
    {
        var pins = Enumerable.Range(1, 12).ToDictionary(i => $"person{i}", i => (800 + i).ToString());
        var fixture = new Fixture { Before = pins.Values.SelectMany(id => Row("0:1:321:" + id)).ToArray() };
        var result = await fixture.Api().CheckAsync(pins.Keys, default, pins: pins);
        Assert.Equal(12, result.Count);
        Assert.All(result, entry =>
        {
            Assert.Equal(pins[entry.Key], entry.Value.Peer);
            Assert.Equal(40, entry.Value.Record?.Days);
            Assert.False(entry.Value.IsSaved);
        });
        Assert.Equal(1, fixture.Lists);
        Assert.Equal(0, fixture.PublicRequests);
        Assert.Equal(0, fixture.Posts);
    }

    [Fact]
    public async Task PartialReplyKeepsTheMissingChatAndCannotRestoreFromIt()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var pins = new Dictionary<string, string> { ["test"] = "123", ["other"] = "456" };
        var fixture = new Fixture { Before = [..Row(), ..Row("0:1:321:456")] };
        try
        {
            await fixture.Api(path).CheckAsync(pins.Keys, default, pins: pins);
            Assert.DoesNotContain("fixture", File.ReadAllText(path));
            fixture.Before = Row(days: 41);
            var api = fixture.Api(path);
            var update = await api.CheckAsync(pins.Keys, default, pins: pins);
            Assert.Equal(41, update["test"].Record?.Days);
            Assert.True(update["other"].IsSaved);
            Assert.Equal(40, update["other"].Record?.Days);
            Assert.Equal(RestoreResult.Skipped, await fixture.Restorer().TryAsync(update["other"], () => true, default));
            Assert.Equal(0, fixture.Posts);
            fixture.Session = "another";
            Assert.Empty(fixture.Api(path).LastKnown(pins));
        }
        finally { StreakCache.Clear(path); }
    }

    [Fact]
    public async Task LastKnownFollowsTheAccountAcrossARenameAndNeverTheReusedHandle()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var fixture = new Fixture();
        try
        {
            var api = fixture.Api(path);
            var pins = new Dictionary<string, string> { ["old"] = "123" };
            await api.CheckAsync(pins.Keys, default, pins: pins);
            pins["renamed"] = "123";
            pins["old"] = "999";
            fixture.Before = Row("0:1:321:456");
            var cached = Assert.Single(api.LastKnown(pins)).Value;
            Assert.Equal("renamed", cached.Handle);
            var updated = await api.CheckAsync(pins.Keys, default, pins: pins);
            Assert.Equal(40, updated["renamed"].Record?.Days);
            Assert.True(updated["renamed"].IsSaved);
            Assert.Null(updated["old"].Record);
            Assert.Equal(Flame.Unknown, updated["old"].At(700));
            Assert.Equal("renamed", Assert.Single(api.LastKnown(pins)).Value.Handle);
            Assert.Equal(0, fixture.PublicRequests);
        }
        finally { StreakCache.Clear(path); }
    }

    [Fact]
    public void OldCountsExpireAndKeepTheirOriginalColorWhileCached()
    {
        var badge = Candidate with { IsSaved = true, CheckedAt = 500 };
        Assert.Equal(Flame.Bright, badge.At(900));
        Assert.False(StreakCache.CanDisplay(badge, 500 + 86400));
    }

    [Fact]
    public async Task PinnedStatusSurvivesAnUnresolvedLaterBatch()
    {
        var fixture = new Fixture();
        var pins = new Dictionary<string,string> { ["original"] = "123" };
        using var cancel = new CancellationTokenSource();
        var seen = new List<FriendStreak>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Api().CheckAsync(["original", "slow"], cancel.Token, batch =>
            {
                seen.AddRange(batch);
                cancel.Cancel();
            }, pins));
        Assert.Equal("123", Assert.Single(seen).Peer);
    }

    [Fact]
    public async Task NewDirectChatDoesNotNeedAStreakOrShareRedirect()
    {
        var fixture = new Fixture { Before = [], Link = "https://www.tiktok.com/" };
        var account = await fixture.Api().IdentityAsync("test", null, default);
        Assert.Equal("123", account?.Peer);
        Assert.Equal("test", account?.Handle);
        Assert.Equal(1, fixture.PublicRequests);
        Assert.Equal(0, fixture.Lists + fixture.Info + fixture.Posts);
    }

    [Fact]
    public async Task MixedRunResolvesNewFriendIndependentlyOfPinnedFriend()
    {
        var fixture = new Fixture { ProfileId = "456", Link = "https://www.tiktok.com/@saved" };
        var api = fixture.Api();
        var results = await Task.WhenAll(api.IdentityAsync("saved", "123", default),
            api.IdentityAsync("test", null, default));
        Assert.Equal("123", results[0]?.Peer);
        Assert.Equal("456", results[1]?.Peer);
        Assert.Equal(0, fixture.Lists + fixture.Info + fixture.Posts);
    }

    [Fact]
    public async Task NewFriendRequiresExactProfileAndSameSession()
    {
        var fixture = new Fixture { Handle = "test_extra" };
        var api = fixture.Api();
        Assert.Null(await api.IdentityAsync("test", null, default));
        fixture.Handle = "test";
        fixture.Session = "different";
        Assert.Null(await api.IdentityAsync("test", null, default));
    }

    [Fact]
    public async Task RenameRequiresTheSameStableIdAndNeverLooksUpTheOldOwner()
    {
        var fixture = new Fixture();
        var api = fixture.Api();
        var renamed = await api.IdentityAsync("old_handle", "123", default);
        Assert.Equal("test", renamed?.Handle);
        Assert.Equal("123", renamed?.Peer);
        Assert.Equal(2, fixture.PublicRequests);
        fixture.ProfileId = "999";
        Assert.Null(await api.IdentityAsync("old_handle", "123", default));
        fixture.Link = "https://example.com/@old_handle";
        Assert.Null(await api.IdentityAsync("old_handle", "123", default));
        Assert.Equal(0, fixture.Posts);
    }

    [Fact]
    public async Task EmptyProfileCanUseAnInboxLabelWithoutChangingTheConfirmedAccount()
    {
        var fixture = new Fixture { EmptyProfile = true, Link = "https://www.tiktok.com/@test" };
        var preview = await fixture.Api().DiscoverAsync([], 700,
            names => Task.FromResult<string?>(names.Single()), default);
        var item = Assert.Single(preview.NewFriends);
        Assert.Equal("", item.DisplayName);
        preview.FillMissingNames("""[["0:1:321:123","June 🌱"]]""");
        var updated = Assert.Single(preview.Review([("test", item.Peer, "")]).NameUpdates);
        Assert.Equal(item with { DisplayName = "June 🌱" }, updated);
        Assert.Equal(0, fixture.Posts);
    }

    [Fact]
    public void InboxNamesOnlyFillBlankVerifiedMatches()
    {
        var preview = new StreakImport([new("one", "123", Old),
            new("two", "456", Old with { Chat = "0:1:321:456" }, DisplayName: "Keep"),
            new("three", "789", Old with { Chat = "0:1:321:789" })], 0, 0);
        preview.FillMissingNames("""[["0:1:321:1234","Wrong"],["0:2:321:123","Group"],["0:1:321:456","Change"],["0:1:321:789","A"],["0:1:321:789","B"]]""");
        Assert.Equal("", preview.NewFriends[0].DisplayName);
        Assert.Equal("Keep", preview.NewFriends[1].DisplayName);
        Assert.Equal("", preview.NewFriends[2].DisplayName);
        preview.FillMissingNames("""[["0:1:321:123","  Mina 🌸  "]]""");
        Assert.Equal("Mina 🌸", preview.NewFriends[0].DisplayName);
        Assert.Equal("123", preview.NewFriends[0].Peer);
    }

    [Fact]
    public async Task ImportOffersMissingNamesWithoutOverwritingACustomName()
    {
        var fixture = new Fixture { Before = [..Row(), ..Row("0:1:321:456")] };
        var preview = await fixture.Api().DiscoverAsync([], 700, _ => throw new Exception(), default);
        var item = Assert.Single(preview.NewFriends);
        Assert.Equal("June 🌱", item.DisplayName);
        var fill = preview.Review([("test", "123", "")]);
        Assert.Empty(fill.NewFriends);
        Assert.Equal("June 🌱", Assert.Single(fill.NameUpdates).DisplayName);
        var custom = preview.Review([("oldhandle", "123", "my own label")]);
        Assert.Empty(custom.NewFriends);
        Assert.Empty(custom.NameUpdates);
        var conflict = preview.Review([("test", "999", "")]);
        Assert.Empty(conflict.NameUpdates);
        Assert.Empty(conflict.NewFriends);
    }
}
