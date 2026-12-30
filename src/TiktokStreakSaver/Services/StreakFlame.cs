using System.Text.Json;

namespace TiktokStreakSaver.Services;

/// <summary>What TikTok's streak notices in a chat say about the flame.</summary>
public sealed class StreakFlame
{
    public int Level { get; set; }
    public bool Lost { get; set; }
    public int? Days { get; set; }
    public DateTime? DaysAsOf { get; set; }
    public DateTime? RestorableBefore { get; set; }

    /// <summary>For a live streak, the last known count plus the days since; for a lost one, its length.</summary>
    public int? EstimatedDays(DateTime now)
    {
        if (Days == null || Lost || DaysAsOf == null) return Days;
        return Days + Math.Max(0, (now.Date - DaysAsOf.Value.Date).Days);
    }

    /// <summary>A chat only loads recent history, so keep a known count the new reading cannot see.</summary>
    public static StreakFlame Merge(StreakFlame? saved, StreakFlame read)
    {
        if (read.Days == null && !read.Lost && saved is { Lost: false, Days: not null } && read.Level >= saved.Level)
            (read.Days, read.DaysAsOf) = (saved.Days, saved.DaysAsOf);
        return read;
    }

    /// <param name="noticesJson">[{"t": unix ms, "c": notice content JSON}], in any order.</param>
    public static StreakFlame? Parse(string noticesJson)
    {
        var notices = new List<(long Time, Dictionary<string, string> Values)>();
        try
        {
            using var doc = JsonDocument.Parse(noticesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                try
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var values = ReadValues(item.GetProperty("c").GetString());
                    if (values.ContainsKey("streak_badge_streak_level"))
                        notices.Add((item.GetProperty("t").GetInt64(), values));
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
                {
                    continue;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return null;
        }

        StreakFlame? flame = null;
        foreach (var (time, v) in notices.OrderBy(n => n.Time))
        {
            var at = DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime;
            int? num = v.TryGetValue("streak_badge_streak_num", out var n) && int.TryParse(n, out var parsed) ? parsed : null;
            var next = new StreakFlame
            {
                Level = int.TryParse(v["streak_badge_streak_level"], out var level) ? level : 0,
                Lost = v.GetValueOrDefault("streak_badge_style") == "grey"
            };

            if (next.Lost)
            {
                (next.Days, next.DaysAsOf) = (num, at);
                if (v.TryGetValue("restorable_before", out var r) && long.TryParse(r, out var until))
                    next.RestorableBefore = DateTimeOffset.FromUnixTimeSeconds(until).LocalDateTime;
            }
            else if (num != null)
                (next.Days, next.DaysAsOf) = (num, at);
            else if (flame is { Lost: true } && v.ContainsKey("streak_restores_remaining"))
                (next.Days, next.DaysAsOf) = (flame.Days, at); // restored: it continues where it was
            else if (flame is { Lost: false } && next.Level >= flame.Level)
                (next.Days, next.DaysAsOf) = (flame.Days, flame.DaysAsOf);

            flame = next;
        }
        return flame;
    }

    private static Dictionary<string, string> ReadValues(string? content)
    {
        var values = new Dictionary<string, string>();
        if (content == null || !content.StartsWith('{')) return values;

        using var doc = JsonDocument.Parse(content);
        if (!doc.RootElement.TryGetProperty("template", out var template)) return values;

        // The template arrives either as an array or as a string holding one.
        using var inner = template.ValueKind == JsonValueKind.String ? JsonDocument.Parse(template.GetString()!) : null;
        var parts = inner?.RootElement ?? template;
        if (parts.ValueKind != JsonValueKind.Array) return values;

        foreach (var part in parts.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Object || !part.TryGetProperty("extra", out var extra)
                || extra.ValueKind != JsonValueKind.Object) continue;
            foreach (var p in extra.EnumerateObject())
                values[p.Name] = p.Value.ToString();
        }
        return values;
    }
}
