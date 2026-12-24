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
        if (editor is not { IsEmpty: false } input || input.Width <= 0 || input.Height <= 0 ||
            !frame.Contains(input)) return default;
        int left = (int)Math.Ceiling(input.Left);
        int right = (int)Math.Floor(input.Right);
        if (folded) left = Math.Max(left, right - (int)Math.Round(TabWidth * scale));
        int h = (int)Math.Round(HeightFor((right - left) / scale, folded) * scale);
        double y = input.Top - gap - h;
        if (right - left < 60 * scale || y < frame.Top || y + h > frame.Bottom) return default;
        return new(left, (int)Math.Floor(y), right - left, h);
    }
}

// A single "clear" sample during UIA reparenting must not restore the overlay.
// Once verified, normal typing and vertical growth keep following the composer.
internal sealed class DockGuard
{
    private DockTarget? _previous;
    internal bool Ready { get; private set; }

    internal void Reset()
    {
        _previous = null;
        Ready = false;
    }

    internal void Sample(DockTarget current)
    {
        if (current.QuestionOpen || current.Composer is not { Width: > 0, Height: > 0 } box ||
            !current.Window.Contains(box))
        {
            Reset();
            return;
        }
        Ready = _previous is { Composer: { } last } prior &&
            prior.Handle == current.Handle && prior.Window == current.Window &&
            prior.ThreadTitle == current.ThreadTitle && last.Left == box.Left && last.Right == box.Right &&
            (Ready || last == box);
        _previous = current;
    }
}
