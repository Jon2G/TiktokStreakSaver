namespace TiktokStreakSaver.Views;

/// <summary>
/// Custom floating pill navigation bar.
/// Handles tab switching via Shell routing and manages visual active-state indicators.
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public partial class FloatingNavBar : ContentView
{
    /// <summary>
    /// Bindable property to set which tab is currently selected.
    /// Values: "Dashboard", "History", "Friends", "Profile"
    /// </summary>
    public static readonly BindableProperty CurrentTabProperty =
        BindableProperty.Create(nameof(CurrentTab), typeof(string), typeof(FloatingNavBar), "Dashboard",
            propertyChanged: OnCurrentTabChanged);

    public string CurrentTab
    {
        get => (string)GetValue(CurrentTabProperty);
        set => SetValue(CurrentTabProperty, value);
    }

    public FloatingNavBar()
    {
        InitializeComponent();
        Loaded += OnBarLoaded;
    }

    private const double ItemWidth = 78;

    // Each page owns its own bar, so remember where the pill was to slide it from there.
    private static int _lastIndex;

    private static void OnCurrentTabChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is FloatingNavBar nav && newValue is string tab)
            nav.UpdateVisualState(tab);
    }

    private static int IndexOf(string tab) => tab switch
    {
        "History" => 1,
        "Friends" => 2,
        "Profile" => 3,
        _ => 0
    };

    private Color GetThemeColor(string key, string fallbackHex)
    {
        if (Application.Current != null && Application.Current.Resources.TryGetValue(key, out var resource) && resource is Color color)
            return color;
        return Color.FromArgb(fallbackHex);
    }

    private void UpdateVisualState(string activeTab)
    {
        bool isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var activeColor = GetThemeColor("Primary", "#FE2C55");
        var inactiveColor = isDark
            ? GetThemeColor("Gray300", "#B0B4BA")
            : GetThemeColor("Gray600", "#3F4147");

        var items = new (Microsoft.Maui.Controls.Shapes.Path Icon, Label Label)[]
        {
            (DashboardIcon, DashboardLabel),
            (HistoryIcon, HistoryLabel),
            (FriendsIcon, FriendsLabel),
            (ProfileIcon, ProfileLabel)
        };

        var activeIndex = IndexOf(activeTab);
        for (var i = 0; i < items.Length; i++)
        {
            var color = i == activeIndex ? activeColor : inactiveColor;
            items[i].Icon.Fill = new SolidColorBrush(color);
            items[i].Label.TextColor = color;
        }

        Grid.SetColumn(SelectionPill, activeIndex);
    }

    private async void OnBarLoaded(object? sender, EventArgs e)
    {
        UpdateVisualState(CurrentTab);

        var index = IndexOf(CurrentTab);
        var from = _lastIndex;
        _lastIndex = index;
        if (from == index) return;

        SelectionPill.TranslationX = (from - index) * ItemWidth;
        await SelectionPill.TranslateTo(0, 0, 260, Easing.CubicOut);
    }

    private async void OnDashboardTapped(object? sender, TappedEventArgs e)
    {
        if (CurrentTab == "Dashboard") return;
        await AnimatePress(DashboardItem);
        await Shell.Current.GoToAsync("//DashboardPage");
    }

    private async void OnHistoryTapped(object? sender, TappedEventArgs e)
    {
        if (CurrentTab == "History") return;
        await AnimatePress(HistoryItem);
        await Shell.Current.GoToAsync("//HistoryPage");
    }

    private async void OnFriendsTapped(object? sender, TappedEventArgs e)
    {
        if (CurrentTab == "Friends") return;
        await AnimatePress(FriendsItem);
        await Shell.Current.GoToAsync("//FriendsPage");
    }

    private async void OnProfileTapped(object? sender, TappedEventArgs e)
    {
        if (CurrentTab == "Profile") return;
        await AnimatePress(ProfileItem);
        await Shell.Current.GoToAsync("//ProfilePage");
    }

    private static async Task AnimatePress(View target)
    {
        await target.ScaleTo(0.85, 60, Easing.CubicIn);
        await target.ScaleTo(1.0, 100, Easing.CubicOut);
    }
}
