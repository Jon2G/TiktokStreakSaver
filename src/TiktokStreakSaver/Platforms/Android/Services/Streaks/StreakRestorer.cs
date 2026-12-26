namespace TiktokStreakSaver.Streaks;

internal enum RestoreResult { Skipped, Unavailable, AlreadyAttempted, Restored, Declined, Unconfirmed }

internal sealed class StreakRestorer(StreakApi api, Func<StreakRecord, bool> reserve,
    TimeProvider clock, TimeSpan delay)
{
    private long Now => clock.GetUtcNow().ToUnixTimeSeconds();

    internal async Task<RestoreResult> TryAsync(FriendStreak friend, Func<bool> allowed,
        CancellationToken token)
    {
        var old = friend.Record;
        var peer = friend.Peer;
        if (friend.IsSaved || old == null || peer == null || !old.CanRestore(Now) ||
            StreakRecord.Match([old], peer) == null || !allowed()) return RestoreResult.Skipped;

        bool reserved = false;
        try
        {
            if (!await api.AuthorizeAsync(friend, token)) return RestoreResult.Unavailable;
            // Another chat or device may have already used the last restore.
            var latest = await api.ReadPeerAsync(peer, token);
            if (latest == null || latest.Chat != old.Chat || latest.EndAt != old.EndAt ||
                latest.Days != old.Days || !latest.CanRestore(Now)) return RestoreResult.Skipped;

            token.ThrowIfCancellationRequested();
            if (!api.SameSession || !allowed()) return RestoreResult.Skipped;
            // Commit before dispatch. An ambiguous result must survive process death.
            if (!reserve(latest)) return RestoreResult.AlreadyAttempted;
            reserved = true;
            if (!await api.RestoreAsync(peer, token)) return RestoreResult.Declined;

            for (int attempt = 0; attempt < 5; attempt++)
            {
                await Task.Delay(delay, token);
                var updated = await api.ReadPeerAsync(peer, token);
                if (updated != null && updated.Chat == latest.Chat && updated.Days >= latest.Days &&
                    updated.EndAt > latest.EndAt && updated.EndAt > Now && api.SameSession)
                    return RestoreResult.Restored;
            }
            return RestoreResult.Unconfirmed;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return reserved ? RestoreResult.Unconfirmed : RestoreResult.Unavailable;
        }
    }
}
