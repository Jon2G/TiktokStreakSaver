using TiktokStreakSaver.Localization;
using Microsoft.Maui.Controls.Shapes;
using TiktokStreakSaver.Models;
using TiktokStreakSaver.Services;
using TiktokStreakSaver.Services.Storage;
using TiktokStreakSaver.Views;

namespace TiktokStreakSaver.Pages;

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public partial class DashboardPage : ContentPage
{
    private readonly SettingsService _settingsService;
    private readonly SessionService _sessionService;
#if ANDROID
    private readonly UpdateService _updateService;
    private readonly DirectMessageSettings _directMessageSettings;
    private bool _directUsernameLoaded;
    private bool _isCheckingForUpdates = false;
#endif
    private bool _isAppInForeground = false;
    private bool _suppressMessagePersist;
    private bool _messageSettingsLoaded;
    private string _messageDraft = string.Empty;
    private IDispatcherTimer? _statusTimer;
    private readonly NormalProgressDrawable _normalProgressDrawable;
    private string _lastLiveLogText = string.Empty;

    public DashboardPage()
    {
        InitializeComponent();
        _settingsService = new SettingsService();
        _sessionService = new SessionService();
#if ANDROID
        _updateService = new UpdateService();
        _directMessageSettings = new DirectMessageSettings();
#endif

        _normalProgressDrawable = new NormalProgressDrawable();
        OverviewProgressGraphicsView.Drawable = _normalProgressDrawable;
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await RefreshSessionUiAsync();
            ApplyMessageEditorMode(GetIsRunInProgress());
        });
    }

    private static bool GetIsRunInProgress()
    {
#if ANDROID
        return TiktokStreakSaver.Platforms.Android.Services.StreakService.IsRunning;
#elif IOS
        return Platforms.iOS.Services.IosStreakRunner.IsRunning;
#else
        return false;
#endif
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
        _isAppInForeground = true;
        SessionState.Changed -= OnSessionStateChanged;
        SessionState.Changed += OnSessionStateChanged;

#if IOS
        PullToRefreshHintLabel.IsVisible = false;
        NextRunTitleLabel.Text = L.T("Automation");
#endif

        this.Opacity = 0;
        this.TranslationY = 12;
        await Task.WhenAll(
            this.FadeTo(1, 280, Easing.SinInOut),
            this.TranslateTo(0, 0, 280, Easing.SinInOut));

#if ANDROID
        DirectMessagePanel.IsVisible = true;
        if (!_directUsernameLoaded)
        {
            DirectUsernameEntry.Text = _directMessageSettings.GetLastDirectUsername();
            _directUsernameLoaded = true;
        }
#endif

        GreetingLabel.Text = L.F("Hi_0", _sessionService.GetDisplayName());

        LoadProfilePhoto();
        await RefreshSessionUiAsync();
        LoadSettings();
        UpdateStatus();

        await EvaluatePermissionsAsync();

        if (_statusTimer == null)
        {
            _statusTimer = Dispatcher.CreateTimer();
            _statusTimer.Interval = TimeSpan.FromSeconds(1);
            _statusTimer.Tick += OnStatusTimerTick;
        }
        _statusTimer.Start();
        OnStatusTimerTick(null, EventArgs.Empty);

        _ = CheckStartupPopupAsync();
    }

    protected override void OnDisappearing()
    {
        if (MessageEditor.IsFocused)
            MessageEditor.Unfocus();

        PersistMessageText();
        base.OnDisappearing();
        _isAppInForeground = false;
        SessionState.Changed -= OnSessionStateChanged;
        if (_statusTimer != null)
        {
            _statusTimer.Stop();
            _statusTimer.Tick -= OnStatusTimerTick;
            _statusTimer = null;
        }
    }

    private void LoadProfilePhoto()
    {
        var photoPath = _sessionService.GetProfileImagePath();
        if (!string.IsNullOrEmpty(photoPath) && System.IO.File.Exists(photoPath))
        {
            ProfileAvatarImage.Source = ImageSource.FromFile(photoPath);
            ProfileAvatarImage.IsVisible = true;
            ProfileAvatarEmoji.IsVisible = false;
            ProfileAvatarImage.Clip = new EllipseGeometry
            {
                Center = new Point(22, 22),
                RadiusX = 22,
                RadiusY = 22
            };
        }
        else
        {
            ProfileAvatarImage.IsVisible = false;
            ProfileAvatarEmoji.IsVisible = true;
        }
    }

    private void UpdateSessionIndicator(bool runReady)
    {
        MasterRunButton.IsEnabled = true;
        MasterRunButton.Opacity = 1.0;
        MasterRunButton.Text = runReady ? L.T("Run_Now") : L.T("Login_Required");
    }

    private async Task RefreshSessionUiAsync()
    {
        bool runReady = await SessionRefreshHelper.RefreshAndGetRunReadyAsync(_sessionService);
        UpdateSessionIndicator(runReady);
    }

    private void OnStatusTimerTick(object? sender, EventArgs e)
    {
        bool isRunning = GetIsRunInProgress();
        RunButtonsContainer.IsVisible = !isRunning;
        StopServiceButton.IsVisible = isRunning;

        ApplyMessageEditorMode(isRunning);
#if ANDROID
        DirectSendButton.IsEnabled = !isRunning;
        DirectSendButton.Opacity = isRunning ? 0.6 : 1.0;
        DirectUsernameEntry.IsEnabled = !isRunning;
        DirectUsernameEntry.Opacity = isRunning ? 0.6 : 1.0;
#endif

        UpdateStatus();
        _ = UpdateLiveLogsAsync(isRunning);
    }

    private async Task UpdateLiveLogsAsync(bool isRunning)
    {
        List<string> logs;
#if ANDROID
        logs = TiktokStreakSaver.Platforms.Android.Services.StreakService.GetLogs();
#elif IOS
        logs = Platforms.iOS.Services.IosRunLogStore.GetRecentLines(35);
#else
        logs = new List<string>();
#endif

        var text = string.Join(Environment.NewLine, logs.TakeLast(35));
        LiveLogPanel.IsVisible = isRunning && !string.IsNullOrWhiteSpace(text);
        if (string.Equals(text, _lastLiveLogText, StringComparison.Ordinal))
            return;

        _lastLiveLogText = text;
        LiveLogLabel.Text = text;
        if (!LiveLogPanel.IsVisible)
            return;

        await Task.Delay(50);
        if (LiveLogPanel.IsVisible)
            await LiveLogScrollView.ScrollToAsync(LiveLogLabel, ScrollToPosition.End, false);
    }

    private void PersistMessageText()
    {
        if (_suppressMessagePersist)
            return;

        var text = _messageDraft;
        if (string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(MessageEditor.Text))
            text = MessageEditor.Text;

        _settingsService.SetMessageText(text ?? string.Empty);
    }

    private void SetMessageEditorText(string text)
    {
        _messageDraft = text;

        if (string.Equals(MessageEditor.Text, text, StringComparison.Ordinal))
            return;

        _suppressMessagePersist = true;
        try
        {
            MessageEditor.Text = text;
        }
        finally
        {
            _suppressMessagePersist = false;
        }
    }

    private void ApplyMessageEditorMode(bool isRunning)
    {
        var isRandomized = _settingsService.GetRandomizeNormalMessages();
        CustomMessagePanel.IsVisible = !isRandomized;
        RandomizeModeHint.IsVisible = isRandomized;
        MessageEditor.IsEnabled = !isRunning && !isRandomized;
        MessageEditor.Opacity = isRunning ? 0.6 : 1.0;
    }

    private static string NormalizeVersion(string raw)
        => raw.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? raw.Substring(1) : raw;

    private async Task CheckStartupPopupAsync()
    {
#if ANDROID
        if (_isCheckingForUpdates) return;
        _isCheckingForUpdates = true;
#endif
        try
        {
            if (!_isAppInForeground) return;
            if (Navigation.ModalStack.Any(p => p is AboutPopupPage)) return;

            string currentVersion = NormalizeVersion(AppInfo.Current.VersionString);

#if ANDROID
            bool updateJustInstalled = Preferences.Default.Get("UpdateJustInstalled", false);
            if (updateJustInstalled)
            {
                Preferences.Default.Remove("UpdateJustInstalled");
                Preferences.Default.Set("LastAppVersionSeen", currentVersion);
                _isCheckingForUpdates = false;
                await CheckUpdateOnlyAsync();
                return;
            }
#endif

            string lastAppSeen = NormalizeVersion(Preferences.Default.Get("LastAppVersionSeen", string.Empty));
            if (string.IsNullOrEmpty(lastAppSeen) || lastAppSeen != currentVersion)
            {
                bool isPrerelease = ParsedAppVersion.TryParse(currentVersion, out var parsed) && parsed.IsPrerelease;
                await MainThread.InvokeOnMainThreadAsync(async () =>
                    await Navigation.PushModalAsync(new AboutPopupPage(
                        L.T("Welcome_to_Streak_Saver"), currentVersion, string.Empty, false, null, isPrerelease)));
                return;
            }

#if ANDROID
            _isCheckingForUpdates = false;
            await CheckUpdateOnlyAsync();
#endif
        }
        catch { }
#if ANDROID
        finally { _isCheckingForUpdates = false; }
#endif
    }

