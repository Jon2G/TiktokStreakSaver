namespace TiktokStreakSaver.Services;

internal static class DeviceClock
{
#if ANDROID
    private static bool Uses24Hours() => global::Android.Text.Format.DateFormat.Is24HourFormat(
        global::Android.App.Application.Context);

    private static bool _use24Hours = Uses24Hours();
    internal static event Action? Changed;

    internal static void Refresh()
    {
        var current = Uses24Hours();
        if (current == _use24Hours) return;
        _use24Hours = current;
        Changed?.Invoke();
    }
#else
    private const bool _use24Hours = true;
#endif

    internal static string Pattern => _use24Hours ? "HH:mm" : "h:mm tt";
    internal static string Time(DateTime value) => value.ToString(Pattern);
    internal static string WithDate(DateTime value) => value.ToString("MMM dd, " + Pattern);
    internal static string WithSeconds(DateTime value) => value.ToString(_use24Hours ? "HH:mm:ss" : "h:mm:ss tt");
}
