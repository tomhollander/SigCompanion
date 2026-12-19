using Avalonia;
using Avalonia.Controls;
using SigCompanion.Controls;

namespace SigCompanion.Lib.Tests;

public class TitleBarLogoPanelTests
{
    [Theory]
    [InlineData(600, 250, 100)]
    [InlineData(390, 145, 100)]
    [InlineData(389, 8, 100)]
    [InlineData(200, 8, 47)]
    [InlineData(140, 0, 0)]
    public void LogoFitsWithoutOverlappingCaptionButtons(double windowWidth, double expectedLeft, double expectedWidth)
    {
        var logo = new TestLogo();
        var panel = new TitleBarLogoPanel { Child = logo };

        panel.Measure(new Size(windowWidth, 30));
        panel.Arrange(new Rect(0, 0, windowWidth, 30));

        Assert.Equal(expectedLeft, logo.Bounds.X);
        Assert.Equal(expectedWidth, logo.Bounds.Width);
    }

    [Fact]
    public void LogoRecentersWhenWindowBecomesWideEnough()
    {
        var logo = new TestLogo();
        var panel = new TitleBarLogoPanel { Child = logo };
        panel.Measure(new Size(389, 30));
        panel.Arrange(new Rect(0, 0, 389, 30));

        panel.Measure(new Size(600, 30));
        panel.Arrange(new Rect(0, 0, 600, 30));

        Assert.Equal(250, logo.Bounds.X);
        Assert.Equal(100, logo.Bounds.Width);
    }

    private sealed class TestLogo : Control
    {
        protected override Size MeasureOverride(Size availableSize) => new(100, 15);
    }
}
