using Microsoft.Maui.Controls.Shapes;
using TiktokStreakSaver.Localization;
using TiktokStreakSaver.Services;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace TiktokStreakSaver.Views;

/// <summary>Our own flame drawing, coloured by the level TikTok reports, with the streak details.</summary>
public static class FlameView
{
    private const string Outer = "M12,0 C13,5 20,8 20,15 C20,20 16.4,23 12,23 C7.600,23 4,20 4,15 C4,11.500 6,9.500 7.500,8 C7.700,10.500 9,11.500 10,11.800 C9.500,7 10,3 12,0 Z";
    private const string Core = "M12,12 C13,14.500 16,15.500 16,18.500 C16,21 14.200,22.500 12,22.500 C9.800,22.500 8,21 8,18.500 C8,16 10.500,15 12,12 Z";

    public static View Create(StreakFlame flame)
    {
        var (outer, core) = Colours(flame);

        var icon = new Grid { WidthRequest = 20, HeightRequest = 23, VerticalOptions = LayoutOptions.Start };
        icon.Children.Add(Shape(Outer, outer));
        icon.Children.Add(Shape(Core, core));

        var parts = new List<string> { L.F("Flame_level_0", flame.Level) };
        var days = flame.EstimatedDays(DateTime.Now);
        if (flame.Lost)
        {
            parts.Add(days == null ? L.T("Flame_lost") : L.F("Flame_lost_0", days));
            if (flame.RestorableBefore > DateTime.Now) parts.Add(L.F("Flame_restore_0", flame.RestorableBefore));
        }
        else if (days != null) parts.Add(L.F("Flame_days_0", days));

        var text = string.Join(" · ", parts);
        var label = new Label { Text = text, FontSize = 12, FontFamily = "InterSemiBold", TextColor = outer, VerticalOptions = LayoutOptions.Center };

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star }
            },
            ColumnSpacing = 6
        };
        row.Children.Add(icon);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        SemanticProperties.SetDescription(row, text);
        return row;
    }

    private static Path Shape(string data, Color fill) => new()
    {
        Data = (Geometry)new PathGeometryConverter().ConvertFromInvariantString(data)!,
        Fill = new SolidColorBrush(fill),
        WidthRequest = 20,
        HeightRequest = 23
    };

    private static (Color Outer, Color Core) Colours(StreakFlame flame)
    {
        var (outer, core) = flame switch
        {
            { Lost: true } => ("#8B8F96", "#C4C7CC"),
            { Level: >= 300 } => ("#2F9BFF", "#A8E0FF"),
            { Level: >= 200 } => ("#A45CFF", "#E3C7FF"),
            { Level: >= 100 } => ("#FF3D8B", "#FFC1DA"),
            { Level: >= 30 } => ("#FF4B2B", "#FFB38A"),
            _ => ("#FF9500", "#FFE08A")
        };
        return (Color.FromArgb(outer), Color.FromArgb(core));
    }
}
