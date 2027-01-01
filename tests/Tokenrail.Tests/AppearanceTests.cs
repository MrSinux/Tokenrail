using Tokenrail.Core;

namespace Tokenrail.Tests;

public class AppearanceTests
{
    [Theory]
    [InlineData("Auto", true, true)]
    [InlineData("Auto", false, false)]
    [InlineData("Light", true, false)]
    [InlineData("Light", false, false)]
    [InlineData("Dark", true, true)]
    [InlineData("Dark", false, true)]
    public void Only_auto_listens_to_Windows(string choice, bool windowsIsDark, bool dark) =>
        Assert.Equal(dark, Appearance.IsDark(choice, windowsIsDark));

    [Theory]
    [InlineData("light", "Light")]
    [InlineData(" DARK ", "Dark")]
    [InlineData("auto", "Auto")]
    [InlineData(null, "Auto")]
    [InlineData("", "Auto")]
    [InlineData("Sepia", "Auto")]
    public void An_unknown_or_missing_word_follows_Windows(string? saved, string means) =>
        Assert.Equal(means, Appearance.Normalize(saved));
}
