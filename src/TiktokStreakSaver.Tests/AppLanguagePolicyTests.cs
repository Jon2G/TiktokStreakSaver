using TiktokStreakSaver.Services;
using Xunit;

namespace TiktokStreakSaver.Tests;

public class AppLanguagePolicyTests
{
    [Fact]
    public void Options_StartsWithSystemAndIncludesAllSupportedLanguages()
    {
        Assert.Equal(
            new[] { "system", "en", "es", "fr", "pt", "de", "it" },
            AppLanguagePolicy.Options);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_EmptyOrNull_ReturnsSystem(string? stored)
    {
        Assert.Equal(AppLanguagePolicy.SystemDefault, AppLanguagePolicy.Normalize(stored));
    }

    [Theory]
    [InlineData("ja")]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("unknown")]
    public void Normalize_Unknown_ReturnsSystem(string stored)
    {
        Assert.Equal(AppLanguagePolicy.SystemDefault, AppLanguagePolicy.Normalize(stored));
    }

    [Theory]
    [InlineData("system", "system")]
    [InlineData("en", "en")]
    [InlineData("es", "es")]
    [InlineData("fr", "fr")]
    [InlineData("pt", "pt")]
    [InlineData("de", "de")]
    [InlineData("it", "it")]
    [InlineData("  ES  ", "es")]
    [InlineData("\tFr\n", "fr")]
    [InlineData("De", "de")]
    [InlineData(" PT ", "pt")]
    [InlineData("IT", "it")]
    [InlineData("  SYSTEM ", "system")]
    public void Normalize_CaseAndTrim_ReturnsNormalizedCode(string stored, string expected)
    {
        Assert.Equal(expected, AppLanguagePolicy.Normalize(stored));
    }

    [Theory]
    [InlineData("system", true)]
    [InlineData("en", true)]
    [InlineData(" ES ", true)]
    [InlineData("fr", true)]
    [InlineData("pt", true)]
    [InlineData("de", true)]
    [InlineData("it", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("ja", false)]
    [InlineData("en-GB", false)]
    public void IsSupported_MatchesSupportedOptions(string? value, bool expected)
    {
        Assert.Equal(expected, AppLanguagePolicy.IsSupported(value));
    }

    [Theory]
    [InlineData(null, "fr-FR", "fr-FR")]
    [InlineData("", "de-DE", "de-DE")]
    [InlineData("system", "es-ES", "es-ES")]
    [InlineData("  SYSTEM ", "pt-BR", "pt-BR")]
    [InlineData("unknown", "it-IT", "it-IT")]
    [InlineData("en", "es-ES", "en")]
    [InlineData(" FR ", "en-US", "fr")]
    public void ResolveCultureName_ExplicitWinsElseSystem(
        string? stored,
        string systemCultureName,
        string expected)
    {
        Assert.Equal(expected, AppLanguagePolicy.ResolveCultureName(stored, systemCultureName));
    }
}
