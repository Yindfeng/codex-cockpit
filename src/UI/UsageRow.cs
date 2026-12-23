using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace CodexCockpit;

// Both sizes draw against their actual arranged width. Unknown usage has no rail.
public sealed class UsageTrack : Control
{
    internal double? Share { get; private set; }
    internal double? Threshold { get; private set; }

    public UsageTrack()
    {
        Focusable = false;
        VerticalAlignment = VerticalAlignment.Center;
        Height = 8;
        SetResourceReference(BackgroundProperty, "Track");
        SetResourceReference(ForegroundProperty, "Accent");
        SetResourceReference(BorderBrushProperty, "Dim");
    }

    internal void Set(double? share, double? threshold = null)
    {
        share = share is double n ? Math.Clamp(n, 0, 1) : null;
        if (Share == share && Threshold == threshold) return;
        Share = share;
        Threshold = threshold;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Share is not double share || ActualWidth < 2) return;
        double radius = ActualHeight >= 10 ? 3 : 1.5;
        var track = new Rect(0, ActualHeight / 2 - radius, ActualWidth, radius * 2);
        dc.DrawRoundedRectangle(Background, null, track, radius, radius);
        if (share > 0)
        {
            track.Width = ActualWidth * share;
            dc.DrawRoundedRectangle(Foreground, null, track, radius, radius);
        }
        if (Threshold is double threshold)
        {
            double left = Math.Clamp(ActualWidth * threshold - 1, 0, ActualWidth - 2);
            dc.DrawRoundedRectangle(BorderBrush, null, new Rect(left, 0, 2, ActualHeight), 1, 1);
        }
    }
}

public sealed class UsageRing : Control
{
    internal double? Share { get; private set; }
    internal double? Elapsed { get; private set; }

    public UsageRing()
    {
        Focusable = false;
        Width = Height = 16;
        VerticalAlignment = VerticalAlignment.Center;
        SetResourceReference(BackgroundProperty, "Track");
        SetResourceReference(BorderBrushProperty, "Muted");
    }

    internal void Set(double? share, double? elapsed)
    {
        if (Share == share && Elapsed == elapsed) return;
        Share = share;
        Elapsed = elapsed;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Share is not double share) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        void Ring(double r, double width, double fraction, Brush ink, bool rounded)
        {
            dc.DrawEllipse(null, new Pen(fraction >= 1 ? ink : Background, width), center, r, r);
            if (fraction <= 0 || fraction >= 1) return;
            double angle = fraction * 2 * Math.PI;
            var arc = new StreamGeometry();
            using (var path = arc.Open())
            {
                path.BeginFigure(new Point(center.X, center.Y - r), false, false);
                path.ArcTo(new Point(center.X + r * Math.Sin(angle), center.Y - r * Math.Cos(angle)),
                    new Size(r, r), 0, fraction > .5, SweepDirection.Clockwise, true, false);
            }
            var pen = new Pen(ink, width);
            if (rounded) pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
            dc.DrawGeometry(null, pen, arc);
        }
        Ring(6.9, 2, share, Foreground, true);
        if (Elapsed is double elapsed) Ring(3.2, 1.8, elapsed, BorderBrush, false);
    }
}

public sealed class UsageRow : StackPanel
{
    internal readonly TextBlock Caption = new();
    internal readonly TextBlock Value = new();
    internal readonly TextBlock Detail = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    internal readonly UsageTrack Track = new() { Margin = new Thickness(0, 4, 0, 3) };

    public UsageRow()
    {
        Margin = new Thickness(5, 6, 5, 6);
        var line = new DockPanel();
        Value.SetResourceReference(StyleProperty, "MetricValue");
        DockPanel.SetDock(Value, Dock.Right);
        line.Children.Add(Value);
        line.Children.Add(Caption);
        Detail.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        Typography.SetNumeralAlignment(Detail, FontNumeralAlignment.Tabular);
        Children.Add(line);
        Children.Add(Track);
        Children.Add(Detail);
    }

    internal void Update(string caption, string value, string detail, double? share, double? threshold = null)
    {
        Caption.Text = caption;
        Value.Text = value;
        Detail.Text = detail;
        Detail.Visibility = detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Track.Visibility = share == null ? Visibility.Collapsed : Visibility.Visible;
        Detail.Margin = share == null ? new Thickness(0, 3, 0, 0) : default;
        Track.Set(share, threshold);
    }
}