#if ANDROID
    private async Task CheckUpdateOnlyAsync()
    {
        if (_isCheckingForUpdates) return;
        _isCheckingForUpdates = true;
        try
        {
            if (!_isAppInForeground) return;
            if (Navigation.ModalStack.Any(p => p is AboutPopupPage)) return;

            string currentVersion = NormalizeVersion(AppInfo.Current.VersionString);
            string lastRemoteSeen = NormalizeVersion(Preferences.Default.Get("LastRemoteVersionSeen", string.Empty));

            var updateCheck = await _updateService.CheckForUpdatesAsync();
            if (updateCheck == null || updateCheck.Status != Services.UpdateStatus.UpdateAvailable) return;

            string remoteVersion = NormalizeVersion(updateCheck.LatestVersion);
            if (remoteVersion == lastRemoteSeen || remoteVersion == currentVersion) return;
            if (Navigation.ModalStack.Any(p => p is AboutPopupPage)) return;

            await MainThread.InvokeOnMainThreadAsync(async () =>
                await Navigation.PushModalAsync(new AboutPopupPage(
                    L.T("Update_Available"),
                    remoteVersion,
                    updateCheck.Changelog,
                    true,
                    updateCheck.ApkDownloadUrl,
                    updateCheck.IsPrerelease,
                    updateCheck.ReleaseUrl)));
        }
        catch { }
        finally { _isCheckingForUpdates = false; }
    }
