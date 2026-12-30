using Microsoft.Maui.Controls.Shapes;
using TiktokStreakSaver.Services;

namespace TiktokStreakSaver.Views;

/// <summary>Round profile picture, or the first letter of the name until one is saved. Groups always show the initial.</summary>
public static class AvatarView
{
    public static View Create(string friendId, string name, double size, bool isGroup = false)
    {
        var path = isGroup ? null : AvatarStore.Find(friendId);
        View content = path != null
            ? new Image { Source = ImageSource.FromFile(path), Aspect = Aspect.AspectFill }
            : new Label
            {
                Text = string.IsNullOrWhiteSpace(name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(name.Trim()).ToUpperInvariant(),
                FontSize = size * 0.42,
                TextColor = Colors.White,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center
            };

        return new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            StrokeThickness = 0,
            Stroke = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = size / 2 },
            BackgroundColor = Color.FromArgb("#5F636A"),
            VerticalOptions = LayoutOptions.Center,
            Content = content
        };
    }
}
