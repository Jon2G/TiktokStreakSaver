using System.Globalization;
using System.Resources;

namespace TiktokStreakSaver.Localization;

/// <summary>
/// UI strings from Resources/Strings. The language follows the device (or Android per-app language);
/// anything without a translation falls back to English. Diagnostic logs stay in English.
/// </summary>
public static class L
{
    private static readonly ResourceManager Resources =
        new("TiktokStreakSaver.Resources.Strings.AppResources", typeof(L).Assembly);

    public static string T(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    public static string F(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);
}