#endif

    private void LoadSettings()
    {
        if (!_messageSettingsLoaded)
        {
            SetMessageEditorText(_settingsService.GetMessageText());
            _messageSettingsLoaded = true;
        }

        ApplyMessageEditorMode(GetIsRunInProgress());
    }

    private void UpdateStatus()
    {
        var isScheduled = _settingsService.IsAutomationActive();
        var lastRun = _settingsService.GetLastRunTime();
        if (lastRun.HasValue)
        {
            var timeSince = DateTime.Now - lastRun.Value;
            if (timeSince.TotalMinutes < 60) LastRunLabel.Text = L.F("S_0_minutes_ago", (int)timeSince.TotalMinutes);
            else if (timeSince.TotalHours < 24) LastRunLabel.Text = L.F("S_0_hours_ago", (int)timeSince.TotalHours);
            else LastRunLabel.Text = lastRun.Value.ToString("MMM dd, HH:mm");
        }
        else LastRunLabel.Text = L.T("Never");

        if (isScheduled)
        {
#if IOS
            NextRunTitleLabel.Text = L.T("Automation");
            NextRunLabel.Text = L.T("Shortcuts_app");
#else
            var nextLabel = FormatNextRun(_settingsService.GetNextRunTime());
            NextRunLabel.Text = _settingsService.GetLastRunFailed()
                ? L.F("Retry_0", nextLabel)
                : nextLabel;
#endif
        }
#if IOS
        else
        {
            NextRunTitleLabel.Text = L.T("Automation");
            NextRunLabel.Text = L.T("Set_up_in_Profile");
        }
#else
        else NextRunLabel.Text = L.T("Not_scheduled");
#endif

        var history = _settingsService.GetRunHistory();
        var currentEnabledFriends = _settingsService.GetEnabledFriends();
        var enabledIds = currentEnabledFriends.Select(friend => friend.Id).ToHashSet(StringComparer.Ordinal);
        var todayRuns = history
            .Where(result => result.RunTime.Date == DateTime.Today)
            .OrderByDescending(result => result.RunTime)
            .ToList();
        var todayResults = todayRuns
            .SelectMany(result => result.FriendResults)
            .Where(result => enabledIds.Contains(result.FriendId))
            .ToList();

        bool ranToday = todayRuns.Count > 0;

        int sentToday = todayResults
            .Where(result => result.Success)
            .Select(result => result.FriendId)
            .Distinct(StringComparer.Ordinal)
            .Count();
        int successPercent = 0;
        int attemptedToday = todayResults
            .Select(result => result.FriendId)
            .Distinct(StringComparer.Ordinal)
            .Count();
        if (attemptedToday > 0)
        {
            successPercent = (int)((double)sentToday / attemptedToday * 100);
        }

        int remainingToday = Math.Max(0, currentEnabledFriends.Count - sentToday);
        string progressText = $"{sentToday}/{currentEnabledFriends.Count}";
        float progressFraction = currentEnabledFriends.Count > 0 ? (float)sentToday / currentEnabledFriends.Count : 0f;

        OverviewSentLabel.Text = sentToday.ToString();
        OverviewSuccessLabel.Text = ranToday ? $"{successPercent}%" : "--";
        OverviewRemainingLabel.Text = remainingToday.ToString();

        OverviewProgressLabel.Text = progressText;
        _normalProgressDrawable.Progress = progressFraction;
        _normalProgressDrawable.IsDarkTheme = Application.Current?.RequestedTheme == AppTheme.Dark;
        OverviewProgressGraphicsView.Invalidate();

#if ANDROID
        RetryFailedButton.IsVisible = GetRetryableFailedFriendIds(history, currentEnabledFriends).Count > 0;
#else
        RetryFailedButton.IsVisible = false;
#endif
    }

    private static List<string> GetRetryableFailedFriendIds(
        IEnumerable<StreakRunResult> history,
        IEnumerable<FriendConfig> enabledFriends)
    {
        var enabledIds = enabledFriends
            .Select(friend => friend.Id)
            .ToHashSet(StringComparer.Ordinal);
        var latestByFriend = new Dictionary<string, FriendMessageResult>(StringComparer.Ordinal);

        foreach (var result in history
                     .Where(result => result.RunTime.Date == DateTime.Today)
                     .OrderByDescending(result => result.RunTime)
                     .SelectMany(result => result.FriendResults))
        {
            if (!string.IsNullOrWhiteSpace(result.FriendId) && enabledIds.Contains(result.FriendId))
                latestByFriend.TryAdd(result.FriendId, result);
        }

        return latestByFriend
            .Where(pair => !pair.Value.Success)
            .Select(pair => pair.Key)
            .ToList();
    }

    /// <summary>
    /// Human-readable next-run label.
    /// Imminent runs use a relative phrasing ("Now", "In 12 minutes"); future runs are anchored to
    /// the calendar day ("Today at 09:00", "Tomorrow at 09:00", "Wed, May 14 at 09:00") so the
    /// fixed-daily-schedule mode reads naturally even when the next run is up to a day away.
    /// </summary>
    private static string FormatNextRun(DateTime nextRun)
    {
        var now = DateTime.Now;
        var timeUntil = nextRun - now;

        if (timeUntil.TotalSeconds < 30)
            return "Now";
        if (timeUntil.TotalMinutes < 1)
            return L.T("In_1_min");
        if (timeUntil.TotalMinutes < 60)
            return L.F("In_0_min", (int)timeUntil.TotalMinutes);

        var time = nextRun.ToString("HH:mm");
        var nextDate = nextRun.Date;
        var today = now.Date;

        if (nextDate == today)
            return L.F("Today_at_0", time);
        if (nextDate == today.AddDays(1))
            return L.F("Tomorrow_at_0", time);

        return L.F("S_0_at_1", nextRun.ToString("ddd, MMM dd"), time);
    }

    private void OnMessageChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressMessagePersist)
            return;

        _messageDraft = e.NewTextValue ?? string.Empty;
        _settingsService.SetMessageText(_messageDraft);
    }

    private void OnMessageUnfocused(object? sender, FocusEventArgs e)
    {
        _messageDraft = MessageEditor.Text ?? _messageDraft;
        PersistMessageText();
    }

    private void OnMessageCompleted(object? sender, EventArgs e)
    {
        _messageDraft = MessageEditor.Text ?? _messageDraft;
        PersistMessageText();
    }

    private async void OnMasterRunClicked(object? sender, EventArgs e)
    {
        await MasterRunButton.ScaleTo(0.94, 60, Easing.CubicIn);
        await MasterRunButton.ScaleTo(1.0, 100, Easing.CubicOut);

        bool runReady = await SessionRefreshHelper.RefreshAndGetRunReadyAsync(_sessionService);
        UpdateSessionIndicator(runReady);
        if (!runReady)
        {
            await Navigation.PushAsync(new LoginPage());
            return;
        }

        var friends = _settingsService.GetEnabledFriends();
        if (friends.Count == 0)
        {
            await DisplayAlert(L.T("No_Friends"), L.T("Please_add_at_least_one"), L.T("OK"));
            return;
        }

        var confirm = await DisplayAlert(
            L.T("Run_Now"),
            friends.Count == 1 ? L.T("This_will_send_your_streak") : L.F("This_will_send_your_streak_2", friends.Count),
            "Run", L.T("Cancel"));
        if (!confirm) return;

        _messageDraft = MessageEditor.Text ?? _messageDraft;
        PersistMessageText();

#if ANDROID
        bool permissionGranted = await RequestNotificationPermission();
        if (!permissionGranted) return;

        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        bool started = TiktokStreakSaver.Platforms.Android.StreakScheduler.RunNow(context);
        if (started)
        {
            await DisplayAlert(L.T("Started"), L.T("Streak_run_started_Check_the"), L.T("OK"));
            UpdateStatus();
        }
        else
        {
            await DisplayAlert(L.T("Already_Running"), L.T("A_process_is_already_running"), L.T("OK"));
        }
#elif IOS
        await Platforms.iOS.Services.IosNotificationService.RequestPermissionAsync();

        var result = await Platforms.iOS.Services.IosStreakRunner.RunNowAsync(manual: true);
        await ShowIosRunResultAsync(result);
        UpdateStatus();
#else
        await DisplayAlert(L.T("Info"), L.T("This_feature_is_only_available"), L.T("OK"));
#endif
    }

    private async void OnDirectSendClicked(object? sender, EventArgs e)
    {
#if ANDROID
        if (GetIsRunInProgress())
            return;

        if (ReferenceEquals(sender, DirectSendButton))
        {
            await DirectSendButton.ScaleTo(0.94, 60, Easing.CubicIn);
            await DirectSendButton.ScaleTo(1.0, 100, Easing.CubicOut);
        }

        if (!DirectMessagePolicy.TryNormalizeUsername(DirectUsernameEntry.Text, out var normalized, out var error))
        {
            var errorKey = error switch
            {
                DirectUsernameError.Empty => "Invalid_Username_Empty",
                DirectUsernameError.TooShort => "Invalid_Username_Too_Short",
                DirectUsernameError.TooLong => "Invalid_Username_Too_Long",
                _ => "Invalid_Username_Invalid_Chars"
            };
            await DisplayAlert(L.T("Invalid_Username_Title"), L.T(errorKey), L.T("OK"));
            return;
        }

        _directMessageSettings.SetLastDirectUsername(normalized);
        DirectUsernameEntry.Text = normalized;

        bool runReady = await SessionRefreshHelper.RefreshAndGetRunReadyAsync(_sessionService);
        UpdateSessionIndicator(runReady);
        if (!runReady)
        {
            await Navigation.PushAsync(new LoginPage());
            return;
        }

        var confirm = await DisplayAlert(
            L.T("Direct_Send_Confirm_Title"),
            string.Format(L.T("Direct_Send_Confirm_Message"), normalized),
            L.T("Send_Directly"),
            L.T("Cancel"));
        if (!confirm)
            return;

        _messageDraft = MessageEditor.Text ?? _messageDraft;
        PersistMessageText();

        bool permissionGranted = await RequestNotificationPermission();
        if (!permissionGranted)
            return;

        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        bool started = TiktokStreakSaver.Platforms.Android.StreakScheduler.RunDirectUsername(context, normalized);
        if (started)
        {
            await DisplayAlert(
                L.T("Started"),
                string.Format(L.T("Direct_Send_Started"), normalized),
                L.T("OK"));
            UpdateStatus();
        }
        else
        {
            await DisplayAlert(L.T("Already_Running"), L.T("A_process_is_already_running"), L.T("OK"));
        }
#else
        await Task.CompletedTask;
#endif
    }

    private async void OnRetryFailedClicked(object? sender, EventArgs e)
    {
#if ANDROID
        bool runReady = await SessionRefreshHelper.RefreshAndGetRunReadyAsync(_sessionService);
        UpdateSessionIndicator(runReady);
        if (!runReady)
        {
            await Navigation.PushAsync(new LoginPage());
            return;
        }

        var failedIds = GetRetryableFailedFriendIds(
            _settingsService.GetRunHistory(),
            _settingsService.GetEnabledFriends());
        if (failedIds.Count == 0)
        {
            RetryFailedButton.IsVisible = false;
            await DisplayAlert(L.T("Nothing_to_Retry"), L.T("There_are_no_enabled_failed"), L.T("OK"));
            return;
        }

        var confirm = await DisplayAlert(
            L.T("Retry_Failed"),
            failedIds.Count == 1 ? L.T("Retry_1_failed_target_now") : L.F("Retry_0_failed_targets_now", failedIds.Count),
            "Retry",
            L.T("Cancel"));
        if (!confirm)
            return;

        if (!await RequestNotificationPermission())
            return;

        _messageDraft = MessageEditor.Text ?? _messageDraft;
        PersistMessageText();

        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        bool started = TiktokStreakSaver.Platforms.Android.StreakScheduler.RunFailedTargets(context, failedIds);
        if (started)
        {
            await DisplayAlert(L.T("Started"), L.T("Retry_started_for_failed_targets"), L.T("OK"));
            UpdateStatus();
        }
        else
        {
            await DisplayAlert(L.T("Already_Running"), L.T("A_process_is_already_running_2"), L.T("OK"));
        }
#else
        await DisplayAlert(L.T("Unavailable"), L.T("Targeted_retry_is_currently_available"), L.T("OK"));
#endif
    }

    private async void OnStopServiceClicked(object? sender, EventArgs e)
    {
        await StopServiceButton.ScaleTo(0.94, 60, Easing.CubicIn);
        await StopServiceButton.ScaleTo(1.0, 100, Easing.CubicOut);
#if ANDROID
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        TiktokStreakSaver.Platforms.Android.StreakScheduler.StopService(context);
#endif
    }

    private async void OnRefreshing(object? sender, EventArgs e)
    {
        GreetingLabel.Text = L.F("Hi_0", _sessionService.GetDisplayName());
        LoadProfilePhoto();
        await RefreshSessionUiAsync();
        LoadSettings();
        UpdateStatus();
        await EvaluatePermissionsAsync();
#if ANDROID
        await CheckUpdateOnlyAsync();
#endif
        MainRefreshView.IsRefreshing = false;
    }

    private async Task EvaluatePermissionsAsync()
    {
#if IOS
        var authRequired = AppStorageProvider.Current.GetBool(AppConstants.AuthRequiredKey);
        if (authRequired && _sessionService.IsSessionValid())
        {
            PermissionsPanel.IsVisible = true;
            BtnNotification.IsVisible = false;
            BtnExactAlarm.IsVisible = false;
            BtnBatteryOpt.IsVisible = false;
        }
        else
        {
            PermissionsPanel.IsVisible = false;
        }
        await Platforms.iOS.Services.IosNotificationService.RequestPermissionAsync();
#elif ANDROID
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        bool exactAlarmGranted = TiktokStreakSaver.Platforms.Android.StreakScheduler.CanScheduleExactAlarms(context);
        bool batteryOptGranted = TiktokStreakSaver.Platforms.Android.StreakScheduler.IsIgnoringBatteryOptimizations(context);
        bool notificationGranted = true;
        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.Tiramisu)
        {
            var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
            notificationGranted = (status == PermissionStatus.Granted);
        }
        BtnExactAlarm.IsVisible = !exactAlarmGranted;
        BtnBatteryOpt.IsVisible = !batteryOptGranted;
        BtnNotification.IsVisible = !notificationGranted;
        PermissionsPanel.IsVisible = !exactAlarmGranted || !batteryOptGranted || !notificationGranted;
