using System;
using System.Windows;
using System.Windows.Controls;

namespace CodexCockpit;

internal static class ProgressSpacingTests
{
    internal static void Check(MainWindow window, string description)
    {
        // IsVisible is always false in an offscreen preview, even for arranged controls.
        if (window.ProgressGroup.Visibility != Visibility.Visible) return;
        var root = (Border)window.Content;
        Rect Bounds(FrameworkElement control) =>
            new(control.TranslatePoint(new Point(), root), control.RenderSize);
        void Require(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException($"{description} progress layout: {detail}");
        }

        var rail = Bounds(window.Rail);
        var button = Bounds(window.Compact);
        var knob = Bounds(window.Knob);
        Require(rail.Width > 0 && button.Width > 0 && knob.Width > 0, "missing rail or button");
        Require(button.Left - rail.Right >= 1, $"button hit area gap {button.Left - rail.Right:F2}");
        Require(knob.Left - rail.Right >= 4, $"dial gap {knob.Left - rail.Right:F2}");
        double offset = knob.Top + knob.Height / 2 - (rail.Top + rail.Height / 2);
        Require(Math.Abs(offset) <= 1.1, $"dial vertical offset {offset:F2}");

        foreach (var part in new FrameworkElement[] { window.Fill, window.Marker })
        {
            if (part.Visibility != Visibility.Visible) continue;
            var edge = Bounds(part).Right;
            Require(edge <= rail.Right + .6, $"{part.Name} extends {edge - rail.Right:F2} past rail");
        }

        foreach (var neighbor in new FrameworkElement[] { window.Current, window.Limits, window.Redock, window.Fold, window.More })
        {
            if (neighbor.Visibility != Visibility.Visible || neighbor.ActualWidth == 0) continue;
            double gap = Bounds(neighbor).Left - button.Right;
            Require(gap >= -1e-6, $"button overlaps {neighbor.Name} by {-gap:F2}");
        }
    }
}
