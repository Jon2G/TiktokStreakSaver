using TiktokStreakSaver.Localization;
using Microsoft.Maui.Controls.Shapes;
using TiktokStreakSaver.Models;
using TiktokStreakSaver.Services;
using TiktokStreakSaver.Views;

namespace TiktokStreakSaver.Pages;

[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public partial class HistoryPage : ContentPage
{
    private readonly SettingsService _settingsService;
    private readonly SuccessRateDrawable _chartDrawable;
    private bool _isExportingLogs = false;

    public HistoryPage()
    {
        InitializeComponent();
        _settingsService = new SettingsService();
        _chartDrawable = new SuccessRateDrawable();
        SuccessChartView.Drawable = _chartDrawable;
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
        this.Opacity = 0;
        this.TranslationY = 12;
        await Task.WhenAll(
            this.FadeTo(1, 280, Easing.SinInOut),
            this.TranslateTo(0, 0, 280, Easing.SinInOut));

        LoadStats();
        LoadHistory();
    }

    private void OnRefreshing(object? sender, EventArgs e)
    {
        LoadStats();
        LoadHistory();
        MainRefreshView.IsRefreshing = false;
    }

    private void LoadStats()
    {
        var history = _settingsService.GetRunHistory();

        int totalMessages = history.Sum(r => r.FriendResults?.Count ?? 0);
        int successMessages = history.Sum(r => r.FriendResults?.Count(f => f.Success) ?? 0);
        float rate = totalMessages > 0 ? (float)successMessages / totalMessages : 0;

        bool isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        _chartDrawable.IsDarkTheme = isDark;
        _chartDrawable.SuccessRate = rate;
        _chartDrawable.RateText = totalMessages > 0 ? $"{(int)(rate * 100)}%" : "—";
        _chartDrawable.SubText = totalMessages > 0 ? L.T("Success").ToLower() : "";
        SuccessChartView.Invalidate();

        if (history.Count > 0)
        {
            SuccessRateLabel.Text = totalMessages > 0
                ? L.F("S_0_of_1_messages_successful", successMessages, totalMessages)
                : L.F("S_0_of_1_runs_successful", history.Count(r => r.Success), history.Count);
            TotalRunsLabel.Text = L.F("Last_0_runs_tracked", Math.Min(history.Count, 50));

            var lastRun = history.FirstOrDefault();
            if (lastRun != null && lastRun.Duration.HasValue)
            {
                var dur = lastRun.Duration.Value;
                if (dur.TotalSeconds < 1)
                {
                    AvgDurationLabel.Text = L.T("Last_run_1s");
                }
                else
                {
                    AvgDurationLabel.Text = dur.TotalMinutes >= 1
                        ? L.F("Last_run_0_m_1", (int)dur.TotalMinutes, dur.Seconds)
                        : L.F("Last_run_0_s", (int)dur.TotalSeconds);
                }
            }
            else
            {
                AvgDurationLabel.Text = L.T("Last_run_N_A");
            }
        }
        else
        {
            SuccessRateLabel.Text = L.T("No_data_yet");
            TotalRunsLabel.Text = "";
            AvgDurationLabel.Text = L.T("N_A");
        }
    }

    private void LoadHistory()
    {
        var allHistory = _settingsService.GetRunHistory();
        var itemsToRemove = HistoryContainer.Children.Where(c => c != NoHistoryLabel).ToList();
        foreach (var item in itemsToRemove) HistoryContainer.Children.Remove(item);
        NoHistoryLabel.IsVisible = allHistory.Count == 0;
        foreach (var run in allHistory) HistoryContainer.Children.Add(CreateHistoryView(run));
    }

    private string ShortenErrorMessage(string? originalMsg)
    {
        if (string.IsNullOrEmpty(originalMsg)) return "";
        if (originalMsg.Contains("login required", StringComparison.OrdinalIgnoreCase)) return L.T("Login_required_2");
        if (originalMsg.Contains("navigate to", StringComparison.OrdinalIgnoreCase)) return L.T("Navigation_failed");
        if (originalMsg.Contains("No network", StringComparison.OrdinalIgnoreCase)) return L.T("No_network");
        if (originalMsg.Contains("stopped by user", StringComparison.OrdinalIgnoreCase)) return L.T("Stopped_by_user");
        if (originalMsg.Contains("WebView", StringComparison.OrdinalIgnoreCase)) return L.T("WebView_error");
        return originalMsg;
    }

    private View CreateHistoryView(StreakRunResult run)
    {
        var statusColor = run.Success ? Color.FromArgb("#22C55E") : GetThemeColor(L.T("Error"), "#9C2121");
        var border = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14, 12),
            Margin = new Thickness(0, 4)
        };
        border.SetAppThemeColor(Border.BackgroundColorProperty, GetThemeColor("Gray100", "#F3F4F6"), GetThemeColor("Gray900", "#111827"));

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
            },
            ColumnSpacing = 12,
            VerticalOptions = LayoutOptions.Center
        };
        var statusDot = new Border
        {
            WidthRequest = 8,
            HeightRequest = 8,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            BackgroundColor = statusColor,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(4, 0)
        };
        grid.Children.Add(statusDot);
        var infoStack = new VerticalStackLayout { Spacing = 3 };
        infoStack.Children.Add(new Label { Text = run.RunTime.ToString("MMM dd, HH:mm"), FontSize = 15, FontFamily = "InterMedium" });

        var successCount = run.FriendResults.Count(r => r.Success);
        var totalCount = run.FriendResults.Count;
        if (totalCount > 0)
        {
            var skippedCount = totalCount - successCount;
            if (skippedCount > 0)
            {
                var hStack = new HorizontalStackLayout { Spacing = 16 };
                var l1 = new Label { Text = L.F("S_0_1_sent", successCount, totalCount), FontSize = 13 };
                l1.SetAppThemeColor(Label.TextColorProperty, GetThemeColor("Gray400"), GetThemeColor("Gray400"));
                var l2 = new Label { Text = L.F("S_0_skipped", skippedCount), FontSize = 13 };
                l2.SetAppThemeColor(Label.TextColorProperty, GetThemeColor("Gray400"), GetThemeColor("Gray400"));
                hStack.Children.Add(l1);
                hStack.Children.Add(l2);
                infoStack.Children.Add(hStack);
            }
            else
            {
                var infoLabel = new Label { Text = L.F("S_0_1_messages_sent", successCount, totalCount), FontSize = 13 };
                infoLabel.SetAppThemeColor(Label.TextColorProperty, GetThemeColor("Gray400"), GetThemeColor("Gray400"));
                infoStack.Children.Add(infoLabel);
            }
        }
        else if (!string.IsNullOrEmpty(run.ErrorMessage))
        {
            var shortMsg = ShortenErrorMessage(run.ErrorMessage);
            infoStack.Children.Add(new Label { Text = shortMsg, FontSize = 12, TextColor = statusColor, LineBreakMode = LineBreakMode.TailTruncation });
        }

        if (run.FriendResults.Count > 0)
        {
            var friends = _settingsService.GetFriendsList();
            foreach (var result in run.FriendResults)
                infoStack.Children.Add(CreateResultView(result, friends.FirstOrDefault(f => f.Id == result.FriendId)));
        }

        Grid.SetColumn(infoStack, 1);
        grid.Children.Add(infoStack);
        border.Content = grid;
        return border;
    }

    private View CreateResultView(FriendMessageResult result, FriendConfig? friend)
    {
        var name = !string.IsNullOrWhiteSpace(friend?.DisplayName) ? friend.DisplayName : result.Username;
        var text = new VerticalStackLayout { Spacing = 1 };
        text.Children.Add(new Label { Text = name, FontSize = 13, FontFamily = "InterSemiBold" });

        var detail = result.Success ? result.Message : result.ErrorMessage;
        if (!string.IsNullOrWhiteSpace(detail))
        {
            var label = new Label { Text = detail, FontSize = 13, LineBreakMode = LineBreakMode.WordWrap };
            label.TextColor = result.Success ? GetThemeColor("Gray400", "#8B8F96") : GetThemeColor("Error", "#9C2121");
            text.Children.Add(label);
        }

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star }
            },
            ColumnSpacing = 10,
            Margin = new Thickness(0, 6, 0, 0)
        };
        row.Children.Add(TiktokStreakSaver.Views.AvatarView.Create(result.FriendId, name, 28, isGroup: friend?.IsGroup == true));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }

    private async void OnClearHistoryClicked(object? sender, EventArgs e)
    {
        var history = _settingsService.GetRunHistory();
        if (history.Count == 0 && !HasLogsToClear())
        {
            await DisplayAlert(L.T("Nothing_to_Clear"), L.T("There_is_no_activity_or"), L.T("OK"));
            return;
        }

        bool confirm = await DisplayAlert(
            L.T("Clear_Activity"),
            L.T("This_will_clear_run_history"),
            L.T("Clear"),
            L.T("Cancel"));
        if (!confirm)
            return;

        _settingsService.ClearRunHistory();
        ClearPlatformLogs();
        LoadHistory();
        LoadStats();
    }

    private static bool HasLogsToClear()
    {
#if ANDROID
        return TiktokStreakSaver.Platforms.Android.Services.StreakService.GetLogs().Count > 0;
#elif IOS
        return TiktokStreakSaver.Platforms.iOS.Services.IosRunLogStore.GetLogs().Count > 0;
#else
        return false;
#endif
    }

    private static void ClearPlatformLogs()
    {
#if ANDROID
        TiktokStreakSaver.Platforms.Android.Services.StreakService.ClearLogs();
#elif IOS
        TiktokStreakSaver.Platforms.iOS.Services.IosRunLogStore.Clear();
#endif
    }

    private async void OnExportLogsClicked(object? sender, EventArgs e)
    {
        if (_isExportingLogs) return;
        _isExportingLogs = true;
        try
        {
#if ANDROID
            var logs = TiktokStreakSaver.Platforms.Android.Services.StreakService.GetLogs();
#elif IOS
            var logs = TiktokStreakSaver.Platforms.iOS.Services.IosRunLogStore.GetLogs();
#else
            var logs = new List<string>();
#endif
            if (logs == null || logs.Count == 0)
            {
#if IOS
                var paths = string.Join(Environment.NewLine, TiktokStreakSaver.Platforms.iOS.Services.AppGroupPaths.GetAllRunLogsFilePaths());
                await DisplayAlert(
                    L.T("Export_Logs"),
                    L.F("No_logs_to_export_n", paths),
                    L.T("OK"));
#else
                await DisplayAlert(L.T("Export_Logs"), L.T("No_logs_to_export"), L.T("OK"));
#endif
                return;
            }
            var textContent = string.Join(Environment.NewLine, logs);
            var fileName = $"streak_logs_{DateTime.Now:yyyyMMdd_HHmm}.txt";
            var filePath = System.IO.Path.Combine(FileSystem.CacheDirectory, fileName);
            await System.IO.File.WriteAllTextAsync(filePath, textContent);
            await Share.Default.RequestAsync(new ShareFileRequest { Title = L.T("Export_System_Logs"), File = new ShareFile(filePath, "text/plain") });
        }
        catch (Exception ex) { await DisplayAlert(L.T("Export_Failed"), L.F("Could_not_export_logs_0", ex.Message), L.T("OK")); }
        finally { _isExportingLogs = false; }
    }
}
