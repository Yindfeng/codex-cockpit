using System;
using System.Windows;

namespace CodexCockpit;

/// <summary>Window and editor rectangles are physical pixels. Only the content breakpoints use DIPs.</summary>
internal readonly record struct CardBounds(int X, int Y, int Width, int Height)
{
    internal const int FullWidth = 760, TabWidth = 70, TabHeight = 26, FoldBelow = 350;
    internal const int TwoRowsBelow = 266, VerticalBelow = 152;
    internal static int HeightFor(double width, bool folded) =>
        folded ? TabHeight : width < VerticalBelow ? 140 : width < TwoRowsBelow ? 60 : width < 900 ? 32 : 40;

    internal static CardBounds Fit(Rect frame, Rect? editor, double scale, bool folded = false)
    {
        scale = Math.Clamp(scale, 1, 5);
        int gap = (int)Math.Round(7 * scale);
        double side = Math.Min(12 * scale, frame.Width * .05);
        var available = new Rect(frame.Left + side, frame.Top, frame.Width - 2 * side, frame.Height);
        Rect input = editor is { IsEmpty: false } measured ? Rect.Intersect(frame, measured) : Rect.Empty;
        double x, y, w;
        if (!input.IsEmpty && input.Width > 0)
        {
            x = input.Left;
            w = input.Width;
            y = input.Top - gap;
        }
        else
        {
            w = Math.Min(FullWidth * scale, available.Width);
            x = frame.Left + (frame.Width - w) * .5;
            double bottomGap = Math.Min(142 * scale, frame.Height * .32);
            y = frame.Bottom - bottomGap;
        }
        int left = (int)Math.Ceiling(x);
        int right = (int)Math.Floor(x + w);
        if (folded) left = Math.Max(left, right - (int)Math.Round(TabWidth * scale));
        int h = (int)Math.Round(HeightFor((right - left) / scale, folded) * scale);
        y -= h;
        if (input.IsEmpty) y = Math.Max(frame.Top + gap, y);
        if (right - left < 60 * scale || y < frame.Top || y + h > frame.Bottom) return default;
        return new(left, (int)Math.Floor(y), right - left, h);
    }

    // When Electron is reflowing the editor, follow the host for a short time instead
    // of leaving the old card behind or jumping to the center of the desktop.
    internal static Rect? Project(DockTarget? previous, Rect current, double scale, double lastScale)
    {
        if (previous?.Composer is not { } input || previous.Window.IsEmpty || lastScale <= 0) return null;
        var old = previous.Window;
        double ratio = scale / lastScale;
        double left = Math.Max(0, input.Left - old.Left) * ratio;
        double right = Math.Max(0, old.Right - input.Right) * ratio;
        double width = current.Width - left - right;
        if (width < Math.Max(95 * scale, current.Width * .28))
        {
            left = Math.Min(18 * scale, current.Width * .05);
            width = current.Width - 2 * left;
        }
        double top = current.Bottom - (old.Bottom - input.Top) * ratio;
        return new Rect(current.Left + left, top, width, Math.Max(1, input.Height * ratio));
    }
}
