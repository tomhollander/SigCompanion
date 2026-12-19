using System;
using Avalonia;
using Avalonia.Controls;

namespace SigCompanion.Controls;

public sealed class TitleBarLogoPanel : Decorator
{
    private const double LeftInset = 8;
    private const double CaptionButtonsWidth = 145;

    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        return Child?.DesiredSize ?? default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is not null)
        {
            var safeWidth = Math.Max(0, finalSize.Width - CaptionButtonsWidth);
            var left = Math.Min(LeftInset, safeWidth);
            var width = Math.Min(Child.DesiredSize.Width, safeWidth - left);
            var centeredLeft = (finalSize.Width - width) / 2;
            var x = centeredLeft >= left && centeredLeft + width <= safeWidth ? centeredLeft : left;
            Child.Arrange(new Rect(x, 0, width, finalSize.Height));
        }

        return finalSize;
    }
}
