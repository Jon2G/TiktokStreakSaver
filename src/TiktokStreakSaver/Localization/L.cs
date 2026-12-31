using System.Globalization;
using System.Resources;
using TiktokStreakSaver.Services;

namespace TiktokStreakSaver.Localization;

/// <summary>
/// UI strings from Resources/Strings. The language follows the device (or Android per-app language)
/// unless overridden in Settings; anything without a translation falls back to English.
/// Diagnostic logs stay in English.
/// </summary>
public static class L
{
    private static readonly ResourceManager Resources =
        new("TiktokStreakSaver.Resources.Strings.AppResources", typeof(L).Assembly);

    private static readonly CultureInfo SystemCulture = CultureInfo.CurrentUICulture;

    public static void ApplyLanguage(string? stored)
    {
        var resolvedName = AppLanguagePolicy.ResolveCultureName(stored, SystemCulture.Name);
        CultureInfo culture;
        try
        {
            culture = resolvedName == SystemCulture.Name
                ? SystemCulture
                : CultureInfo.GetCultureInfo(resolvedName);
        }
        catch (CultureNotFoundException)
        {
            culture = SystemCulture;
        }

        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    public static string T(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    public static string F(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);
}
