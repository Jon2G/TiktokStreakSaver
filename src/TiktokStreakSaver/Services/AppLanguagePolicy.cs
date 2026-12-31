namespace TiktokStreakSaver.Services;

/// <summary>
/// Pure policy for normalizing and resolving the user's preferred app language.
/// Defaults to following the system language.
/// </summary>
public static class AppLanguagePolicy
{
    public const string SystemDefault = "system";

    /// <summary>
    /// Supported language options in UI picker order.
    /// </summary>
    public static readonly string[] Options =
    {
        SystemDefault,
        "en",
        "es",
        "fr",
        "pt",
        "de",
        "it"
    };

    public static bool IsSupported(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var candidate = value.Trim().ToLowerInvariant();
        return Array.IndexOf(Options, candidate) >= 0;
    }

    public static string Normalize(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return SystemDefault;

        var candidate = stored.Trim().ToLowerInvariant();
        return Array.IndexOf(Options, candidate) >= 0 ? candidate : SystemDefault;
    }

    public static string ResolveCultureName(string? stored, string systemCultureName)
    {
        var normalized = Normalize(stored);
        return normalized == SystemDefault ? systemCultureName : normalized;
    }
}
