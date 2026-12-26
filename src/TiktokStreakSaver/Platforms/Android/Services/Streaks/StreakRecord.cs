using System.Text;

namespace TiktokStreakSaver.Streaks;

internal enum Flame { Unknown, None, Bright, Gray, Ended }

internal sealed record StreakRecord(string Chat, int Days, long ActiveBefore, long EndAt,
    long RestoreUntil, int? Remaining)
{
    public Flame At(long now)
    {
        if (Days < 3) return Flame.None;
        if (EndAt <= 0) return Flame.Unknown;
        if (now >= EndAt) return Flame.Ended;
        if (ActiveBefore <= 0 || ActiveBefore > EndAt) return Flame.Unknown;
        return now < ActiveBefore ? Flame.Bright : Flame.Gray;
    }

    public bool CanRestore(long now) =>
        At(now) == Flame.Ended && Remaining is > 0 && now < RestoreUntil;

    public string[]? Participants()
    {
        var parts = Chat.Split(':');
        return parts.Length == 4 && parts[0] == "0" && parts[1] == "1" &&
            IsId(parts[2]) && IsId(parts[3]) && parts[2] != parts[3] ? [parts[2], parts[3]] : null;
    }

    // Match exactly one of the two participants, never a prefix, type or group ID.
    public static StreakRecord? Match(IEnumerable<StreakRecord> rows, string peer)
    {
        StreakRecord? match = null;
        foreach (var row in rows)
        {
            if (row.Participants()?.Contains(peer) != true) continue;
            if (match != null) throw new InvalidDataException("Ambiguous conversation.");
            match = row;
        }
        return match;
    }

    internal static bool IsId(string? value) =>
        value is { Length: > 0 and <= 20 } && value[0] != '0' && value.All(char.IsAsciiDigit);
}

// TikTok's streak list is a protobuf envelope with repeated StreakValue rows.
// Only the fields needed for a private chat are interpreted. Fail closed on
// malformed wire data rather than treating a partial response as a lost streak.
internal static class StreakList
{
    public static List<StreakRecord> Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > 4_194_304) throw new InvalidDataException();
        var rows = new List<StreakRecord>();
        while (!bytes.IsEmpty)
        {
            var key = ReadInt(ref bytes);
            if (key != 10) { Skip(key, ref bytes); continue; }
            var row = ReadRow(ReadBytes(ref bytes));
            if (row is not null) rows.Add(row);
        }
        return rows;
    }

    private static StreakRecord? ReadRow(ReadOnlySpan<byte> bytes)
    {
        string? chat = null;
        long type = 0, days = 0, active = 0, end = 0, until = 0, remaining = 0;
        var seen = new HashSet<long>();
        while (!bytes.IsEmpty)
        {
            var key = ReadInt(ref bytes);
            long field = key >> 3;
            if (field is not (3 or 5 or 6 or 11 or 12 or 100 or 101))
            {
                Skip(key, ref bytes);
                continue;
            }
            if (!seen.Add(field) || (key & 7) != (field == 101 ? 2 : 0))
                throw new InvalidDataException();
            switch (field)
            {
                case 3: days = ReadInt(ref bytes); break;
                case 5: until = ReadInt(ref bytes); break;
                case 6: remaining = ReadInt(ref bytes); break;
                case 11: active = ReadInt(ref bytes); break;
                case 12: end = ReadInt(ref bytes); break;
                case 100: type = ReadInt(ref bytes); break;
                case 101: chat = Encoding.UTF8.GetString(ReadBytes(ref bytes)); break;
            }
        }
        if (type != 1 || chat == null) return null;
        if (days > int.MaxValue || remaining > int.MaxValue) throw new InvalidDataException();
        return new(chat, (int)days, active, end, until, seen.Contains(6) ? (int)remaining : null);
    }

    private static long ReadInt(ref ReadOnlySpan<byte> bytes)
    {
        long value = 0;
        for (int shift = 0; shift < 63 && !bytes.IsEmpty; shift += 7)
        {
            byte part = bytes[0];
            bytes = bytes[1..];
            value |= (long)(part & 127) << shift;
            if (part < 128) return value;
        }
        throw new InvalidDataException();
    }

    private static ReadOnlySpan<byte> ReadBytes(ref ReadOnlySpan<byte> bytes)
    {
        var length = ReadInt(ref bytes);
        if (length > bytes.Length) throw new InvalidDataException();
        var result = bytes[..(int)length];
        bytes = bytes[(int)length..];
        return result;
    }

    private static void Skip(long key, ref ReadOnlySpan<byte> bytes)
    {
        if (key < 8) throw new InvalidDataException();
        switch (key & 7)
        {
            case 0: ReadInt(ref bytes); break;
            case 1 when bytes.Length >= 8: bytes = bytes[8..]; break;
            case 2: ReadBytes(ref bytes); break;
            case 5 when bytes.Length >= 4: bytes = bytes[4..]; break;
            default: throw new InvalidDataException();
        }
    }
}
