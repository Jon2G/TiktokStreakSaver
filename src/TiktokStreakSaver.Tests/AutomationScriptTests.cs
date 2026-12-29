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
}
