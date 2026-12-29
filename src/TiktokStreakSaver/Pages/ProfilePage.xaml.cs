using TiktokStreakSaver.Localization;
using Microsoft.Maui.Controls.Shapes;
using TiktokStreakSaver.Services;

namespace TiktokStreakSaver.Pages;

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public partial class ProfilePage : ContentPage
{
    private readonly SessionService _sessionService;
    private readonly SettingsService _settingsService;
    private bool _suppressRandomizeToggle = false;
    private bool _suppressChatPriorityChanged = false;
    private bool _suppressScheduleUi = false;
#if ANDROID
    private readonly UpdateService _updateService;
    private readonly DirectMessageSettings _directMessageSettings;
    private bool _suppressDirectUsernameModeToggle = false;
    private bool _isCheckingUpdates = false;
    private bool _suppressUpdateChannelChanged = false;
    private string? _latestStableUrl;
    private const string DefaultReleasesUrl = "https://github.com/Jon2G/TiktokStreakSaver/releases/latest";
#endif

    public ProfilePage()
    {
        InitializeComponent();
        _sessionService = new SessionService();
        _settingsService = new SettingsService();
#if ANDROID
        _updateService = new UpdateService();
        _directMessageSettings = new DirectMessageSettings();
#endif
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
            await UpdateLoginButtonStateAsync());
    }

    private Color GetThemeColor(string key, string fallbackHex = "#92979E")
    {
        if (Application.Current != null && Application.Current.Resources.TryGetValue(key, out var resource) && resource is Color color)
            return color;
        return Color.FromArgb(fallbackHex);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        SessionState.Changed -= OnSessionStateChanged;
        SessionState.Changed += OnSessionStateChanged;

        this.Opacity = 0;
        this.TranslationY = 12;
        await Task.WhenAll(
            this.FadeTo(1, 280, Easing.SinInOut),
            this.TranslateTo(0, 0, 280, Easing.SinInOut));

        LoadProfilePhoto();

        DisplayNameEntry.Text = _sessionService.GetDisplayName();

        SkipUnreachableSwitch.IsToggled = _settingsService.GetSkipUnreachableUsers();
        _suppressRandomizeToggle = true;
        try
        {
            RandomizeMessagesSwitch.IsToggled = _settingsService.GetRandomizeNormalMessages();
        }
        finally
        {
            _suppressRandomizeToggle = false;
        }
        SendOnBatteryLowSwitch.IsToggled = _settingsService.GetSendOnBatteryLow();

        _suppressChatPriorityChanged = true;
        ChatPriorityPicker.ItemsSource = new[] { L.T("Mixed"), L.T("Friends_first"), L.T("Groups_first") };
        ChatPriorityPicker.SelectedIndex = _settingsService.GetChatPriority() switch
        {
            SettingsService.ChatPriorityFriendsFirst => 1,
            SettingsService.ChatPriorityGroupsFirst => 2,
            _ => 0
        };
        _suppressChatPriorityChanged = false;

        _suppressScheduleUi = true;
        try
        {
            ScheduleSwitch.IsToggled = _settingsService.IsScheduled();
            FixedTimeSwitch.IsToggled = _settingsService.GetUseFixedTime();
            ScheduleTimePicker.Time = new TimeSpan(
                _settingsService.GetFixedTimeHour(),
                _settingsService.GetFixedTimeMinute(), 0);
        }
        finally
        {
            _suppressScheduleUi = false;
        }

        ScheduleOptionsPanel.IsVisible = ScheduleSwitch.IsToggled;
        TimePickerRow.IsVisible = FixedTimeSwitch.IsToggled;
        IntervalPanel.IsVisible = !FixedTimeSwitch.IsToggled;
        UpdateLateFixedTimeWarning();

        UpdateIntervalLabels();

        VersionLabel.Text = $"v{AppInfo.Current.VersionString}";

#if IOS
        IosShortcutsSettingsPanel.IsVisible = true;
        AndroidSchedulingPanel.IsVisible = false;
        CheckUpdatesButton.IsVisible = false;
        AltStoreUpdatesLabel.IsVisible = true;
#else
        IosShortcutsSettingsPanel.IsVisible = false;
        AndroidSchedulingPanel.IsVisible = true;
        InitializeUpdateChannelUi();
#endif

#if ANDROID
        _suppressDirectUsernameModeToggle = true;
        try
        {
            DirectUsernameModeSwitch.IsToggled = _directMessageSettings.GetDirectUsernameMode();
        }
        finally
        {
            _suppressDirectUsernameModeToggle = false;
        }
#endif

        await UpdateLoginButtonStateAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        SessionState.Changed -= OnSessionStateChanged;
    }

    private void LoadProfilePhoto()
    {
        var photoPath = _sessionService.GetProfileImagePath();
        if (!string.IsNullOrEmpty(photoPath) && System.IO.File.Exists(photoPath))
        {
            ProfilePhoto.Source = ImageSource.FromFile(photoPath);
            ProfilePhoto.IsVisible = true;
            ProfileEmoji.IsVisible = false;
            ProfilePhoto.Clip = new EllipseGeometry
            {
                Center = new Point(28, 28),
                RadiusX = 28,
                RadiusY = 28
            };
        }
        else
        {
            ProfilePhoto.IsVisible = false;
            ProfileEmoji.IsVisible = true;
        }
    }

    private async void OnProfilePhotoTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            var result = await MediaPicker.Default.PickPhotoAsync(new MediaPickerOptions
            {
                Title = L.T("Please_pick_a_photo")
            });

            if (result != null)
            {
                var newFile = System.IO.Path.Combine(FileSystem.AppDataDirectory, result.FileName);
                var oldPath = _sessionService.GetProfileImagePath();
                if (!string.IsNullOrEmpty(oldPath) && oldPath != newFile && System.IO.File.Exists(oldPath))
                {
                    try { System.IO.File.Delete(oldPath); } catch { }
                }

                using (var stream = await result.OpenReadAsync())
                using (var newStream = System.IO.File.Create(newFile))
                    await stream.CopyToAsync(newStream);

                _sessionService.SetProfileImagePath(newFile);
                LoadProfilePhoto();
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert(L.T("Photo"), L.F("Could_not_pick_photo_0", ex.Message), L.T("OK"));
        }
    }

    private void OnDisplayNameChanged(object? sender, EventArgs e)
    {
        _sessionService.SetDisplayName(DisplayNameEntry.Text ?? "User");
    }

    private async Task UpdateLoginButtonStateAsync()
    {
        bool runReady = await SessionRefreshHelper.RefreshAndGetRunReadyAsync(_sessionService);
        await ApplyLoginButtonStateAsync(runReady);
    }

    private async Task ApplyLoginButtonStateAsync(bool isSessionValid)
    {
        await LoginButton.FadeTo(0.5, 100);

        if (isSessionValid)
        {
            LoginButton.Text = L.T("Session_OK");
            LoginButton.BackgroundColor = GetThemeColor("Success", "#22946E");
            LoginButton.IsEnabled = false;
            SessionDot.BackgroundColor = GetThemeColor("Success", "#22946E");
            SessionStatusLabel.Text = L.T("Session_active");
            var lastCheck = _sessionService.GetLastCheckTime();
            SessionLastCheckLabel.Text = lastCheck.HasValue ? L.F("Verified_0_MMM_dd_HH", lastCheck.Value) : "";
        }
        else
        {
            LoginButton.Text = L.T("Login_to_TikTok");
            LoginButton.BackgroundColor = GetThemeColor("Primary", "#FE2C55");
            LoginButton.IsEnabled = true;
            SessionDot.BackgroundColor = GetThemeColor(L.T("Error"), "#9C2121");
            SessionStatusLabel.Text = L.T("Not_logged_in");
            SessionLastCheckLabel.Text = L.T("Tap_below_to_login");
        }

        await LoginButton.FadeTo(1.0, 200);
    }

    private async void UpdateLoginButtonState(bool isSessionValid)
    {
        await ApplyLoginButtonStateAsync(isSessionValid);
    }

    private async void OnLoginClicked(object? sender, EventArgs e)
    {
        await Navigation.PushAsync(new LoginPage());
        await UpdateLoginButtonStateAsync();
    }

    private async void OnShortcutTutorialClicked(object? sender, EventArgs e)
    {
        await Navigation.PushAsync(new IosShortcutTutorialPage());
    }

    private async void OnIosLimitationsClicked(object? sender, EventArgs e)
    {
        await Navigation.PushAsync(new IosLimitationsPage());
    }

    private void OnScheduleToggled(object? sender, ToggledEventArgs e)
    {
        if (_suppressScheduleUi)
            return;

        ScheduleOptionsPanel.IsVisible = e.Value;
        _settingsService.SetScheduled(e.Value);
        UpdateLateFixedTimeWarning();
#if ANDROID
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        if (e.Value)
            TiktokStreakSaver.Platforms.Android.StreakScheduler.ScheduleNextRun(context);
        else
            TiktokStreakSaver.Platforms.Android.StreakScheduler.CancelSchedule(context);
#endif
    }

    private void OnFixedTimeToggled(object? sender, ToggledEventArgs e)
    {
        if (_suppressScheduleUi)
            return;

        _settingsService.SetUseFixedTime(e.Value);
        TimePickerRow.IsVisible = e.Value;
        IntervalPanel.IsVisible = !e.Value;
        UpdateLateFixedTimeWarning();
#if ANDROID
        if (_settingsService.IsScheduled())
        {
            var context = Platform.CurrentActivity ?? Android.App.Application.Context;
            TiktokStreakSaver.Platforms.Android.StreakScheduler.ScheduleNextRun(context);
        }
#endif
    }

    private void OnTimePickerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TimePicker.Time)) return;
        if (_suppressScheduleUi) return;

        var time = ScheduleTimePicker.Time;
        _settingsService.SetFixedTimeHour(time.Hours);
        _settingsService.SetFixedTimeMinute(time.Minutes);
        UpdateLateFixedTimeWarning();
