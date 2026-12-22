using Microsoft.Maui.Controls.Shapes;
using TiktokStreakSaver.Models;
using TiktokStreakSaver.Services;
#if ANDROID
using TiktokStreakSaver.Streaks;
#endif

namespace TiktokStreakSaver.Pages;

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public partial class FriendsPage : ContentPage
{
    private readonly SettingsService _settingsService;
    private readonly SessionService _sessionService;
    private bool _lastIsRunning = false;
    private IDispatcherTimer? _statusTimer;
    private bool _isGroupMode = false;

    public FriendsPage()
    {
        InitializeComponent();
        _settingsService = new SettingsService();
        _sessionService = new SessionService();
#if ANDROID
        ImportTikTokButton.IsVisible = true;
        ImportTikTokButton.Clicked += OnImportTikTok;
        ImportFileButton.Text = "File";
        SemanticProperties.SetDescription(ImportFileButton, "Import from file");
#endif
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await RefreshLoginBannerAsync();
#if ANDROID
            await RefreshStreaksAsync();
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
#if ANDROID
        await RefreshStreaksAsync();
#endif
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
#if ANDROID
        _lookup?.Cancel();
        _importScan?.Cancel();
        _badges.Clear();
#endif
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
#if ANDROID
            ImportTikTokButton.IsEnabled = !isRunning && _importScan == null;
            if (isRunning) _importScan?.Cancel();
            else _ = RefreshStreaksAsync();
#endif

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

    private void OnRefreshFlames(object? sender, EventArgs e) => OnRefreshing(sender, e);

    private async void OnRefreshing(object? sender, EventArgs e)
    {
#if ANDROID
        await RefreshStreaksAsync(checkNames: true);
#else
        LoadLists();
        await Task.CompletedTask;
#endif
        MainRefreshView.IsRefreshing = false;
    }

#if ANDROID
    private CancellationTokenSource? _lookup;
    private CancellationTokenSource? _importScan;
    private bool _restoring;
    private Dictionary<string, FriendStreak> _badges = new(StringComparer.OrdinalIgnoreCase);
    private string _lookupStatus = "Refresh to check your streaks.";

    private async void OnImportTikTok(object? sender, EventArgs e)
    {
        if (_importScan != null || _lastIsRunning || _restoring) return;
        if (!TikTokWebViewHelper.HasValidSessionCookie())
        {
            await DisplayAlert("Sign in first", "Sign in to TikTok to find your existing streaks.", "OK");
            return;
        }

        using var scan = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        _importScan = scan;
        _lookup?.Cancel();
        ImportTikTokButton.IsEnabled = false;
        ImportTikTokButton.Text = "Finding your streaks…";
        try
        {
            var api = AndroidStreaks.Connect();
            async Task<string?> PickFriend(string[] handles)
            {
                var choice = await DisplayActionSheet("Which account is your friend?", "Cancel", null,
                    handles.Select(h => "@" + h).ToArray());
                return choice?.StartsWith('@') == true ? choice[1..] : null;
            }
            var discovered = await api.DiscoverAsync([], DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                PickFriend, scan.Token);
            if (discovered.NewFriends.Any(f => string.IsNullOrWhiteSpace(f.DisplayName)))
            {
                ImportTikTokButton.Text = "Finding missing names…";
                await AndroidStreaks.FillFromInboxAsync(discovered, scan.Token);
                if (!api.SameSession) throw new InvalidOperationException("TikTok session changed.");
            }
            var preview = discovered.Review(_settingsService.GetFriendsList().Where(f => !f.IsGroup)
                .Select(f => (f.Username, f.TikTokId, f.DisplayName)));
            scan.Token.ThrowIfCancellationRequested();
            if (preview.NewFriends.Count + preview.NameUpdates.Count > 0)
                await Navigation.PushModalAsync(new StreakImportPage(preview, api, _settingsService));
            else
                await DisplayAlert("No new streaks",
                    preview.Unverified > 0 ? $"{preview.Existing} already saved. Couldn’t verify {preview.Unverified}. Try again later." :
                    preview.Existing > 0 ? "All your current streaks are already saved." :
                    "No active or gray one-to-one streaks found.", "OK");
        }
        catch (OperationCanceledException) when (!scan.IsCancellationRequested || _statusTimer == null || _lastIsRunning) { }
        catch (Exception)
        {
            await DisplayAlert("Import unavailable", "Couldn’t verify the streak list. Try again or sign in to TikTok again.", "OK");
        }
        finally
        {
            _importScan = null;
            ImportTikTokButton.Text = "Import from TikTok";
            ImportTikTokButton.IsEnabled = !_lastIsRunning;
        }
    }

    private readonly Dictionary<string, (ContentView Slot, FriendConfig Friend)> _badgeSlots =
        new(StringComparer.OrdinalIgnoreCase);

    private async Task RefreshStreaksAsync(bool checkNames = false)
    {
        if (_importScan != null || _lookup != null) return;
        using var lookup = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        _lookup = lookup;
        var friends = _settingsService.GetFriendsList().Where(f => !f.IsGroup).ToList();
        RefreshFlames.IsEnabled = false;
        StreakApi? api = null;
        bool renamed = false;

        void Render(IEnumerable<string> names)
        {
            if (_lookup != lookup || _statusTimer == null) return;
            foreach (var name in names)
                if (_badgeSlots.TryGetValue(name, out var slot)) slot.Slot.Content = BuildBadge(slot.Friend);
            UpdateFlames(friends);
        }

        try
        {
            if (friends.Count == 0) return;
            if (!TikTokWebViewHelper.HasValidSessionCookie())
            {
                _badges.Clear();
                _lookupStatus = "Sign in to TikTok to check your streaks.";
                return;
            }
            api = AndroidStreaks.Connect();
            var pins = AndroidStreaks.Pins(friends);
            _badges = api.LastKnown(pins);
            _lookupStatus = "Updating streaks…";
            Render(friends.Select(f => f.Username));
            var byName = friends.ToDictionary(f => f.Username, StringComparer.OrdinalIgnoreCase);
            int completed = 0;
            await api.CheckAsync(byName.Keys, lookup.Token, batch =>
            {
                if (_lookup != lookup || lookup.IsCancellationRequested) return;
                foreach (var item in batch)
                {
                    _badges[item.Handle] = item;
                    var friend = byName[item.Handle];
                    if (friend.TikTokId == null && !item.IsSaved && item.Peer != null)
                    {
                        // Bind the local entry only after matching the exact TikTok account.
                        if (_settingsService.SaveIdentity(friend, item.Peer, friend.Username) &&
                            _badgeSlots.TryGetValue(friend.Username, out var slot))
                            slot.Friend.TikTokId = item.Peer;
                    }
                }
                completed += batch.Length;
                _lookupStatus = $"Checked {completed} of {friends.Count} friends.";
                Render(batch.Select(i => i.Handle));
            }, pins);
            lookup.Token.ThrowIfCancellationRequested();
            _lookupStatus = $"Updated at {DateTime.Now:HH:mm}.";
            // Keep name verification separate from the fast bulk status lookup.
            var due = friends.Where(f => f.TikTokId != null && pins.ContainsKey(f.Username) &&
                DateTimeOffset.UtcNow.ToUnixTimeSeconds() - f.HandleCheckedAt > (checkNames ? 300 : 21600));
            foreach (var group in due.Chunk(3))
            {
                var identities = await Task.WhenAll(group.Select(f =>
                    api.IdentityAsync(f.Username, f.TikTokId, lookup.Token)));
                lookup.Token.ThrowIfCancellationRequested();
                if (_lastIsRunning || !api.SameSession) break;
                foreach (var (friend, identity) in group.Zip(identities))
                {
                    if (identity is not { } verified) continue;
                    var oldName = friend.Username;
                    if (!_settingsService.SaveIdentity(friend, verified.Peer, verified.Handle) ||
                        oldName == friend.Username) continue;
                    renamed = true;
                    if (_badges.Remove(oldName, out var badge))
                        _badges[friend.Username] = badge with { Handle = friend.Username };
                }
            }
        }
        catch (Exception)
        {
            if (_lookup == lookup)
            {
                if (api == null || !api.SameSession) _badges.Clear();
                _lookupStatus = lookup.IsCancellationRequested
                    ? "Some checks didn’t finish." : "TikTok didn’t return a full update.";
            }
        }
        finally
        {
            if (_lookup == lookup)
            {
                _lookup = null;
                RefreshFlames.IsEnabled = true;
                if (_statusTimer != null)
                {
                    if (renamed) LoadLists();
                    else
                    {
                        foreach (var (slot, friend) in _badgeSlots.Values)
                            slot.Content = BuildBadge(friend);
                        UpdateFlames(friends);
                    }
                }
            }
        }
    }

    private void UpdateFlames(List<FriendConfig> friends)
    {
        FlameCard.IsVisible = friends.Count > 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var states = friends.Select(f => f.Username).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => _badges.GetValueOrDefault(name)?.At(now) ?? Flame.Unknown).ToList();
        int unknown = states.Count(s => s == Flame.Unknown);
        int cached = friends.Count(f => _badges.GetValueOrDefault(f.Username)?.IsSaved == true);
        BrightTotal.Text = unknown == states.Count ? "— active" : $"{states.Count(s => s == Flame.Bright)} active";
        GrayTotal.Text = unknown == states.Count ? "— gray" : $"{states.Count(s => s == Flame.Gray)} gray";
        FlameDetails.Text = _lookupStatus + (cached > 0 ? $" {cached} last known." : "") +
            (unknown > 0 && _lookup == null ? $" {unknown} unavailable." : "");
    }

    private View BuildBadge(FriendConfig friend)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var badge = _badges.GetValueOrDefault(friend.Username);
        var kind = badge?.At(now) ?? Flame.Unknown;
        var row = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 4
        };
        if (kind is Flame.Bright or Flame.Gray)
            row.Children.Add(new Image { WidthRequest = 17, HeightRequest = 17,
                Source = kind == Flame.Bright ? "flame_bright.png" : "flame_gray.png" });

        var text = kind switch
        {
            Flame.Bright or Flame.Gray => $"{badge!.Record!.Days} days",
            Flame.Ended when badge!.IsSaved => $"{badge.Record!.Days} days · Ended",
            Flame.Ended => $"{badge!.Record!.Days} days · " +
                (badge.Record.CanRestore(now) ? "Restorable" : "Ended"),
            Flame.None => "No streak",
            _ => _lookup == null ? "Unavailable" : "Checking…"
        };
        if (badge?.IsSaved == true)
            text += $" · Last known {DateTimeOffset.FromUnixTimeSeconds(badge.CheckedAt).ToLocalTime():MMM d HH:mm}";
        else if (kind is Flame.Bright or Flame.Gray or Flame.Ended)
            text += badge!.Record!.Remaining switch
            {
                null => " · Restores unknown",
                1 => " · 1 restore left",
                var count => $" · {count} restores left"
            };
        var label = new Label { Text = text, FontFamily = "InterSemiBold", FontSize = 12, VerticalOptions = LayoutOptions.Center };
        label.SetAppThemeColor(Label.TextColorProperty,
            Color.FromArgb(kind == Flame.Bright ? "#B6370B" : "#535D6B"),
            Color.FromArgb(kind == Flame.Bright ? "#FF9860" : "#B8BFCC"));
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        SemanticProperties.SetDescription(row, kind switch
        {
            Flame.Bright => $"Active streak, {text}",
            Flame.Gray => $"Faded streak, {text}",
            _ => text
        });
        if (badge?.Record?.CanRestore(now) != true || badge.IsSaved || !friend.IsEnabled ||
            badge.Peer != friend.TikTokId) return row;
        var restore = new Button
        {
            Text = "Restore", FontSize = 13, FontFamily = "InterSemiBold", HeightRequest = 42,
            HorizontalOptions = LayoutOptions.Start, Padding = new Thickness(14, 0),
            IsEnabled = !_lastIsRunning && !_restoring
        };
        restore.Clicked += async (_, _) => await RestoreFriendAsync(badge);
        return new VerticalStackLayout { Spacing = 4, Children = { row, restore } };
    }

    private async Task RestoreFriendAsync(FriendStreak badge)
    {
        if (_restoring || _lastIsRunning) return;
        _restoring = true;
        try
        {
            if (!await DisplayAlert("Restore this streak?",
                $"Use a limited TikTok restore for the {badge.Record!.Days}-day streak with @{badge.Handle}? " +
                $"TikTok reports {badge.Record.Remaining} remaining.", "Restore", "Cancel")) return;
            bool Allowed() => !Platforms.Android.Services.StreakService.IsRunning &&
                _settingsService.GetEnabledFriends().Any(f => !f.IsGroup &&
                    f.TikTokId == badge.Peer && string.Equals(f.Username, badge.Handle, StringComparison.OrdinalIgnoreCase));
            var restorer = AndroidStreaks.Restorer(AndroidStreaks.Connect());
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var result = await restorer.TryAsync(badge, Allowed, timeout.Token);
            var message = result switch
            {
                RestoreResult.Restored => $"TikTok confirmed the {badge.Record.Days}-day streak with @{badge.Handle}.",
                RestoreResult.Skipped => "The chat or its eligibility changed. No restore was requested.",
                RestoreResult.Declined => "TikTok declined the restore.",
                RestoreResult.AlreadyAttempted => "Already attempted for this streak. Check TikTok before doing anything else.",
                _ => "Couldn’t confirm a restore. Check the chat in TikTok."
            };
            await DisplayAlert("Streak restore", message, "OK");
        }
        catch (Exception)
        {
            await DisplayAlert("Check TikTok", "Couldn’t confirm a restore. Check this chat in TikTok.", "OK");
        }
        finally
        {
            _restoring = false;
            if (_statusTimer != null) await RefreshStreaksAsync();
        }
    }
