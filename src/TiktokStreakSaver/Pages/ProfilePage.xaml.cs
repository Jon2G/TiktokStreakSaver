using Microsoft.Maui.Controls.Shapes;
using TiktokStreakSaver.Services;
#if ANDROID
using TiktokStreakSaver.Platforms.Android.Services;
#endif

namespace TiktokStreakSaver.Pages;

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public partial class ProfilePage : ContentPage
{
    private readonly SessionService _sessionService;
    private readonly SettingsService _settingsService;
    private bool _suppressIntervalChanged = false;
    private bool _suppressRandomizeToggle = false;
    private bool _suppressChatPriorityChanged = false;
    private bool _suppressScheduleUi = false;
#if ANDROID
    private readonly UpdateService _updateService;
    private bool _isCheckingUpdates = false;
    private CancellationTokenSource? _accountProfileCts;
    private bool _profileVisible;
#endif

    public ProfilePage()
    {
        InitializeComponent();
        _sessionService = new SessionService();
        _settingsService = new SettingsService();
#if ANDROID
        _updateService = new UpdateService();
        LocalNamePanel.IsVisible = false;
        TikTokAccountPanel.IsVisible = true;
        ProfilePhotoBorder.GestureRecognizers.Clear();
#endif
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await UpdateLoginButtonStateAsync();
#if ANDROID
            if (_profileVisible) _ = RefreshTikTokAccountAsync();
#endif
        });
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
#if ANDROID
        _profileVisible = true;
        _ = RefreshTikTokAccountAsync();
#endif
        SessionState.Changed -= OnSessionStateChanged;
        SessionState.Changed += OnSessionStateChanged;

        this.Opacity = 0;
        this.TranslationY = 12;
        await Task.WhenAll(
            this.FadeTo(1, 280, Easing.SinInOut),
            this.TranslateTo(0, 0, 280, Easing.SinInOut));

#if ANDROID
        if (!_profileVisible) return;
#else
        LoadProfilePhoto();
        DisplayNameEntry.Text = _sessionService.GetDisplayName();
#endif

        SkipUnreachableSwitch.IsToggled = _settingsService.GetSkipUnreachableUsers();
#if ANDROID
        AutoRestoreRow.IsVisible = true;
        AutoRestoreSwitch.Toggled -= OnAutoRestoreToggled;
        AutoRestoreSwitch.IsToggled = _settingsService.GetAutoRestore();
        AutoRestoreSwitch.Toggled += OnAutoRestoreToggled;
#endif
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

        _suppressIntervalChanged = true;
        try
        {
            var hours = _settingsService.GetIntervalHours();
            IntervalHoursStepper.Value = hours;
            UpdateIntervalLabels();
        }
        finally
        {
            _suppressIntervalChanged = false;
        }

        VersionLabel.Text = $"v{AppInfo.Current.VersionString}";

#if IOS
        IosShortcutsSettingsPanel.IsVisible = true;
        AndroidSchedulingPanel.IsVisible = false;
        CheckUpdatesButton.IsVisible = false;
        AltStoreUpdatesLabel.IsVisible = true;
#else
        IosShortcutsSettingsPanel.IsVisible = false;
        AndroidSchedulingPanel.IsVisible = true;
#endif

        await UpdateLoginButtonStateAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        SessionState.Changed -= OnSessionStateChanged;
#if ANDROID
        _profileVisible = false;
        _accountProfileCts?.Cancel();
        _accountProfileCts = null;
#endif
    }

#if ANDROID
    private void ShowEmptyTikTokAccount(string status, bool retry = false)
    {
        ProfilePhoto.Source = null;
        ProfilePhoto.IsVisible = false;
        ProfileEmoji.IsVisible = true;
        AccountNameLabel.Text = "";
        AccountUsernameLabel.Text = "";
        AccountProfileStatus.Text = status;
        AccountProfileStatus.IsVisible = true;
        AccountRefreshButton.IsVisible = retry;
    }

    private async Task RefreshTikTokAccountAsync(bool refresh = false)
    {
        _accountProfileCts?.Cancel();
        var current = new CancellationTokenSource();
        _accountProfileCts = current;
        try
        {
            if (!AndroidTikTokAccount.HasSession)
            {
                ShowEmptyTikTokAccount("Sign in to load your profile.");
                return;
            }

            ShowEmptyTikTokAccount("Loading TikTok profile...");
            var account = await AndroidTikTokAccount.LoadAsync(current.Token, refresh);
            if (current.IsCancellationRequested || _accountProfileCts != current) return;
            if (account == null)
            {
                ShowEmptyTikTokAccount("Could not load your TikTok profile.", retry: true);
                return;
            }

            AccountNameLabel.Text = account.DisplayName;
            AccountUsernameLabel.Text = "@" + account.Username;
            AccountProfileStatus.IsVisible = account.Photo == null;
            AccountProfileStatus.Text = account.Photo == null ? "Profile photo unavailable." : "";
            AccountRefreshButton.IsVisible = account.Photo == null;
            if (account.Photo is { } photo)
            {
                ProfilePhoto.Source = ImageSource.FromStream(() => new MemoryStream(photo, writable: false));
                ProfilePhoto.Clip = new EllipseGeometry { Center = new Point(28, 28), RadiusX = 28, RadiusY = 28 };
                ProfilePhoto.IsVisible = true;
                ProfileEmoji.IsVisible = false;
            }
        }
        catch (Exception)
        {
            if (!current.IsCancellationRequested && _accountProfileCts == current)
                ShowEmptyTikTokAccount("Could not load your TikTok profile.", retry: true);
        }
        finally
        {
            if (_accountProfileCts == current) _accountProfileCts = null;
            current.Dispose();
        }
    }
