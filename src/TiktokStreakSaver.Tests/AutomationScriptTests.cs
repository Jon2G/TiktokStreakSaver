using System.Text.RegularExpressions;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class AutomationScriptTests
{
    // The app drops full-line comments and then collapses the whole script into one line,
    // so a trailing "//" comment would silently comment out everything after it.
    [Fact]
    public void HasNoTrailingLineComments()
    {
        var offending = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "tiktok_automation.js"))
            .Select((line, i) => (Number: i + 1, Text: line.Trim()))
            .Where(l => !l.Text.StartsWith("//"))
            .Where(l => Regex.Replace(l.Text, @"'(\\.|[^'\\])*'|""(\\.|[^""\\])*""", "''").Contains("//"))
            .Select(l => $"{l.Number}: {l.Text}")
            .ToList();

        Assert.Empty(offending);
    }

    // avatarUri can be an empty array, which is truthy in JS: the script must scan
    // every picture candidate for the first non-empty string instead of using ||.
    [Fact]
    public void CurrentUserPictureScansAllCandidatesForNonEmptyString()
    {
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tiktok_automation.js"));

        Assert.Contains("pictureCandidates = [user.avatarUri, user.avatarThumb, user.avatarMedium, user.avatarLarger]", script);
        Assert.Contains("typeof values[v] === 'string' && values[v].trim()", script);
        Assert.DoesNotContain("user.avatarUri || user.avatarThumb", script);
    }
}
