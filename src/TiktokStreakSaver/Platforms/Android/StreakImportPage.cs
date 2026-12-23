using TiktokStreakSaver.Services;
using TiktokStreakSaver.Streaks;
using TiktokStreakSaver.Platforms.Android.Services;

namespace TiktokStreakSaver.Pages;

internal sealed class StreakImportPage : ContentPage
{
    private readonly List<(FriendStreak Friend, CheckBox Box)> _choices = [];
    private readonly Button _save = new() { HeightRequest = 48, CornerRadius = 16, FontFamily = "InterSemiBold" };
    private readonly Button _toggle = new() { Text = "Clear all", FontSize = 13, BackgroundColor = Colors.Transparent };
    private readonly SettingsService _settings;
    private readonly StreakApi _api;
    private bool _changingAll;

    internal StreakImportPage(StreakImport preview, StreakApi api, SettingsService settings)
    {
        _api = api;
        _settings = settings;
        this.SetAppThemeColor(BackgroundColorProperty, Colors.White, Color.FromArgb("#101114"));
        var red = Color.FromArgb("#E31D49");
        var cancel = new Button { Text = "Cancel", BackgroundColor = Colors.Transparent, FontSize = 14 };
        cancel.Clicked += async (_, _) => await Navigation.PopModalAsync();
        _toggle.SetAppThemeColor(Button.TextColorProperty, Color.FromArgb("#C71943"), Color.FromArgb("#FF819A"));
        cancel.SetAppThemeColor(Button.TextColorProperty, Color.FromArgb("#3F4147"), Color.FromArgb("#E5E7EB"));
        var actions = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        cancel.HorizontalOptions = LayoutOptions.Start;
        actions.Add(cancel, 0, 0);
        actions.Add(_toggle, 1, 0);

        var grid = new Grid
        {
            Padding = new Thickness(20, 8, 20, 20), RowSpacing = 12,
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) }
        };
        grid.Add(actions, 0, 0);
        var header = new VerticalStackLayout { Spacing = 6 };
        header.Add(new Label { Text = "Import streaks", FontFamily = "InterBold", FontSize = 26 });
        header.Add(new Label { Text = $"{preview.NewFriends.Count} new   ·   {preview.Existing} already saved" +
            (preview.Unverified > 0 ? $"   ·   {preview.Unverified} unverified" : ""), FontSize = 14 });
        if (preview.NameUpdates.Count > 0)
            header.Add(new Label { Text = $"Fill in {preview.NameUpdates.Count} missing display names. Custom names stay unchanged.", FontSize = 13 });
        grid.Add(header, 0, 1);

        var list = new VerticalStackLayout();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var friend in preview.NewFriends.Concat(preview.NameUpdates))
        {
            var box = new CheckBox { IsChecked = true, Color = red };
            bool existing = preview.NameUpdates.Contains(friend);
            SemanticProperties.SetDescription(box, (existing ? "Add name for @" : "Add @") + friend.Handle);
            _choices.Add((friend, box));
            box.CheckedChanged += (_, _) => { if (!_changingAll) UpdateCount(); };
            var row = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) },
                ColumnSpacing = 6, Padding = new Thickness(0, 9)
            };
            var gray = friend.At(now) == Flame.Gray;
            row.Add(box, 0, 0);
            var person = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
            if (!string.IsNullOrWhiteSpace(friend.DisplayName))
                person.Add(new Label { Text = friend.DisplayName, FontFamily = "InterSemiBold", FontSize = 15,
                    LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 });
            var handle = new Label { Text = "@" + friend.Handle, FontSize = 13, LineBreakMode = LineBreakMode.CharacterWrap };
            handle.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#5F636A"), Color.FromArgb("#B0B4BA"));
            person.Add(handle);
            if (existing) person.Add(new Label { Text = "Name only", FontSize = 12, TextColor = red });
            row.Add(person, 1, 0);
            row.Add(new Image { Source = gray ? "flame_gray.png" : "flame_bright.png",
                HeightRequest = 18, WidthRequest = 18 }, 2, 0);
            var days = new Label { Text = $"{friend.Record!.Days} days", FontSize = 14, VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(days, days.Text + (gray ? ", gray streak" : ", active streak"));
            row.Add(days, 3, 0);
            var divider = new BoxView { HeightRequest = 1 };
            divider.SetAppThemeColor(BoxView.ColorProperty, Color.FromArgb("#EBEDF0"), Color.FromArgb("#2E3036"));
            list.Add(divider);
            list.Add(row);
        }
        grid.Add(new ScrollView { Content = list }, 0, 2);
        grid.Add(new Label { Text = "New friends will be enabled for future runs. Existing settings stay unchanged. Importing won’t send messages or use a restore.", FontSize = 13 }, 0, 3);
        _save.BackgroundColor = red;
        _save.TextColor = Colors.White;
        _save.Clicked += Save;
        _toggle.Clicked += (_, _) =>
        {
            bool select = _choices.Any(item => !item.Box.IsChecked);
            _changingAll = true;
            foreach (var item in _choices) item.Box.IsChecked = select;
            _changingAll = false;
            UpdateCount();
        };
        UpdateCount();
        grid.Add(_save, 0, 4);
        Content = grid;
    }

    private void UpdateCount()
    {
        int count = _choices.Count(item => item.Box.IsChecked);
        _save.IsEnabled = count > 0;
        _save.Text = $"Import selected ({count})";
        _toggle.Text = count == _choices.Count ? "Clear all" : "Select all";
    }

    private async void Save(object? sender, EventArgs e)
    {
        _save.IsEnabled = false;
        try
        {
            if (StreakService.IsRunning || !_api.SameSession)
            {
                await DisplayAlert("Import paused", "Wait for any run to finish and check your TikTok login before importing.", "OK");
                return;
            }
            var selected = _choices.Where(item => item.Box.IsChecked).Select(item => item.Friend).ToList();
            if (!_settings.TryAddStreakFriends(selected, out int count, out int named, out var error))
            {
                await DisplayAlert("Couldn’t save friends", error ?? "Check local storage.", "OK");
                return;
            }
            _api.RememberImported(selected);
            await DisplayAlert("Import complete", $"Friends added: {count}\nMissing names filled: {named}", "Done");
            await Navigation.PopModalAsync();
        }
        catch (Exception)
        {
            await DisplayAlert("Check your list", "Couldn’t verify the saved list. Check Friends before importing again.", "OK");
        }
        finally { UpdateCount(); }
    }
}
