namespace TiktokStreakSaver.Views;

/// <summary>
/// Bottom navigation bar.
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
        foreach (var tab in Tabs.Children.OfType<VerticalStackLayout>())
        {
            var index = Grid.GetColumn(tab);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => SelectTab(index);
            var pan = new PanGestureRecognizer();
            pan.PanUpdated += (_, e) => DragTab(index, tab.Width, e);
            tab.GestureRecognizers.Add(tap);
            tab.GestureRecognizers.Add(pan);
        }
    }

    protected override void OnParentSet()
    {
        base.OnParentSet();
        UpdateVisualState(CurrentTab);
    }

    private static void OnCurrentTabChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is FloatingNavBar nav && newValue is string tab)
            nav.UpdateVisualState(tab);
    }

    private Color GetThemeColor(string key, string fallbackHex)
    {
        if (Application.Current != null && Application.Current.Resources.TryGetValue(key, out var resource) && resource is Color color)
            return color;
        return Color.FromArgb(fallbackHex);
    }

    private void UpdateVisualState(string activeTab)
    {
        var activeBg = GetThemeColor("PrimarySubtle", "#FFE4EA");
        var activeText = Color.FromArgb("#C71943");
        var inactiveText = GetThemeColor("Gray500", "#5F636A");

        bool isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        if (isDark)
        {
            activeBg = Color.FromArgb("#3AFE2C55"); // subtle primary tint
            activeText = Color.FromArgb("#FF819A");
            inactiveText = GetThemeColor("Gray300", "#B0B4BA");
        }

        DashboardIndicator.BackgroundColor = Colors.Transparent;
        HistoryIndicator.BackgroundColor = Colors.Transparent;
        FriendsIndicator.BackgroundColor = Colors.Transparent;
        ProfileIndicator.BackgroundColor = Colors.Transparent;

        DashboardIcon.Fill = new SolidColorBrush(inactiveText);
        HistoryIcon.Fill = new SolidColorBrush(inactiveText);
        FriendsIcon.Fill = new SolidColorBrush(inactiveText);
        ProfileIcon.Fill = new SolidColorBrush(inactiveText);

        DashboardLabel.TextColor = inactiveText;
        HistoryLabel.TextColor = inactiveText;
        FriendsLabel.TextColor = inactiveText;
        ProfileLabel.TextColor = inactiveText;

        Border activeIndicator;
        Microsoft.Maui.Controls.Shapes.Path activeIcon;
        Label activeLabel;
        switch (activeTab)
        {
            case "History":
                activeIndicator = HistoryIndicator; activeIcon = HistoryIcon; activeLabel = HistoryLabel; break;
            case "Friends":
                activeIndicator = FriendsIndicator; activeIcon = FriendsIcon; activeLabel = FriendsLabel; break;
            case "Profile":
                activeIndicator = ProfileIndicator; activeIcon = ProfileIcon; activeLabel = ProfileLabel; break;
            default:
                activeIndicator = DashboardIndicator; activeIcon = DashboardIcon; activeLabel = DashboardLabel; break;
        }
        activeIndicator.BackgroundColor = activeBg;
        activeIcon.Fill = new SolidColorBrush(activeText);
        activeLabel.TextColor = activeText;
    }

    private static readonly string[] TabNames = ["Dashboard", "History", "Friends", "Profile"];
    private int _preview = -1;

    // Page swipes move one tab. The navigation bar can be dragged across several.
    public void AttachSwipes(View surface)
    {
        foreach (var direction in new[] { SwipeDirection.Left, SwipeDirection.Right })
        {
            var swipe = new SwipeGestureRecognizer { Direction = direction, Threshold = 80 };
            swipe.Swiped += (_, _) =>
            {
                var index = Array.IndexOf(TabNames, CurrentTab);
                SelectTab(index + (direction == SwipeDirection.Left ? 1 : -1));
            };
            surface.GestureRecognizers.Add(swipe);
        }
    }

    private void DragTab(int start, double width, PanUpdatedEventArgs e)
    {
        if (e.StatusType == GestureStatus.Running && width > 0)
        {
            if (_preview < 0 && Math.Abs(e.TotalX) <= Math.Abs(e.TotalY)) return;
            var index = Math.Clamp(start + (int)Math.Round(e.TotalX / width), 0, TabNames.Length - 1);
            if (_preview == index) return;
            _preview = index;
            UpdateVisualState(TabNames[index]);
        }
        else if (e.StatusType is GestureStatus.Completed or GestureStatus.Canceled)
        {
            var target = _preview;
            _preview = -1;
            UpdateVisualState(CurrentTab);
            if (e.StatusType == GestureStatus.Completed && target >= 0) SelectTab(target);
        }
    }

    private void SelectTab(int index)
    {
        if (index < 0 || index >= TabNames.Length || TabNames[index] == CurrentTab) return;
        var bar = Shell.Current.CurrentItem;
        var target = bar.Items.FirstOrDefault(tab => tab.Items.Any(page => page.Route == TabNames[index] + "Page"));
        if (target != null && bar.CurrentItem != target)
            bar.CurrentItem = target;
    }
}
