using TiktokStreakSaver.Localization;
using Microsoft.Maui.Controls.Shapes;
using TiktokStreakSaver.Models;
using TiktokStreakSaver.Services;

namespace TiktokStreakSaver.Pages;

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public partial class FriendsPage : ContentPage
{
    private readonly SettingsService _settingsService;
    private readonly SessionService _sessionService;
    private bool _lastIsRunning = false;
    private IDispatcherTimer? _statusTimer;
    private bool _isGroupMode = false;
    private string? _editingFriendId;

    public FriendsPage()
    {
        InitializeComponent();
        _settingsService = new SettingsService();
        _sessionService = new SessionService();
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () => await RefreshLoginBannerAsync());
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
        LoadLists();
        await RefreshLoginBannerAsync();

        if (_statusTimer == null)
        {
            _statusTimer = Dispatcher.CreateTimer();
            _statusTimer.Interval = TimeSpan.FromSeconds(1);
            _statusTimer.Tick += OnStatusTimerTick;
        }
        _statusTimer.Start();
        OnStatusTimerTick(null, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        SessionState.Changed -= OnSessionStateChanged;
        if (_statusTimer != null)
        {
            _statusTimer.Stop();
            _statusTimer.Tick -= OnStatusTimerTick;
            _statusTimer = null;
        }
    }

    private void OnStatusTimerTick(object? sender, EventArgs e)
    {
        bool isRunning = false;
#if ANDROID
        isRunning = TiktokStreakSaver.Platforms.Android.Services.StreakService.IsRunning;
#endif
        if (_lastIsRunning != isRunning)
        {
            _lastIsRunning = isRunning;
            LoadLists();

            SearchAndBulkRow.IsEnabled = !isRunning;
            SearchAndBulkRow.Opacity = isRunning ? 0.6 : 1.0;
            ActionButtonsGrid.IsEnabled = !isRunning;
            ActionButtonsGrid.Opacity = isRunning ? 0.6 : 1.0;

            GroupBulkRow.IsEnabled = !isRunning;
            GroupBulkRow.Opacity = isRunning ? 0.6 : 1.0;
            GroupActionButtonsGrid.IsEnabled = !isRunning;
            GroupActionButtonsGrid.Opacity = isRunning ? 0.6 : 1.0;

            if (AddFriendPanel.IsVisible && isRunning) AddFriendPanel.IsVisible = false;
            if (AddGroupPanel.IsVisible && isRunning) AddGroupPanel.IsVisible = false;
        }
    }

    private void OnRefreshing(object? sender, EventArgs e)
    {
        LoadLists();
        MainRefreshView.IsRefreshing = false;
    }

    private void LoadLists()
    {
        var allItems = _settingsService.GetFriendsList();
        var friendsAll = allItems.Where(f => !f.IsGroup).ToList();
        var groupsAll = allItems.Where(f => f.IsGroup).ToList();

        // ── Friends ──
        SearchAndBulkRow.IsVisible = friendsAll.Count > 0;
        var friendSearch = SearchFriendEntry.Text?.Trim() ?? string.Empty;
        var friendsToShow = string.IsNullOrEmpty(friendSearch)
            ? friendsAll
            : friendsAll.Where(f =>
                (f.Username != null && f.Username.Contains(friendSearch, StringComparison.OrdinalIgnoreCase)) ||
                (f.DisplayName != null && f.DisplayName.Contains(friendSearch, StringComparison.OrdinalIgnoreCase))
            ).ToList();

        var friendItemsToRemove = FriendsListContainer.Children.Where(c => c != NoFriendsLabel).ToList();
        foreach (var item in friendItemsToRemove) FriendsListContainer.Children.Remove(item);

        if (friendsAll.Count == 0)
        {
            NoFriendsLabel.Text = L.T("No_friends_added_Tap_Add");
            NoFriendsLabel.IsVisible = true;
        }
        else if (friendsToShow.Count == 0 && !string.IsNullOrEmpty(friendSearch))
        {
            NoFriendsLabel.Text = L.F("No_friends_found_matching_0", friendSearch);
            NoFriendsLabel.IsVisible = true;
        }
        else
        {
            NoFriendsLabel.IsVisible = false;
        }
        foreach (var friend in friendsToShow) FriendsListContainer.Children.Add(CreateEntryView(friend));

        // ── Groups ──
        GroupBulkRow.IsVisible = groupsAll.Count > 0;
        var groupSearch = SearchGroupEntry.Text?.Trim() ?? string.Empty;
        var groupsToShow = string.IsNullOrEmpty(groupSearch)
            ? groupsAll
            : groupsAll.Where(g =>
                (g.DisplayName != null && g.DisplayName.Contains(groupSearch, StringComparison.OrdinalIgnoreCase))
            ).ToList();

        var groupItemsToRemove = GroupsListContainer.Children.Where(c => c != NoGroupsLabel).ToList();
        foreach (var item in groupItemsToRemove) GroupsListContainer.Children.Remove(item);

        if (groupsAll.Count == 0)
        {
            NoGroupsLabel.Text = L.T("No_groups_added_Tap_Add");
            NoGroupsLabel.IsVisible = true;
        }
        else if (groupsToShow.Count == 0 && !string.IsNullOrEmpty(groupSearch))
        {
            NoGroupsLabel.Text = L.F("No_groups_found_matching_0", groupSearch);
            NoGroupsLabel.IsVisible = true;
        }
        else
        {
            NoGroupsLabel.IsVisible = false;
        }
        foreach (var group in groupsToShow) GroupsListContainer.Children.Add(CreateEntryView(group));

        UpdateStatsCard(allItems);
        UpdateUpdateFlamesButtonState(allItems);
    }

    private void UpdateUpdateFlamesButtonState(List<FriendConfig>? allItems = null)
    {
        var items = allItems ?? _settingsService.GetFriendsList();
        bool hasEnabledDirectFriends = items.Any(f => !f.IsGroup && f.IsEnabled);
        bool canUpdate = !_lastIsRunning && hasEnabledDirectFriends;
        UpdateFlamesButton.IsEnabled = canUpdate;
        UpdateFlamesButton.Opacity = canUpdate ? 1.0 : 0.6;
    }

    private void UpdateStatsCard(List<FriendConfig> allItems)
    {
        FriendsStatsCard.IsVisible = allItems.Count > 0;
        TotalFriendsLabel.Text = allItems.Count.ToString();
        EnabledFriendsLabel.Text = allItems.Count(f => f.IsEnabled).ToString();
        var today = DateTime.Now.Date;
        SentTodayLabel.Text = allItems.Count(f => f.LastMessageSent.HasValue && f.LastMessageSent.Value.Date == today).ToString();
    }

    private async void OnUpdateFlamesClicked(object? sender, EventArgs e)
    {
#if ANDROID
        if (_lastIsRunning || TiktokStreakSaver.Platforms.Android.Services.StreakService.IsRunning)
        {
            await DisplayAlert(L.T("Already_Running"), L.T("A_process_is_already_running_2"), L.T("OK"));
            return;
        }

        bool runReady = await SessionRefreshHelper.RefreshAndGetRunReadyAsync(_sessionService);
        LoginRequiredBanner.IsVisible = !runReady;
        if (!runReady)
        {
            await Navigation.PushAsync(new LoginPage());
            return;
        }

        if (!_settingsService.GetEnabledFriends().Any(f => !f.IsGroup))
        {
            await DisplayAlert(L.T("No_Friends"), L.T("Please_add_at_least_one"), L.T("OK"));
            return;
        }

        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.Tiramisu)
        {
            var status = await Permissions.RequestAsync<Permissions.PostNotifications>();
            if (status != PermissionStatus.Granted)
            {
                await DisplayAlert(L.T("Permission_Required"), L.T("Notification_permission_is_required_to"), L.T("OK"));
                return;
            }
        }

        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        var started = TiktokStreakSaver.Platforms.Android.StreakScheduler.RunSync(context);
        await DisplayAlert(
            started ? L.T("Started") : L.T("Already_Running"),
            started ? L.T("Updating_flames_body") : L.T("A_process_is_already_running_2"),
            L.T("OK"));
#else
        await DisplayAlert(L.T("Unavailable"), L.T("This_feature_is_only_available"), L.T("OK"));
#endif
    }

    private View CreateEntryView(FriendConfig friend)
    {
        var border = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Stroke = Colors.Transparent,
            Padding = new Thickness(14, 12),
            Opacity = 0,
            TranslationY = 10
        };
        border.SetAppThemeColor(Border.BackgroundColorProperty,
            GetThemeColor("Gray100", "#F3F4F6"),
            GetThemeColor("Gray900", "#111827"));
        _ = border.FadeTo(1, 300, Easing.CubicOut);
        _ = border.TranslateTo(0, 0, 300, Easing.CubicOut);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto }
            },
            ColumnSpacing = 16
        };
        var actions = new HorizontalStackLayout { Spacing = 4 };
        Grid.SetRow(actions, 1);
        Grid.SetColumnSpan(actions, 2);

        var infoStack = new VerticalStackLayout { Spacing = 3 };
        var displayName = string.IsNullOrEmpty(friend.DisplayName) ? friend.Username : friend.DisplayName;
        infoStack.Children.Add(new Label { Text = displayName, FontSize = 15, FontFamily = "InterSemiBold" });
        if (!friend.IsGroup && friend.Flame != null)
            infoStack.Children.Add(TiktokStreakSaver.Views.FlameView.Create(friend.Flame));
        var subtitleText = friend.IsGroup ? "Group" : $"@{friend.Username}";
        infoStack.Children.Add(new Label { Text = subtitleText, FontSize = 13, TextColor = GetThemeColor("Gray400", "#8B8F96") });

        var healthColor = friend.ConsecutiveFailures switch
        {
            >= 3 => GetThemeColor(L.T("Error"), "#9C2121"),
            > 0 => GetThemeColor("Warning", "#A87A2A"),
            _ when friend.LastMessageSent.HasValue => GetThemeColor("Success", "#22946E"),
            _ => GetThemeColor("Gray400", "#8B8F96")
        };
        var healthText = friend.ConsecutiveFailures > 0
            ? (friend.ConsecutiveFailures == 1 ? L.T("S_1_consecutive_failure") : L.F("S_0_consecutive_failures", friend.ConsecutiveFailures)) +
              (friend.LastMessageSent.HasValue ? L.F("Last_success_0_MMM_dd", friend.LastMessageSent.Value) : string.Empty)
            : friend.LastMessageSent.HasValue
                ? L.F("Last_sent_0_MMM_dd", friend.LastMessageSent.Value)
                : L.T("Never_sent");
        // Grid with a Star column so the text wraps; a horizontal stack lets it run under the switch.
        var healthRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star }
            },
            ColumnSpacing = 6
        };
        healthRow.Children.Add(new Ellipse
        {
            WidthRequest = 8,
            HeightRequest = 8,
            Fill = new SolidColorBrush(healthColor),
            VerticalOptions = LayoutOptions.Center
        });
        var healthLabel = new Label
        {
            Text = healthText,
            FontSize = 12,
            TextColor = GetThemeColor("Gray400", "#8B8F96"),
            VerticalOptions = LayoutOptions.Center
        };
        Grid.SetColumn(healthLabel, 1);
        healthRow.Children.Add(healthLabel);
        SemanticProperties.SetDescription(healthRow, healthText);
        infoStack.Children.Add(healthRow);

        var insights = new List<string>();
        var days = StreakInsights.CurrentStreakDays(friend.LastMessageSent, friend.StreakDays, DateTime.Now);
        if (days > 0) insights.Add(days == 1 ? L.T("Day_sending") : L.F("Days_sending_0", days));
        if (!friend.IsGroup && friend.FriendRepliedSinceLast.HasValue)
            insights.Add(friend.FriendRepliedSinceLast.Value ? L.T("Replied") : L.T("No_reply_yet"));
        if (insights.Count > 0)
            infoStack.Children.Add(new Label { Text = string.Join(" · ", insights), FontSize = 12, TextColor = GetThemeColor("Gray400", "#8B8F96") });

        // A Grid (not a horizontal stack) so long lines wrap instead of running under the switch.
        var identity = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star }
            },
            ColumnSpacing = 12
        };
        identity.Children.Add(TiktokStreakSaver.Views.AvatarView.Create(friend.Id, displayName, 44, isGroup: friend.IsGroup));
        Grid.SetColumn(infoStack, 1);
        identity.Children.Add(infoStack);
        grid.Children.Add(identity);
        grid.Children.Add(actions);

        if (!friend.IsGroup)
        {
            var openButton = new Button { Text = L.T("Open_chat"), BackgroundColor = Colors.Transparent, FontSize = 12, Padding = new Thickness(0, 8, 16, 8), HeightRequest = 44 };
            openButton.TextColor = GetThemeColor("Primary", "#FE2C55");
            openButton.Clicked += async (s, e) => await Launcher.Default.OpenAsync(StreakInsights.ProfileUrl(friend.Username));
            actions.Children.Add(openButton);
        }

        var editButton = new Button { Text = L.T("Edit"), BackgroundColor = Colors.Transparent, FontSize = 12, Padding = new Thickness(8), HeightRequest = 44, VerticalOptions = LayoutOptions.Center, IsEnabled = !_lastIsRunning, Opacity = _lastIsRunning ? 0.6 : 1.0 };
        editButton.SetAppThemeColor(Button.TextColorProperty, GetThemeColor("Gray400"), GetThemeColor("Gray400"));
        editButton.Clicked += async (s, e) =>
        {
            if (!friend.IsGroup)
            {
                _editingFriendId = friend.Id;
                NewFriendUsernameEntry.Text = friend.Username;
                NewFriendDisplayNameEntry.Text = friend.DisplayName;
                ClearFriendError();
                AddFriendPanel.IsVisible = true;
                NewFriendUsernameEntry.Focus();
                return;
            }

            var newName = await DisplayPromptAsync(L.T("Edit_Group"), L.T("Enter_the_group_name_must"), initialValue: friend.DisplayName);
            if (newName == null)
                return;

            var existing = _settingsService.GetFriendsList().Select(ToIdentity);
            if (!FriendValidationPolicy.ValidateGroupName(newName, existing, friend.Id, out var normalizedGroup, out var groupError))
            {
                await DisplayAlert(L.T("Error"), L.T(FriendValidationPolicy.ToResourceKey(groupError, isGroup: true)), L.T("OK"));
                return;
            }

            friend.DisplayName = normalizedGroup;
            _settingsService.UpdateFriend(friend);
            LoadLists();
        };
        actions.Children.Add(editButton);

        var deleteButton = new Button { Text = L.T("Delete"), BackgroundColor = Colors.Transparent, FontSize = 12, Padding = new Thickness(8), HeightRequest = 44, VerticalOptions = LayoutOptions.Center, IsEnabled = !_lastIsRunning, Opacity = _lastIsRunning ? 0.6 : 1.0 };
        deleteButton.TextColor = GetThemeColor("DeleteColor", "#EE1D52");
        deleteButton.Clicked += async (s, e) =>
        {
            var noun = friend.IsGroup ? "group" : "friend";
            var confirm = await DisplayAlert(L.T(L.T("Remove")), L.F("Remove_0_from_the_list", displayName), L.T("Remove"), L.T("Cancel"));
            if (confirm) { _settingsService.RemoveFriend(friend.Id); LoadLists(); }
        };
        actions.Children.Add(deleteButton);

        var toggleSwitch = new Switch { IsToggled = friend.IsEnabled, VerticalOptions = LayoutOptions.Center, IsEnabled = !_lastIsRunning, Opacity = _lastIsRunning ? 0.6 : 1.0 };
        toggleSwitch.SetAppThemeColor(Switch.ThumbColorProperty, GetThemeColor("White"), GetThemeColor("White"));
        toggleSwitch.SetAppThemeColor(Switch.OnColorProperty, GetThemeColor("Primary", "#FE2C55"), GetThemeColor("Primary", "#FE2C55"));
        toggleSwitch.Toggled += (s, e) =>
        {
            friend.IsEnabled = e.Value;
            _settingsService.UpdateFriend(friend);
            if (!friend.IsGroup) UpdateUpdateFlamesButtonState();
        };
        Grid.SetColumn(toggleSwitch, 1); grid.Children.Add(toggleSwitch);

        border.Content = grid;
        return border;
    }

    // ─── Mode switching ──────────────────────────────────────────────────────

    private void OnFriendsModeTapped(object? sender, TappedEventArgs e)
    {
        if (!_isGroupMode) return;
        _isGroupMode = false;

        FriendsModeTabBorder.BackgroundColor = GetThemeColor("Primary", "#FE2C55");
        FriendsModeTabLabel.TextColor = GetThemeColor("White", "#FFFFFF");
        GroupsModeTabBorder.BackgroundColor = Colors.Transparent;
        GroupsModeTabLabel.TextColor = GetThemeColor("Gray600", "#5F636A");

        FriendsModeContainer.IsVisible = true;
        GroupsModeContainer.IsVisible = false;
    }

    private void OnGroupsModeTapped(object? sender, TappedEventArgs e)
    {
        if (_isGroupMode) return;
        _isGroupMode = true;

        GroupsModeTabBorder.BackgroundColor = GetThemeColor("Primary", "#FE2C55");
        GroupsModeTabLabel.TextColor = GetThemeColor("White", "#FFFFFF");
        FriendsModeTabBorder.BackgroundColor = Colors.Transparent;
        FriendsModeTabLabel.TextColor = GetThemeColor("Gray600", "#5F636A");

        FriendsModeContainer.IsVisible = false;
        GroupsModeContainer.IsVisible = true;
    }

    // ─── Friends actions ─────────────────────────────────────────────────────

    private void OnSearchFriendTextChanged(object? sender, TextChangedEventArgs e) => LoadLists();

    private static SavedChatIdentity ToIdentity(FriendConfig f) =>
        new(f.Id, f.Username ?? string.Empty, f.DisplayName ?? string.Empty, f.IsGroup);

    private void ShowFriendError(string message)
    {
        NewFriendErrorLabel.Text = message;
        NewFriendErrorLabel.IsVisible = true;
    }

    private void ClearFriendError()
    {
        NewFriendErrorLabel.Text = string.Empty;
        NewFriendErrorLabel.IsVisible = false;
    }

    private void ShowGroupError(string message)
    {
        NewGroupErrorLabel.Text = message;
        NewGroupErrorLabel.IsVisible = true;
    }

    private void ClearGroupError()
    {
        NewGroupErrorLabel.Text = string.Empty;
        NewGroupErrorLabel.IsVisible = false;
    }

    private void OnNewFriendInputChanged(object? sender, TextChangedEventArgs e) => ClearFriendError();

    private void OnNewGroupInputChanged(object? sender, TextChangedEventArgs e) => ClearGroupError();

    private void OnAddFriendClicked(object? sender, EventArgs e)
    {
        _editingFriendId = null;
        AddFriendPanel.IsVisible = true;
        NewFriendUsernameEntry.Text = string.Empty;
        NewFriendDisplayNameEntry.Text = string.Empty;
        ClearFriendError();
        NewFriendUsernameEntry.Focus();
    }

    private void OnCancelAddFriend(object? sender, EventArgs e)
    {
        _editingFriendId = null;
        ClearFriendError();
        AddFriendPanel.IsVisible = false;
    }

    private async void OnSaveFriend(object? sender, EventArgs e)
    {
        ClearFriendError();
        var displayName = NewFriendDisplayNameEntry.Text?.Trim() ?? string.Empty;
        var existingList = _settingsService.GetFriendsList();
        var existing = existingList.Select(ToIdentity).ToList();

        if (!FriendValidationPolicy.ValidateFriendUsername(
                NewFriendUsernameEntry.Text, existing, _editingFriendId, out var username, out var validationError))
        {
            ShowFriendError(L.T(FriendValidationPolicy.ToResourceKey(validationError)));
            return;
        }

        // Normalize the input box immediately so the user sees the canonical handle.
        NewFriendUsernameEntry.Text = username;

        SaveFriendButton.IsEnabled = false;
        var originalSaveText = SaveFriendButton.Text;
        SaveFriendButton.Text = L.T("Checking_username");
        FriendProfileStatus profileStatus;
        try
        {
            profileStatus = await FriendUsernameResolver.CheckAsync(username);
        }
        finally
        {
            SaveFriendButton.Text = originalSaveText;
            SaveFriendButton.IsEnabled = true;
        }

        if (profileStatus == FriendProfileStatus.NotFound)
        {
            ShowFriendError(L.F("Username_not_found_on_tiktok", username));
            return;
        }

        if (profileStatus == FriendProfileStatus.Private)
        {
            var saveAnyway = await DisplayAlert(
                L.T("Private_account_warning_title"),
                L.F("Private_account_warning_body", username),
                L.T("Save_anyway"),
                L.T("Cancel"));
            if (!saveAnyway)
                return;
        }

        if (_editingFriendId != null)
        {
            var target = existingList.FirstOrDefault(f => f.Id == _editingFriendId && !f.IsGroup);
            if (target != null)
            {
                if (!DirectMessagePolicy.IsSameTarget(target.Username, username))
                {
                    target.Flame = null;
                    target.FriendRepliedSinceLast = null;
                    AvatarStore.Delete(target.Id);
                }
                target.Username = username;
                target.DisplayName = displayName;
                _settingsService.UpdateFriend(target);
            }
            _editingFriendId = null;
        }
        else
        {
            var friend = new FriendConfig { Username = username, DisplayName = displayName, IsEnabled = true, IsGroup = false };
            if (!_settingsService.TryAddFriend(friend, out var error))
            {
                ShowFriendError(error ?? L.T("Friend_could_not_be_saved"));
                return;
            }
        }

        AddFriendPanel.IsVisible = false;
        LoadLists();
    }

    private void OnEnableAllClicked(object? sender, EventArgs e) => SetEnabledForAll(group: false, enabled: true);
    private void OnDisableAllClicked(object? sender, EventArgs e) => SetEnabledForAll(group: false, enabled: false);

    private void SetEnabledForAll(bool group, bool enabled)
    {
        var all = _settingsService.GetFriendsList();
        var subset = all.Where(f => f.IsGroup == group).ToList();
        if (subset.Count == 0) return;
        foreach (var f in subset) f.IsEnabled = enabled;
        _settingsService.SaveFriendsList(all);
        LoadLists();
    }

    private async void OnDeleteAllFriendsClicked(object? sender, EventArgs e)
    {
        var all = _settingsService.GetFriendsList();
        var groupsOnly = all.Where(f => f.IsGroup).ToList();
        if (all.Count == groupsOnly.Count) return;
        bool confirm = await DisplayAlert(L.T("Clear_Friends"),
            L.T("Remove_all_direct_messages_Group"), L.T("Clear"), L.T("Cancel"));
        if (confirm)
        {
            foreach (var removed in all.Where(f => !f.IsGroup))
                AvatarStore.Delete(removed.Id);
            _settingsService.SaveFriendsList(groupsOnly);
            LoadLists();
        }
    }

    // ─── Groups actions ──────────────────────────────────────────────────────

    private void OnSearchGroupTextChanged(object? sender, TextChangedEventArgs e) => LoadLists();

    private void OnAddGroupClicked(object? sender, EventArgs e)
    {
        AddGroupPanel.IsVisible = true;
        NewGroupNameEntry.Text = string.Empty;
        NewGroupDisplayNameEntry.Text = string.Empty;
        ClearGroupError();
        NewGroupNameEntry.Focus();
    }

    private void OnCancelAddGroup(object? sender, EventArgs e)
    {
        ClearGroupError();
        AddGroupPanel.IsVisible = false;
    }

    private void OnSaveGroup(object? sender, EventArgs e)
    {
        ClearGroupError();
        var existing = _settingsService.GetFriendsList().Select(ToIdentity);
        if (!FriendValidationPolicy.ValidateGroupName(
                NewGroupNameEntry.Text, existing, null, out var matchName, out var validationError))
        {
            ShowGroupError(L.T(FriendValidationPolicy.ToResourceKey(validationError, isGroup: true)));
            return;
        }

        // For groups, DisplayName doubles as the matching key against the TikTok chat header.
        var group = new FriendConfig
        {
            Username = string.Empty,
            DisplayName = matchName,
            IsGroup = true,
            IsEnabled = true
        };
        if (!_settingsService.TryAddFriend(group, out var error))
        {
            ShowGroupError(error ?? L.T("Group_could_not_be_saved"));
            return;
        }
        AddGroupPanel.IsVisible = false;
        LoadLists();
    }

    private void OnEnableAllGroupsClicked(object? sender, EventArgs e) => SetEnabledForAll(group: true, enabled: true);
    private void OnDisableAllGroupsClicked(object? sender, EventArgs e) => SetEnabledForAll(group: true, enabled: false);

    private async void OnDeleteAllGroupsClicked(object? sender, EventArgs e)
    {
        var all = _settingsService.GetFriendsList();
        var friendsOnly = all.Where(f => !f.IsGroup).ToList();
        if (all.Count == friendsOnly.Count) return;
        bool confirm = await DisplayAlert(L.T("Clear_Groups"),
            L.T("Remove_all_group_chats_Direct"), L.T("Clear"), L.T("Cancel"));
        if (confirm)
        {
            _settingsService.SaveFriendsList(friendsOnly);
            LoadLists();
        }
    }

    // ─── Import / Export (friend list — both groups & friends are persisted together) ──

    private async void OnImportFriendsClicked(object? sender, EventArgs e)
    {
        try
        {
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = L.T("Select_friend_list_JSON_file"),
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.Android, new[] { "application/json", "*/*" } },
                    { DevicePlatform.iOS, new[] { "public.json" } },
                    { DevicePlatform.WinUI, new[] { ".json" } },
                    { DevicePlatform.macOS, new[] { "json" } },
                })
            });
            if (result == null) return;
            string json;
            using (var stream = await result.OpenReadAsync())
            using (var reader = new System.IO.StreamReader(stream))
                json = await reader.ReadToEndAsync();
            if (string.IsNullOrWhiteSpace(json)) { await DisplayAlert(L.T("Import_Failed"), L.T("The_selected_file_is_empty"), L.T("OK")); return; }

            List<FriendConfig>? imported;
            try
            {
                var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                imported = System.Text.Json.JsonSerializer.Deserialize<List<FriendConfig>>(json, options);
            }
            catch { await DisplayAlert(L.T("Import_Failed"), L.T("The_file_is_not_a"), L.T("OK")); return; }
            if (imported == null || imported.Count == 0) { await DisplayAlert(L.T("Import"), L.T("The_file_contains_no_entries"), L.T("OK")); return; }

            var existing = _settingsService.GetFriendsList();
            int added = 0, updated = 0, skipped = 0;
            var seenFriends = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in imported)
            {
                if (entry.IsGroup)
                {
                    var name = (entry.DisplayName ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(name)) { skipped++; continue; }
                    entry.DisplayName = name;
                    entry.Username = string.Empty;
                    if (!seenGroups.Add(name)) { skipped++; continue; }
                    var match = existing.FirstOrDefault(f => f.IsGroup && f.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (match != null) { entry.Id = match.Id; existing[existing.IndexOf(match)] = entry; updated++; }
                    else { if (string.IsNullOrEmpty(entry.Id)) entry.Id = Guid.NewGuid().ToString(); existing.Add(entry); added++; }
                }
                else
                {
                    if (!DirectMessagePolicy.TryNormalizeUsername(entry.Username, out var normalizedUsername, out _)) { skipped++; continue; }
                    entry.Username = normalizedUsername;
                    entry.DisplayName = entry.DisplayName?.Trim() ?? string.Empty;
                    if (!seenFriends.Add(entry.Username)) { skipped++; continue; }
                    var match = existing.FirstOrDefault(f => !f.IsGroup && DirectMessagePolicy.IsSameTarget(f.Username, entry.Username));
                    if (match != null) { entry.Id = match.Id; existing[existing.IndexOf(match)] = entry; updated++; }
                    else { if (string.IsNullOrEmpty(entry.Id)) entry.Id = Guid.NewGuid().ToString(); existing.Add(entry); added++; }
                }
            }
            _settingsService.SaveFriendsList(existing);
            LoadLists();
            await DisplayAlert(L.T("Import_Complete"), L.F("Added_0_nUpdated_1_nSkipped", added, updated, skipped), L.T("OK"));
        }
        catch (Exception ex) { await DisplayAlert(L.T("Import_Failed"), L.F("Unexpected_error_0", ex.Message), L.T("OK")); }
    }

    // ─── Login banner ────────────────────────────────────────────────────────

    private async Task RefreshLoginBannerAsync()
    {
        bool runReady = await SessionRefreshHelper.RefreshAndGetRunReadyAsync(_sessionService);
        LoginRequiredBanner.IsVisible = !runReady;
        UpdateBatteryRestrictionsBanner();
    }

    /// <summary>
    /// Show a non-blocking warning banner when background automation is enabled but
    /// the OS is still allowed to apply battery optimizations to the app. In that
    /// state Android can defer or skip the streak alarm entirely, which is exactly
    /// what would make the function "never get executed". The banner disappears
    /// automatically once the user grants the exemption from the settings sheet.
    /// </summary>
    private void UpdateBatteryRestrictionsBanner()
    {
#if ANDROID
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        bool scheduled = _settingsService.IsScheduled();
        bool ignoring = TiktokStreakSaver.Platforms.Android.StreakScheduler
            .IsIgnoringBatteryOptimizations(context);
        BatteryRestrictionsBanner.IsVisible = scheduled && !ignoring;
#else
        BatteryRestrictionsBanner.IsVisible = false;
#endif
    }

    private async void OnLoginRequiredClicked(object? sender, EventArgs e)
    {
        await Navigation.PushAsync(new LoginPage());
        await RefreshLoginBannerAsync();
    }

    private void OnBatteryRestrictionsClicked(object? sender, EventArgs e)
    {
#if ANDROID
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        TiktokStreakSaver.Platforms.Android.StreakScheduler
            .RequestBatteryOptimizationExemption(context);
#endif
    }

    private async void OnExportFriendsClicked(object? sender, EventArgs e)
    {
        try
        {
            var entries = _settingsService.GetFriendsList();
            if (entries.Count == 0) { await DisplayAlert(L.T("Export"), L.T("Your_list_is_empty"), L.T("OK")); return; }
            var options = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
            var json = System.Text.Json.JsonSerializer.Serialize(entries, options);
            var fileName = $"streak_friends_{DateTime.Now:yyyyMMdd_HHmm}.json";
            var filePath = System.IO.Path.Combine(FileSystem.CacheDirectory, fileName);
            await System.IO.File.WriteAllTextAsync(filePath, json);
            await Share.Default.RequestAsync(new ShareFileRequest { Title = L.T("Export_Friend_List"), File = new ShareFile(filePath, "application/json") });
        }
        catch (Exception ex) { await DisplayAlert(L.T("Export_Failed"), L.F("Could_not_export_0", ex.Message), L.T("OK")); }
    }
}