#if ANDROID
        if (_settingsService.IsScheduled() && _settingsService.GetUseFixedTime())
        {
            var context = Platform.CurrentActivity ?? Android.App.Application.Context;
            TiktokStreakSaver.Platforms.Android.StreakScheduler.ScheduleNextRun(context);
        }
#endif
    }

    private void UpdateLateFixedTimeWarning()
    {
        var show = ScheduleSwitch.IsToggled
                   && FixedTimeSwitch.IsToggled
                   && ScheduleTimeCalculator.NeedsLateFixedTimeWarning(
                       ScheduleTimePicker.Time.Hours,
                       ScheduleTimePicker.Time.Minutes,
                       SettingsService.MaxRetriesPerDay);
        LateFixedTimeWarningLabel.IsVisible = show;
    }

    private void OnIntervalMinusTapped(object? sender, TappedEventArgs e) => ChangeIntervalHours(-1);

    private void OnIntervalPlusTapped(object? sender, TappedEventArgs e) => ChangeIntervalHours(1);

    private void ChangeIntervalHours(int delta)
    {
        var current = _settingsService.GetIntervalHours();
        var hours = Math.Clamp(current + delta, 1, 23);
        if (hours == current) return;
        _settingsService.SetIntervalHours(hours);
        UpdateIntervalLabels();
#if ANDROID
        if (_settingsService.IsScheduled())
        {
            var ctx = Platform.CurrentActivity ?? Android.App.Application.Context;
            TiktokStreakSaver.Platforms.Android.StreakScheduler.ScheduleNextRun(ctx);
        }
#endif
    }

    private void UpdateIntervalLabels()
    {
        var hours = _settingsService.GetIntervalHours();
        IntervalHoursValueLabel.Text = hours.ToString();
        IntervalMinusButton.Opacity = hours > 1 ? 1 : 0.35;
        IntervalPlusButton.Opacity = hours < 23 ? 1 : 0.35;
        IntervalSummaryLabel.Text = hours == 1
            ? L.T("Every_hour_between_automatic_runs")
            : L.F("Every_0_hours_between_automatic", hours);
    }

    private void OnDirectUsernameModeToggled(object? sender, ToggledEventArgs e)
    {
#if ANDROID
        if (_suppressDirectUsernameModeToggle)
            return;

        _directMessageSettings.SetDirectUsernameMode(e.Value);
#endif
    }

    private void OnSkipUnreachableToggled(object? sender, ToggledEventArgs e)
    {
        _settingsService.SetSkipUnreachableUsers(e.Value);
    }

    private void OnRandomizeMessagesToggled(object? sender, ToggledEventArgs e)
    {
        if (_suppressRandomizeToggle)
            return;

        _settingsService.SetRandomizeNormalMessages(e.Value);
        SessionState.NotifyChanged();
    }

    private void OnChatPriorityChanged(object? sender, EventArgs e)
    {
        if (_suppressChatPriorityChanged)
            return;

        var value = ChatPriorityPicker.SelectedIndex switch
        {
            1 => SettingsService.ChatPriorityFriendsFirst,
            2 => SettingsService.ChatPriorityGroupsFirst,
            _ => SettingsService.ChatPriorityMixed
        };
        _settingsService.SetChatPriority(value);
    }

    private void OnSendOnBatteryLowToggled(object? sender, ToggledEventArgs e)
    {
        _settingsService.SetSendOnBatteryLow(e.Value);
    }

    private async void OnAboutClicked(object? sender, EventArgs e)
    {
        string currentVersion = AppInfo.Current.VersionString;
        bool isPrerelease = ParsedAppVersion.TryParse(currentVersion, out var parsed) && parsed.IsPrerelease;
        await Navigation.PushModalAsync(new AboutPopupPage(
            L.T("About_Streak_Saver"), currentVersion, string.Empty, false, null, isPrerelease));
    }