#endif

    private void LoadLists()
    {
        var allItems = _settingsService.GetFriendsList();
        var friendsAll = allItems.Where(f => !f.IsGroup).ToList();
        var groupsAll = allItems.Where(f => f.IsGroup).ToList();
#if ANDROID
        _badgeSlots.Clear();
        UpdateFlames(friendsAll);
#endif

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
            NoFriendsLabel.Text = "No friends added. Tap 'Add' to begin.";
            NoFriendsLabel.IsVisible = true;
        }
        else if (friendsToShow.Count == 0 && !string.IsNullOrEmpty(friendSearch))
        {
            NoFriendsLabel.Text = $"No friends found matching '{friendSearch}'";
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
            NoGroupsLabel.Text = "No groups added. Tap 'Add' to begin.";
            NoGroupsLabel.IsVisible = true;
        }
        else if (groupsToShow.Count == 0 && !string.IsNullOrEmpty(groupSearch))
        {
            NoGroupsLabel.Text = $"No groups found matching '{groupSearch}'";
            NoGroupsLabel.IsVisible = true;
        }
        else
        {
            NoGroupsLabel.IsVisible = false;
        }
        foreach (var group in groupsToShow) GroupsListContainer.Children.Add(CreateEntryView(group));

        UpdateStatsCard(allItems);
    }

    private void UpdateStatsCard(List<FriendConfig> allItems)
    {
        FriendsStatsCard.IsVisible = allItems.Count > 0;
        TotalFriendsLabel.Text = allItems.Count.ToString();
        EnabledFriendsLabel.Text = allItems.Count(f => f.IsEnabled).ToString();
        var today = DateTime.Now.Date;
        SentTodayLabel.Text = allItems.Count(f => f.LastMessageSent.HasValue && f.LastMessageSent.Value.Date == today).ToString();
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
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 8
        };

        var infoStack = new VerticalStackLayout { Spacing = 3 };
        var displayName = string.IsNullOrEmpty(friend.DisplayName) ? friend.Username : friend.DisplayName;
        infoStack.Children.Add(new Label { Text = displayName, FontSize = 15, FontFamily = "InterSemiBold" });
        var subtitleText = friend.IsGroup ? "Group" : $"@{friend.Username}";
        infoStack.Children.Add(new Label { Text = subtitleText, FontSize = 13, TextColor = GetThemeColor("Gray400", "#8B8F96") });