#endif

    private void OnAccountRefreshClicked(object? sender, EventArgs e)
    {
#if ANDROID
        _ = RefreshTikTokAccountAsync(refresh: true);
#endif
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
                Title = "Please pick a photo"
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
            await DisplayAlert("Photo", $"Could not pick photo: {ex.Message}", "OK");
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
            LoginButton.Text = "Session OK";
            LoginButton.BackgroundColor = GetThemeColor("Success", "#22946E");
            LoginButton.IsEnabled = false;
            SessionDot.BackgroundColor = GetThemeColor("Success", "#22946E");
            SessionStatusLabel.Text = "Session active";
            var lastCheck = _sessionService.GetLastCheckTime();
            SessionLastCheckLabel.Text = lastCheck.HasValue ? $"Verified {lastCheck.Value:MMM dd, HH:mm}" : "";
        }
        else
        {
            LoginButton.Text = "Login to TikTok";
            LoginButton.BackgroundColor = GetThemeColor("Primary", "#FE2C55");
            LoginButton.IsEnabled = true;
            SessionDot.BackgroundColor = GetThemeColor("Error", "#9C2121");
            SessionStatusLabel.Text = "Not logged in";
            SessionLastCheckLabel.Text = "Tap below to login";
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

    private void OnIntervalHoursChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_suppressIntervalChanged) return;
        var hours = (int)Math.Round(e.NewValue);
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
        IntervalSummaryLabel.Text = hours == 1
            ? "Every hour between automatic runs."
            : $"Every {hours} hours between automatic runs.";
    }

#if ANDROID
    private async void OnAutoRestoreToggled(object? sender, ToggledEventArgs e)
    {
        if (e.Value && !await DisplayAlert("Use TikTok restores?",
            "Run Now and scheduled runs can spend your limited TikTok restores on enabled friends, even after today's message was sent. This uses your signed-in session with TikTok’s mobile service.",
            "Enable", "Cancel"))
        {
            AutoRestoreSwitch.IsToggled = false;
            return;
        }
        _settingsService.SetAutoRestore(e.Value);
    }
#endif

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
        await Navigation.PushModalAsync(new AboutPopupPage(
            "About Streak Saver", currentVersion, string.Empty, false));
    }

#if ANDROID
    private async void OnCheckUpdatesClicked(object? sender, EventArgs e)
    {
        if (_isCheckingUpdates) return;
        _isCheckingUpdates = true;
        var originalText = CheckUpdatesButton.Text;
        try
        {
            CheckUpdatesButton.IsEnabled = false;
            CheckUpdatesButton.Text = "Checking…";

            var info = await _updateService.CheckForUpdatesAsync();
            if (info == null)
            {
                await DisplayAlert("Update Check", "Could not reach the update server. Please try again later.", "OK");
                return;
            }

            string currentVersion = AppInfo.Current.VersionString;
            string remoteVersion = info.LatestVersion.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? info.LatestVersion.Substring(1)
                : info.LatestVersion;

            if (info.HasUpdate)
            {
                await Navigation.PushModalAsync(new AboutPopupPage(
                    "Update Available!", remoteVersion, info.Changelog, true, info.ApkDownloadUrl));
            }
            else
            {
                await DisplayAlert("Up to Date", $"You are already on the latest version (v{currentVersion}).", "OK");
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Update Check", $"Update check failed: {ex.Message}", "OK");
        }
        finally
        {
            CheckUpdatesButton.Text = originalText;
            CheckUpdatesButton.IsEnabled = true;
            _isCheckingUpdates = false;
        }
    }
#else
    private void OnCheckUpdatesClicked(object? sender, EventArgs e) { }
#endif

    private async void OnPrivacyPolicyClicked(object? sender, EventArgs e)
    {
        await Navigation.PushAsync(new PrivacyPage());
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        bool confirm = await DisplayAlert("Logout", "This will clear your TikTok session. You'll need to login again before running automations.", "Logout", "Cancel");
        if (confirm)
        {
            _sessionService.ClearSession();
#if ANDROID
            _accountProfileCts?.Cancel();
            _accountProfileCts = null;
            ShowEmptyTikTokAccount("Sign in to load your profile.");
            AutoRestoreSwitch.IsToggled = false;
#endif
            UpdateLoginButtonState(false);
        }
    }
}
