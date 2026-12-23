using System.Net;
using System.Text.Json;

namespace TiktokStreakSaver.Streaks;

internal sealed record StreakProfile(string Peer, string Handle, string DisplayName = "");

internal sealed record FriendStreak(string Handle, string? Peer, StreakRecord? Record,
    long CheckedAt = 0, bool IsSaved = false, string DisplayName = "")
{
    public Flame At(long now) =>
        Peer == null ? Flame.Unknown : Record?.At(IsSaved ? CheckedAt : now) ?? Flame.Unknown;
}

internal sealed class StreakApi
{
    private const string Origin = "https://api-va.tiktokv.com/tiktok/v1/im/streaks/";
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 4_194_304
    };

    private readonly HttpClient _http;
    private readonly string _session;
    private readonly string _userAgent;
    private readonly Func<string?> _currentSession;

    private readonly StreakCache? _cache;
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    internal StreakApi(Func<string?> currentSession, string userAgent, HttpClient? http = null,
        string? cachePath = null)
    {
        _http = http ?? Client;
        _userAgent = userAgent;
        _currentSession = currentSession;
        _session = currentSession() ?? throw new InvalidOperationException("Sign in to TikTok.");
        if (cachePath != null) _cache = new StreakCache(cachePath, _session);
    }

    internal static string? SessionFrom(string? cookies)
    {
        const string prefix = "sessionid=";
        var values = (cookies ?? "").Split(';', StringSplitOptions.TrimEntries)
            .Where(c => c.StartsWith(prefix, StringComparison.Ordinal))
            .Select(c => c[prefix.Length..]).Distinct().ToArray();
        return values.Length == 1 && values[0].Length > 0 &&
            values[0].All(c => char.IsAsciiLetterOrDigit(c) || "_.~%-".Contains(c))
            ? values[0] : null;
    }

    internal bool SameSession => _currentSession() == _session;

    // Public profiles never receive the session header. Use the exact canonical
    // handle in TikTok's profile data, never a display name or partial match.
    private async Task<HttpResponseMessage> PublicProfileAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.tiktok.com/" + path);
        request.Headers.UserAgent.ParseAdd(_userAgent);
        return await _http.SendAsync(request, token);
    }

    private async Task<string?> ResolveAsync(string handle, CancellationToken token) =>
        (await ProfileAsync(handle, token))?.Peer;

    private async Task<StreakProfile?> ProfileAsync(string handle, CancellationToken token,
        bool retryEmpty = true, string? canonicalPeer = null)
    {
        if (handle.Length is 0 or > 64 ||
            !handle.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_')) return null;
        using var response = await PublicProfileAsync("@" + handle, token);
        if (response.StatusCode != HttpStatusCode.OK) return null;
        string html = await response.Content.ReadAsStringAsync(token);
        int marker = html.IndexOf("id=\"__UNIVERSAL_DATA_FOR_REHYDRATION__\"", StringComparison.Ordinal);
        if (marker < 0)
        {
            // Sometimes a 200 response contains only the page shell. Give
            // TikTok time to return a profile on one subsequent read.
            // Import already has the ID from the signed-in private chat
            // and its canonical TikTok share link. A blank page only means
            // we couldn't get a nickname. Never use this for authorization.
            if (!retryEmpty)
                return canonicalPeer == null ? null : new StreakProfile(canonicalPeer, handle);
            await Task.Delay(TimeSpan.FromSeconds(3), token);
            return await ProfileAsync(handle, token, retryEmpty: false, canonicalPeer: canonicalPeer);
        }
        int start = html.IndexOf('>', marker);
        int end = html.IndexOf("</script>", marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0 || end <= start) return null;
        using var doc = JsonDocument.Parse(html[(start + 1)..end]);
        var user = doc.RootElement.GetProperty("__DEFAULT_SCOPE__").GetProperty("webapp.user-detail")
            .GetProperty("userInfo").GetProperty("user");
        if (!handle.Equals(user.GetProperty("uniqueId").GetString(), StringComparison.OrdinalIgnoreCase))
            return null;
        var id = user.GetProperty("id").GetString();
        var name = user.TryGetProperty("nickname", out var nickname) && nickname.ValueKind == JsonValueKind.String
            ? nickname.GetString()?.Trim() ?? "" : "";
        return StreakRecord.IsId(id) ? new StreakProfile(id!, handle, name) : null;
    }

    private async Task<byte[]> RequestAsync(string route, CancellationToken token, string? peer = null)
    {
        if (!SameSession) throw new InvalidOperationException("TikTok session changed.");
        using var request = new HttpRequestMessage(peer == null ? HttpMethod.Get : HttpMethod.Post, Origin + route);
        request.Headers.Add("Cookie", "sessionid=" + _session);
        if (peer != null)
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["peer_user_id"] = peer });
        using var response = await _http.SendAsync(request, token);
        if (response.StatusCode != HttpStatusCode.OK ||
            (route == "get" && response.Content.Headers.ContentType?.MediaType?.Contains(
                "protobuf", StringComparison.OrdinalIgnoreCase) != true))
            throw new InvalidDataException("TikTok streak data unavailable.");
        return await response.Content.ReadAsByteArrayAsync(token);
    }

    private async Task<List<StreakRecord>> ReadAsync(CancellationToken token) =>
        StreakList.Decode(await RequestAsync("get", token));

    internal void RememberImported(IEnumerable<FriendStreak> selected)
    {
        long now = Now;
        if (SameSession)
            _cache?.Save(selected.Select(f => f with { CheckedAt = now }), now);
    }

    internal Dictionary<string, FriendStreak> LastKnown(IReadOnlyDictionary<string, string> pins)
    {
        long now = Now;
        var saved = _cache?.Read(now);
        var result = new Dictionary<string, FriendStreak>(StringComparer.OrdinalIgnoreCase);
        if (saved != null && SameSession)
        {
            // A rename can occur between refreshes. Match only by account ID.
            foreach (var (name, peer) in pins)
                if (saved.TryGetValue(peer, out var item))
                    result[name] = item with { Handle = name };
        }
        return result;
    }

    internal async Task<Dictionary<string, FriendStreak>> CheckAsync(
        IEnumerable<string> handles, CancellationToken token, Action<FriendStreak[]>? progress = null,
        IReadOnlyDictionary<string, string>? pins = null)
    {
        var pending = handles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var results = new Dictionary<string, FriendStreak>(StringComparer.OrdinalIgnoreCase);
        if (pending.Count == 0) return results;
        var rows = await ReadAsync(token);
        if (rows.Count == 0) throw new InvalidDataException("No verified private streak data.");
        long now = Now;
        var saved = pins != null ? LastKnown(pins) : new Dictionary<string, FriendStreak>(StringComparer.OrdinalIgnoreCase);

        // Only freshly matched rows can authorize actions. An absent row in a
        // partial response must not erase the last known count for that chat.
        FriendStreak Match(string name, string? peer)
        {
            saved.TryGetValue(name, out var previous);
            StreakRecord? row = null;
            if (peer != null)
            {
                try { row = StreakRecord.Match(rows, peer); }
                catch (InvalidDataException) { peer = null; }
            }
            if (previous != null && (peer == null || peer == previous.Peer) &&
                (row == null || row.At(now) == Flame.Unknown) && StreakCache.CanDisplay(previous, now))
                return previous;
            return new FriendStreak(name, peer, row, now);
        }

        void Publish(FriendStreak[] batch)
        {
            token.ThrowIfCancellationRequested();
            if (!SameSession) throw new InvalidOperationException("TikTok session changed.");
            foreach (var item in batch)
            {
                pending.Remove(item.Handle);
                results[item.Handle] = item;
            }
            if (batch.Length > 0) progress?.Invoke(batch);
        }

        // Normal refresh: join the entire list by ID without any profile calls.
        Publish(pending.Where(name => pins?.ContainsKey(name) == true)
            .Select(name => Match(name, pins![name])).ToArray());

        try
        {
            // Existing installations only have handles. Match the canonical
            // names reported by TikTok's lightweight share links once, skipping
            // the common participant (the signed-in account).
            if (pending.Count > 0)
            {
                var peers = MissingPeers(rows, results, pending.Count);
                foreach (var batch in peers.Chunk(3))
                {
                    token.ThrowIfCancellationRequested();
                    var links = await Task.WhenAll(batch.Select(async id =>
                        (Peer: id, Handle: await CanonicalHandleAsync(id, token))));
                    Publish(links.Where(x => x.Handle != null && pending.Contains(x.Handle))
                        .GroupBy(x => x.Handle!, StringComparer.OrdinalIgnoreCase)
                        .Where(g => g.Count() == 1)
                        .Select(g => Match(g.Key, g.Single().Peer)).ToArray());
                    if (pending.Count == 0) break;
                }
            }

            // Only unresolved names need a full profile. A slow or missing
            // profile cannot discard rows already delivered to the screen.
            foreach (var group in pending.ToArray().Chunk(2))
            {
                token.ThrowIfCancellationRequested();
                Publish(await Task.WhenAll(group.Select(async handle =>
                {
                    string? id = null;
                    try { id = await ResolveAsync(handle, token); }
                    catch (Exception) when (!token.IsCancellationRequested) { }
                    return Match(handle, id);
                })));
            }
            return results;
        }
        finally
        {
            if (SameSession) _cache?.Save(results.Values, now);
        }
    }

    private static IEnumerable<string> MissingPeers(List<StreakRecord> rows,
        Dictionary<string, FriendStreak> saved, int missing)
    {
        var pairs = rows.Select(r => r.Participants()).OfType<string[]>().ToList();
        if (pairs.Count < 2) return [];
        var common = pairs[0].ToHashSet();
        foreach (var pair in pairs.Skip(1)) common.IntersectWith(pair);
        if (common.Count != 1) return [];
        var known = saved.Values.Select(f => f.Peer).ToHashSet();
        var peers = pairs.SelectMany(p => p).Distinct()
            .Where(id => !common.Contains(id) && !known.Contains(id)).ToArray();
        // Avoid scanning an entire inbox for a single manually added friend.
        return peers.Length <= missing * 2 ? peers : [];
    }

    internal async Task<StreakRecord?> ReadPeerAsync(string peer, CancellationToken token) =>
        StreakRecord.Match(await ReadAsync(token), peer);

    private async Task<string?> CanonicalHandleAsync(string id, CancellationToken token)
    {
        if (!StreakRecord.IsId(id)) return null;
        try
        {
            // Only read the first-party Location header. No page load or cookies.
            using var response = await PublicProfileAsync("share/user/" + id, token);
            var link = response.Headers.Location;
            if ((int)response.StatusCode is not (301 or 302 or 307 or 308) ||
                link is not { IsAbsoluteUri: true, Scheme: "https", Host: "www.tiktok.com", IsDefaultPort: true } ||
                link.UserInfo.Length != 0 || !link.AbsolutePath.StartsWith("/@", StringComparison.Ordinal)) return null;
            string handle = link.AbsolutePath[2..].TrimEnd('/');
            return handle.Length is > 0 and <= 64 &&
                handle.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_') ? handle : null;
        }
        catch (Exception) when (!token.IsCancellationRequested) { return null; }
    }

    private async Task<StreakProfile?> LookupHandleAsync(string id, CancellationToken token)
    {
        var handle = await CanonicalHandleAsync(id, token);
        if (handle == null) return null;
        try
        {
            var profile = await ProfileAsync(handle, token, retryEmpty: false, canonicalPeer: id);
            return profile?.Peer == id ? profile : null;
        }
        catch (Exception) when (!token.IsCancellationRequested) { return null; }
    }

    internal async Task<StreakImport> DiscoverAsync(IEnumerable<string> saved, long now,
        Func<string[], Task<string?>> selectFriend, CancellationToken token)
    {
        var rows = await ReadAsync(token);
        var result = await StreakImport.FindAsync(rows, saved, now, LookupHandleAsync, selectFriend, token);
        if (!SameSession) throw new InvalidOperationException("TikTok session changed.");
        return result;
    }

    // A previously verified ID is authoritative. Never resolve a new owner of
    // an old handle as a substitute. Round-trip a changed name before saving.
    internal async Task<(string Peer, string Handle)?> IdentityAsync(string handle, string? pinned,
        CancellationToken token)
    {
        try
        {
            var peer = pinned ?? await ResolveAsync(handle, token);
            if (!StreakRecord.IsId(peer) || !SameSession) return null;
            // A new friend was just resolved from the exact @handle. A second
            // share-link redirect is only needed to follow an existing ID.
            if (pinned == null) return (peer!, handle);
            var canonical = await CanonicalHandleAsync(peer!, token);
            if (canonical == null || !SameSession) return null;
            if (!canonical.Equals(handle, StringComparison.OrdinalIgnoreCase))
            {
                if (await ResolveAsync(canonical, token) != peer || !SameSession) return null;
            }
            return (peer!, canonical);
        }
        catch (Exception) when (!token.IsCancellationRequested) { return null; }
    }

    private static bool Success(byte[] payload)
    {
        using var doc = JsonDocument.Parse(payload);
        return doc.RootElement.GetProperty("status_code").GetInt32() == 0;
    }

    internal async Task<bool> AuthorizeAsync(FriendStreak target, CancellationToken token)
    {
        if (await ResolveAsync(target.Handle, token) != target.Peer) return false;
        return Success(await RequestAsync($"info?peer_user_id={target.Peer}" +
            $"&conversation_id={Uri.EscapeDataString(target.Record!.Chat)}&conversation_type=1&scene=pet_chat_page", token));
    }

    internal async Task<bool> RestoreAsync(string peer, CancellationToken token) =>
        Success(await RequestAsync("restore", token, peer));
}