#if ANDROID
        if (!friend.IsGroup && !string.IsNullOrEmpty(friend.PreviousUsername))
        {
            var notice = new Label { Text = $"Username changed from @{friend.PreviousUsername} to @{friend.Username}. Same account.",
                FontFamily = "InterSemiBold", FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
            notice.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#904400"), Color.FromArgb("#FFC15A"));
            infoStack.Children.Add(notice);
        }
#endif

        var healthColor = friend.ConsecutiveFailures switch
        {
            >= 3 => GetThemeColor("Error", "#9C2121"),
            > 0 => GetThemeColor("Warning", "#A87A2A"),
            _ when friend.LastMessageSent.HasValue => GetThemeColor("Success", "#22946E"),
            _ => GetThemeColor("Gray400", "#8B8F96")
        };
        var healthText = friend.ConsecutiveFailures > 0
            ? $"{friend.ConsecutiveFailures} consecutive failure{(friend.ConsecutiveFailures == 1 ? string.Empty : "s")}" +
              (friend.LastMessageSent.HasValue ? $" • Last success: {friend.LastMessageSent.Value:MMM dd, HH:mm}" : string.Empty)
            : friend.LastMessageSent.HasValue
                ? $"Last sent: {friend.LastMessageSent.Value:MMM dd, HH:mm}"
                : "Never sent";
        var healthRow = new HorizontalStackLayout { Spacing = 6 };
        healthRow.Children.Add(new Ellipse
        {
            WidthRequest = 8,
            HeightRequest = 8,
            Fill = new SolidColorBrush(healthColor),
            VerticalOptions = LayoutOptions.Center
        });
        healthRow.Children.Add(new Label
        {
            Text = healthText,
            FontSize = 12,
            TextColor = GetThemeColor("Gray400", "#8B8F96"),
            VerticalOptions = LayoutOptions.Center
        });
        SemanticProperties.SetDescription(healthRow, healthText);
        infoStack.Children.Add(healthRow);
        grid.Children.Add(infoStack);

        var editButton = new Button { Text = "Edit", BackgroundColor = Colors.Transparent, FontSize = 12, Padding = new Thickness(8), HeightRequest = 44, VerticalOptions = LayoutOptions.Center, IsEnabled = !_lastIsRunning, Opacity = _lastIsRunning ? 0.6 : 1.0 };
        editButton.SetAppThemeColor(Button.TextColorProperty, GetThemeColor("Gray400"), GetThemeColor("Gray400"));
        editButton.Clicked += async (s, e) =>
        {
            var promptTitle = friend.IsGroup ? "Edit Group" : "Edit Friend";
            var promptMessage = friend.IsGroup
                ? "Enter the group name (must match the TikTok chat header):"
                : "Enter new display name:";
            var newName = await DisplayPromptAsync(promptTitle, promptMessage, initialValue: friend.DisplayName ?? friend.Username);
            if (newName != null) { friend.DisplayName = newName; _settingsService.UpdateFriend(friend); LoadLists(); }
        };
        Grid.SetColumn(editButton, 1); grid.Children.Add(editButton);

        var deleteButton = new Button { Text = "Delete", BackgroundColor = Colors.Transparent, FontSize = 12, Padding = new Thickness(8), HeightRequest = 44, VerticalOptions = LayoutOptions.Center, IsEnabled = !_lastIsRunning, Opacity = _lastIsRunning ? 0.6 : 1.0 };
        deleteButton.TextColor = GetThemeColor("DeleteColor", "#EE1D52");
        deleteButton.Clicked += async (s, e) =>
        {
            var noun = friend.IsGroup ? "group" : "friend";
            var confirm = await DisplayAlert($"Remove {noun}", $"Remove {displayName} from the list?", "Remove", "Cancel");
            if (confirm) { _settingsService.RemoveFriend(friend.Id); LoadLists(); }
        };
        Grid.SetColumn(deleteButton, 2); grid.Children.Add(deleteButton);

        var toggleSwitch = new Switch { IsToggled = friend.IsEnabled, VerticalOptions = LayoutOptions.Center, IsEnabled = !_lastIsRunning, Opacity = _lastIsRunning ? 0.6 : 1.0 };
        toggleSwitch.SetAppThemeColor(Switch.ThumbColorProperty, GetThemeColor("White"), GetThemeColor("White"));
        toggleSwitch.SetAppThemeColor(Switch.OnColorProperty, GetThemeColor("Primary", "#FE2C55"), GetThemeColor("Primary", "#FE2C55"));
        toggleSwitch.Toggled += (s, e) =>
        {
            friend.IsEnabled = e.Value;
            _settingsService.UpdateFriend(friend);
#if ANDROID
            if (!friend.IsGroup && _badges.GetValueOrDefault(friend.Username)?.Record?.CanRestore(
                DateTimeOffset.UtcNow.ToUnixTimeSeconds()) == true) LoadLists();
#endif
        };
        Grid.SetColumn(toggleSwitch, 3); grid.Children.Add(toggleSwitch);

#if ANDROID
        if (!friend.IsGroup)
        {
            // Keep controls beside the badge, leaving the first line for the name.
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.RowSpacing = 4;
            grid.ColumnSpacing = 4;
            Grid.SetColumnSpan(infoStack, 3);
            Grid.SetRow(editButton, 1);
            Grid.SetRow(deleteButton, 1);
            var badge = new ContentView { Content = BuildBadge(friend) };
            _badgeSlots[friend.Username] = (badge, friend);
            Grid.SetRow(badge, 1);
            Grid.SetColumnSpan(badge, 2);
            Grid.SetColumn(editButton, 2);
            Grid.SetColumn(deleteButton, 3);
            badge.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(badge);
        }
#endif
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

    private void OnAddFriendClicked(object? sender, EventArgs e)
    {
        AddFriendPanel.IsVisible = true;
        NewFriendUsernameEntry.Text = string.Empty;
        NewFriendDisplayNameEntry.Text = string.Empty;
        NewFriendUsernameEntry.Focus();
    }

    private void OnCancelAddFriend(object? sender, EventArgs e) => AddFriendPanel.IsVisible = false;

    private async void OnSaveFriend(object? sender, EventArgs e)
    {
        var username = NewFriendUsernameEntry.Text?.Trim().TrimStart('@');
        var displayName = NewFriendDisplayNameEntry.Text?.Trim();
        if (string.IsNullOrEmpty(username)) { await DisplayAlert("Error", "Please enter a username", "OK"); return; }
        var existing = _settingsService.GetFriendsList();
        if (existing.Any(f => !f.IsGroup && f.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
        { await DisplayAlert("Error", "This friend is already in your list", "OK"); return; }
        var friend = new FriendConfig { Username = username, DisplayName = displayName ?? string.Empty, IsEnabled = true, IsGroup = false };
        if (!_settingsService.TryAddFriend(friend, out var error))
        {
            await DisplayAlert("Could Not Save", error ?? "Friend could not be saved on this device.", "OK");
            return;
        }
        AddFriendPanel.IsVisible = false;
        LoadLists();
#if ANDROID
        await RefreshStreaksAsync();
#endif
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
        bool confirm = await DisplayAlert("Clear Friends",
            "Remove all direct messages? Group chats will not be affected.", "Clear", "Cancel");
        if (confirm)
        {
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
        NewGroupNameEntry.Focus();
    }

    private void OnCancelAddGroup(object? sender, EventArgs e) => AddGroupPanel.IsVisible = false;

    private async void OnSaveGroup(object? sender, EventArgs e)
    {
        var matchName = NewGroupNameEntry.Text?.Trim();
        var displayName = NewGroupDisplayNameEntry.Text?.Trim();
        if (string.IsNullOrEmpty(matchName)) { await DisplayAlert("Error", "Please enter a group chat name", "OK"); return; }

        var existing = _settingsService.GetFriendsList();
        if (existing.Any(f => f.IsGroup && f.DisplayName.Equals(matchName, StringComparison.OrdinalIgnoreCase)))
        { await DisplayAlert("Error", "This group is already in your list", "OK"); return; }

        // For groups, DisplayName doubles as the matching key against the TikTok chat header.
        var group = new FriendConfig
        {
            Username = string.Empty,
            DisplayName = string.IsNullOrEmpty(displayName) ? matchName : matchName,
            IsGroup = true,
            IsEnabled = true
        };
        if (!_settingsService.TryAddFriend(group, out var error))
        {
            await DisplayAlert("Could Not Save", error ?? "Group could not be saved on this device.", "OK");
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
        bool confirm = await DisplayAlert("Clear Groups",
            "Remove all group chats? Direct messages will not be affected.", "Clear", "Cancel");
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
                PickerTitle = "Select friend list JSON file",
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
            if (string.IsNullOrWhiteSpace(json)) { await DisplayAlert("Import Failed", "The selected file is empty.", "OK"); return; }

            List<FriendConfig>? imported;
            try
            {
                var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                imported = System.Text.Json.JsonSerializer.Deserialize<List<FriendConfig>>(json, options);
            }
            catch { await DisplayAlert("Import Failed", "The file is not a valid friend list.", "OK"); return; }
            if (imported == null || imported.Count == 0) { await DisplayAlert("Import", "The file contains no entries.", "OK"); return; }

            var existing = _settingsService.GetFriendsList();
            int added = 0, updated = 0, skipped = 0;
            var seenFriends = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in imported)
            {
#if ANDROID
                // A file is not a source of verified account IDs.
                entry.Id = Guid.NewGuid().ToString();
                entry.TikTokId = entry.PreviousUsername = null;
                entry.HandleCheckedAt = 0;
#endif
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
                    if (string.IsNullOrWhiteSpace(entry.Username) || entry.Username.Trim().TrimStart('@').Length < 2) { skipped++; continue; }
                    entry.Username = entry.Username.Trim().TrimStart('@');
                    entry.DisplayName = entry.DisplayName?.Trim() ?? string.Empty;
                    if (!seenFriends.Add(entry.Username)) { skipped++; continue; }
                    var match = existing.FirstOrDefault(f => !f.IsGroup && f.Username.Equals(entry.Username, StringComparison.OrdinalIgnoreCase));
#if ANDROID
                    if (match != null)
                    {
                        entry.TikTokId = match.TikTokId;
                        entry.PreviousUsername = match.PreviousUsername;
                        entry.HandleCheckedAt = match.HandleCheckedAt;
                    }
#endif
                    if (match != null) { entry.Id = match.Id; existing[existing.IndexOf(match)] = entry; updated++; }
                    else { if (string.IsNullOrEmpty(entry.Id)) entry.Id = Guid.NewGuid().ToString(); existing.Add(entry); added++; }
                }
            }
            _settingsService.SaveFriendsList(existing);
            LoadLists();
            await DisplayAlert("Import Complete", $"Import complete.\n\nAdded: {added}\nUpdated: {updated}\nSkipped: {skipped}", "OK");
#if ANDROID
            await RefreshStreaksAsync();
#endif
        }
        catch (Exception ex) { await DisplayAlert("Import Failed", $"Unexpected error: {ex.Message}", "OK"); }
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
#if ANDROID
            foreach (var entry in entries)
            {
                entry.TikTokId = entry.PreviousUsername = null;
                entry.HandleCheckedAt = 0;
            }
#endif
            if (entries.Count == 0) { await DisplayAlert("Export", "Your list is empty.", "OK"); return; }
            var options = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
            var json = System.Text.Json.JsonSerializer.Serialize(entries, options);
            var fileName = $"streak_friends_{DateTime.Now:yyyyMMdd_HHmm}.json";
            var filePath = System.IO.Path.Combine(FileSystem.CacheDirectory, fileName);
            await System.IO.File.WriteAllTextAsync(filePath, json);
            await Share.Default.RequestAsync(new ShareFileRequest { Title = "Export Friend List", File = new ShareFile(filePath, "application/json") });
        }
        catch (Exception ex) { await DisplayAlert("Export Failed", $"Could not export: {ex.Message}", "OK"); }
    }
}
