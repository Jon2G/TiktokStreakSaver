using TiktokStreakSaver.Services.Storage;

namespace TiktokStreakSaver.Services;

/// <summary>
/// Persists direct username messaging preferences via <see cref="AppStorageProvider.Current"/>
/// without modifying <see cref="SettingsService"/>.
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class DirectMessageSettings
{
    private const string DirectUsernameModeKey = "direct_username_mode";
    private const string DirectTargetUsernameKey = "direct_target_username";

    private readonly IAppStorage _storage = AppStorageProvider.Current;

    public bool GetDirectUsernameMode() =>
        _storage.GetBool(DirectUsernameModeKey, false);

    public void SetDirectUsernameMode(bool enabled) =>
        _storage.SetBool(DirectUsernameModeKey, enabled);

    public string GetLastDirectUsername()
    {
        var raw = _storage.GetString(DirectTargetUsernameKey, string.Empty);
        return DirectMessagePolicy.TryNormalizeUsername(raw, out var normalized, out _)
            ? normalized
            : string.Empty;
    }

    public void SetLastDirectUsername(string? username)
    {
        var value = DirectMessagePolicy.TryNormalizeUsername(username, out var normalized, out _)
            ? normalized
            : string.Empty;
        _storage.SetString(DirectTargetUsernameKey, value);
    }
}