#else
        await Task.CompletedTask;
        PermissionsPanel.IsVisible = false;
#endif
    }

    private void OnRequestExactAlarmClicked(object? sender, EventArgs e)
    {
#if ANDROID
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        TiktokStreakSaver.Platforms.Android.StreakScheduler.RequestExactAlarmPermission(context);
#endif
    }

    private void OnRequestBatteryOptimizationClicked(object? sender, EventArgs e)
    {
#if ANDROID
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        TiktokStreakSaver.Platforms.Android.StreakScheduler.RequestBatteryOptimizationExemption(context);
#endif
    }

    private async void OnRequestNotificationClicked(object? sender, EventArgs e)
    {
        await RequestNotificationPermission();
        await EvaluatePermissionsAsync();
    }

    private async Task<bool> RequestNotificationPermission()
    {
#if ANDROID
        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.Tiramisu)
        {
            var status = await Permissions.RequestAsync<Permissions.PostNotifications>();
            if (status != PermissionStatus.Granted)
            {
                await DisplayAlert(L.T("Permission_Required"), L.T("Notification_permission_is_required_to"), L.T("OK"));
                return false;
            }
        }
#else
        await Task.CompletedTask;
#endif
        return true;
    }

#if IOS
    private async Task ShowIosRunResultAsync(Platforms.iOS.Services.IosRunResult result)
    {
        var (title, message) = result.Status switch
        {
            Platforms.iOS.Services.IosRunStatus.Completed =>
                (L.T("Done"), result.Message ?? L.T("Streak_run_finished")),
            Platforms.iOS.Services.IosRunStatus.AlreadyRunning =>
                (L.T("Already_Running"), result.Message ?? L.T("A_streak_run_is_already")),
            Platforms.iOS.Services.IosRunStatus.NoCookies =>
                (L.T("Login_Required"), result.Message ?? L.T("Sign_in_to_TikTok_again")),
            Platforms.iOS.Services.IosRunStatus.Offline =>
                (L.T("Offline"), result.Message ?? L.T("No_network_connection")),
            Platforms.iOS.Services.IosRunStatus.NoFriendsDue =>
                (L.T("No_Friends_Due"), result.Message ?? L.T("No_friends_need_a_message")),
            Platforms.iOS.Services.IosRunStatus.TimedOut =>
                (L.T("Timed_Out"), result.Message ?? L.T("The_streak_run_timed_out")),
            Platforms.iOS.Services.IosRunStatus.EngineMissing =>
                (L.T("Unavailable"), result.Message ?? "Native streak engine is missing."),
            _ =>
                (L.T("Run_Failed"), result.Message ?? L.T("Streak_run_failed"))
        };

        if ((result.Status is Platforms.iOS.Services.IosRunStatus.Failed
                or Platforms.iOS.Services.IosRunStatus.TimedOut)
            && !string.IsNullOrWhiteSpace(result.Details))
        {
            message = FormatIosRunAlertMessage(message, result.Details);
        }

        if (result.Status == Platforms.iOS.Services.IosRunStatus.NoCookies)
        {
            bool signIn = await DisplayAlert(title, message, L.T("Sign_In"), L.T("OK"));
            if (signIn)
                await Navigation.PushAsync(new LoginPage());
            return;
        }

        await DisplayAlert(title, message, L.T("OK"));
    }

    private static string FormatIosRunAlertMessage(string primary, string details)
    {
        const int maxLength = 500;
        var combined = $"{primary}{Environment.NewLine}{Environment.NewLine}{details}";
        if (combined.Length <= maxLength)
            return combined;

        return combined[..(maxLength - 35)] + "… (see History → Export Logs)";
    }
#endif
}
