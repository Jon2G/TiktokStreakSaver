using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TiktokStreakSaver.Streaks;

// One small, private snapshot per installation. An account change invalidates
// the entire snapshot. Neither the login cookie nor raw responses are stored.
internal sealed record StreakSnapshot(string Scope, FriendStreak[] Items);

[JsonSerializable(typeof(StreakSnapshot))]
internal partial class StreakCacheJson : JsonSerializerContext { }

internal sealed class StreakCache(string path, string session)
{
    private static readonly object Gate = new();
    private readonly string _scope = Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes("streak-cache:" + session)));
    private const int Day = 86400;

    internal Dictionary<string, FriendStreak> Read(long now)
    {
        var entries = new Dictionary<string, FriendStreak>(StringComparer.OrdinalIgnoreCase);
        lock (Gate)
        {
            try
            {
                if (!File.Exists(path)) return entries;
                var saved = JsonSerializer.Deserialize(File.ReadAllBytes(path), StreakCacheJson.Default.StreakSnapshot);
                if (saved?.Scope != _scope || saved.Items == null) return entries;
                foreach (var item in saved.Items)
                {
                    if (item == null || !StreakRecord.IsId(item.Peer) || !CanDisplay(item, now)) continue;
                    if (item.Record is { } row && (string.IsNullOrEmpty(row.Chat) ||
                        row.Participants()?.Contains(item.Peer!) != true)) continue;
                    entries[item.Peer!] = item with { IsSaved = true };
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // Losing a cache must never prevent a live check.
            }
        }
        return entries;
    }

    internal static bool CanDisplay(FriendStreak item, long now) =>
        item.CheckedAt > now - Day && item.CheckedAt <= now && item.At(item.CheckedAt) != Flame.Unknown;

    internal void Save(IEnumerable<FriendStreak> updates, long now)
    {
        lock (Gate)
        {
            var entries = Read(now);
            foreach (var item in updates)
            {
                if (item.IsSaved || !StreakRecord.IsId(item.Peer) || !CanDisplay(item, now)) continue;
                if (entries.TryGetValue(item.Peer!, out var previous) && previous.CheckedAt > item.CheckedAt) continue;
                entries[item.Peer!] = item with { Handle = "", DisplayName = "" };
            }
            try
            {
                var snapshot = new StreakSnapshot(_scope, entries.Values.ToArray());
                File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(snapshot, StreakCacheJson.Default.StreakSnapshot));
                File.Move(path + ".tmp", path, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Return live results even when this device is out of storage.
            }
        }
    }

    internal static void Clear(string path)
    {
        lock (Gate)
        {
            try { File.Delete(path); File.Delete(path + ".tmp"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
