using Microsoft.Maui.Graphics;

namespace TiktokStreakSaver.Views;

/// <summary>
/// Daily progress around the percentage shown on the dashboard.
/// </summary>
[Microsoft.Maui.Controls.Internals.Preserve(AllMembers = true)]
public class NormalProgressDrawable : IDrawable
{
    public float Progress { get; set; }

    public bool IsDarkTheme { get; set; }

    private static readonly Color TrackLight = Color.FromArgb("#E5E7EB");
    private static readonly Color TrackDark = Color.FromArgb("#2E3036");
    private static readonly Color FillColor = Color.FromArgb("#FE2C55"); // Primary pink

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        const float stroke = 9;
        float diameter = Math.Min(dirtyRect.Width, dirtyRect.Height) - stroke;
        if (diameter <= 0) return;

        float x = dirtyRect.Center.X - diameter / 2;
        float y = dirtyRect.Center.Y - diameter / 2;
        canvas.StrokeSize = stroke;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = Progress >= 1 ? FillColor : IsDarkTheme ? TrackDark : TrackLight;
        canvas.DrawEllipse(x, y, diameter, diameter);
        if (Progress is > 0 and < 1)
        {
            canvas.StrokeColor = FillColor;
            canvas.DrawArc(x, y, diameter, diameter, 90, 90 - 360 * Progress, true, false);
        }
    }
}