#if ANDROID
    private void InitializeUpdateChannelUi()
    {
        UpdateChannelPanel.IsVisible = true;
        ChannelBadgeBorder.IsVisible = true;

        _suppressUpdateChannelChanged = true;
        try
        {
            UpdateChannelPicker.ItemsSource = new[] { L.T("Channel_Stable"), L.T("Channel_Canary") };
            var channel = _settingsService.GetUpdateChannel();
            UpdateChannelPicker.SelectedIndex = channel == UpdateChannel.Canary ? 1 : 0;
            ApplyUpdateChannelVisuals(channel);
        }
        finally
        {
            _suppressUpdateChannelChanged = false;
        }
    }

    private void ApplyUpdateChannelVisuals(UpdateChannel channel)
    {
        bool installedPrerelease = ParsedAppVersion.TryParse(AppInfo.Current.VersionString, out var parsed) && parsed.IsPrerelease;
        bool showCanaryStyle = channel == UpdateChannel.Canary || installedPrerelease;

        ChannelBadgeLabel.Text = showCanaryStyle
            ? L.T("Channel_Canary_Badge")
            : L.T("Channel_Stable");

        if (showCanaryStyle)
        {
            ChannelBadgeBorder.SetAppTheme<Brush>(
                Border.StrokeProperty,
                new SolidColorBrush(Color.FromArgb("#FCD34D")),
                new SolidColorBrush(Color.FromArgb("#92400E")));
            ChannelBadgeBorder.SetAppThemeColor(
                VisualElement.BackgroundColorProperty,
                Color.FromArgb("#FFFBEB"),
                Color.FromArgb("#451A03"));
            ChannelBadgeLabel.SetAppThemeColor(
                Label.TextColorProperty,
                Color.FromArgb("#92400E"),
                Color.FromArgb("#FCD34D"));
        }
        else
        {
            ChannelBadgeBorder.SetAppTheme<Brush>(
                Border.StrokeProperty,
                new SolidColorBrush(GetThemeColor("Gray200", "#E5E7EB")),
                new SolidColorBrush(GetThemeColor("Gray700", "#2E3036")));
            ChannelBadgeBorder.SetAppThemeColor(
                VisualElement.BackgroundColorProperty,
                GetThemeColor("Gray100", "#F2F3F5"),
                GetThemeColor("Gray800", "#232528"));
            ChannelBadgeLabel.SetAppThemeColor(
                Label.TextColorProperty,
                GetThemeColor("Gray600", "#3F4147"),
                GetThemeColor("Gray300", "#B0B4BA"));
        }

        SwitchBackToStableButton.IsVisible = channel == UpdateChannel.Canary;
        AheadOfStableBanner.IsVisible = channel == UpdateChannel.Stable && installedPrerelease;
    }

    private async void OnUpdateChannelChanged(object? sender, EventArgs e)
    {
        if (_suppressUpdateChannelChanged || UpdateChannelPicker.SelectedIndex < 0)
            return;

        var selectedChannel = UpdateChannelPicker.SelectedIndex == 1
            ? UpdateChannel.Canary
            : UpdateChannel.Stable;

        var currentChannel = _settingsService.GetUpdateChannel();
        if (selectedChannel == currentChannel)
            return;

        if (selectedChannel == UpdateChannel.Canary)
        {
            bool enable = await DisplayAlert(
                L.T("Canary_OptIn_Title"),
                L.T("Canary_OptIn_Message"),
                L.T("Canary_Enable"),
                L.T("Cancel"));

            if (!enable)
            {
                _suppressUpdateChannelChanged = true;
                try
                {
                    UpdateChannelPicker.SelectedIndex = 0;
                }
                finally
                {
                    _suppressUpdateChannelChanged = false;
                }
                return;
            }

            _settingsService.SetUpdateChannel(UpdateChannel.Canary);
            ApplyUpdateChannelVisuals(UpdateChannel.Canary);
            await CheckUpdatesForChannelAsync(UpdateChannel.Canary, showFeedbackWhenQuiet: false);
            return;
        }

        await SwitchBackToStableAsync();
    }

    private async void OnSwitchBackToStableClicked(object? sender, EventArgs e)
    {
        await SwitchBackToStableAsync();
    }

    private async Task SwitchBackToStableAsync()
    {
        _settingsService.SetUpdateChannel(UpdateChannel.Stable);

        _suppressUpdateChannelChanged = true;
        try
        {
            UpdateChannelPicker.SelectedIndex = 0;
        }
        finally
        {
            _suppressUpdateChannelChanged = false;
        }

        ApplyUpdateChannelVisuals(UpdateChannel.Stable);
        await CheckUpdatesForChannelAsync(UpdateChannel.Stable, showFeedbackWhenQuiet: true);
    }

    private async Task CheckUpdatesForChannelAsync(UpdateChannel channel, bool showFeedbackWhenQuiet)
    {
        if (_isCheckingUpdates) return;
        _isCheckingUpdates = true;
        try
        {
            var info = await _updateService.CheckForUpdatesAsync(channel, forceRefresh: true);
            if (info == null)
            {
                if (showFeedbackWhenQuiet)
                {
                    await DisplayAlert(
                        L.T("Channel_Switched_Stable_Title"),
                        L.T("Channel_Switched_Stable_Message"),
                        L.T("OK"));
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(info.LatestStableUrl))
                _latestStableUrl = info.LatestStableUrl;

            string remoteVersion = info.LatestVersion.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? info.LatestVersion.Substring(1)
                : info.LatestVersion;

            if (info.Status == UpdateStatus.UpdateAvailable)
            {
                await Navigation.PushModalAsync(new AboutPopupPage(
                    L.T("Update_Available"),
                    remoteVersion,
                    info.Changelog,
                    true,
                    info.ApkDownloadUrl,
                    info.IsPrerelease,
                    info.ReleaseUrl));
            }
            else if (info.Status == UpdateStatus.AheadOfStable)
            {
                AheadOfStableBanner.IsVisible = true;
                await DisplayAlert(
                    L.T("Ahead_Of_Stable_Title"),
                    L.T("Ahead_Of_Stable_Message"),
                    L.T("OK"));
            }
            else if (showFeedbackWhenQuiet)
            {
                await DisplayAlert(
                    L.T("Channel_Switched_Stable_Title"),
                    L.T("Channel_Switched_Stable_Message"),
                    L.T("OK"));
            }
        }
        catch
        {
            if (showFeedbackWhenQuiet)
            {
                await DisplayAlert(
                    L.T("Channel_Switched_Stable_Title"),
                    L.T("Channel_Switched_Stable_Message"),
                    L.T("OK"));
            }
        }
        finally
        {
            _isCheckingUpdates = false;
        }
    }

    private async void OnOpenLatestStableClicked(object? sender, EventArgs e)
    {
        try
        {
            var url = !string.IsNullOrWhiteSpace(_latestStableUrl) &&
                      _latestStableUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? _latestStableUrl
                : DefaultReleasesUrl;
            await Launcher.Default.OpenAsync(url);
        }
        catch { }
    }

    private async void OnCheckUpdatesClicked(object? sender, EventArgs e)
    {
        if (_isCheckingUpdates) return;
        _isCheckingUpdates = true;
        var originalText = CheckUpdatesButton.Text;
        try
        {
            CheckUpdatesButton.IsEnabled = false;
            CheckUpdatesButton.Text = L.T("Checking_2");

            var channel = _settingsService.GetUpdateChannel();
            var info = await _updateService.CheckForUpdatesAsync(channel, forceRefresh: true);
            if (info == null)
            {
                await DisplayAlert(L.T("Update_Check"), L.T("Could_not_reach_the_update"), L.T("OK"));
                return;
            }

            if (!string.IsNullOrWhiteSpace(info.LatestStableUrl))
                _latestStableUrl = info.LatestStableUrl;

            string currentVersion = AppInfo.Current.VersionString;
            string remoteVersion = info.LatestVersion.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? info.LatestVersion.Substring(1)
                : info.LatestVersion;

            if (info.Status == UpdateStatus.UpdateAvailable)
            {
                await Navigation.PushModalAsync(new AboutPopupPage(
                    L.T("Update_Available"),
                    remoteVersion,
                    info.Changelog,
                    true,
                    info.ApkDownloadUrl,
                    info.IsPrerelease,
                    info.ReleaseUrl));
            }
            else if (info.Status == UpdateStatus.AheadOfStable)
            {
                AheadOfStableBanner.IsVisible = true;
                await DisplayAlert(L.T("Ahead_Of_Stable_Title"), L.T("Ahead_Of_Stable_Message"), L.T("OK"));
            }
            else
            {
                await DisplayAlert(L.T("Up_to_Date"), L.F("You_are_already_on_the", currentVersion), L.T("OK"));
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert(L.T("Update_Check"), L.F("Update_check_failed_0", ex.Message), L.T("OK"));
        }
        finally
        {
            CheckUpdatesButton.Text = originalText;
            CheckUpdatesButton.IsEnabled = true;
            _isCheckingUpdates = false;
        }
    }
#else
    private void OnUpdateChannelChanged(object? sender, EventArgs e) { }
    private void OnSwitchBackToStableClicked(object? sender, EventArgs e) { }
    private void OnOpenLatestStableClicked(object? sender, EventArgs e) { }
    private void OnCheckUpdatesClicked(object? sender, EventArgs e) { }
#endif

    private async void OnPrivacyPolicyClicked(object? sender, EventArgs e)
    {
        await Navigation.PushAsync(new PrivacyPage());
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        bool confirm = await DisplayAlert(L.T("Logout"), L.T("This_will_clear_your_TikTok"), L.T("Logout"), L.T("Cancel"));
        if (confirm)
        {
            _sessionService.ClearSession();
            UpdateLoginButtonState(false);
        }
    }
}
