using System;
using System.Windows;
using System.Windows.Media;

namespace CodexCockpit;

// A native, resolution independent rendering of the two rings and the compact affordance.
public sealed class Dial : FrameworkElement
{
    public enum Face { Weekly, Idle, Armed, Working }
    private Face _face;
    private double _share;
    private double _time;
    private Brush _ink = Brushes.Gray;

    public void Set(Face face, Brush ink, double share = 0, double time = 0)
    {
        if (face == _face && share == _share && time == _time && ink == _ink) return;
        (_face, _ink, _share, _time) = (face, ink, share, time);
        InvalidateVisual();
    }
    private static readonly Point Center = new(11, 11);
    private static readonly Geometry Arrows = Geometry.Parse("M6 12.3h3.7V16 M16 9.7h-3.7V6 M12.3 9.7L16 6 M6 16l3.7-3.7");
    private static readonly Geometry Check = Geometry.Parse("M7.3 11.2l2.5 2.5 5-5.4");
    private static readonly Geometry Half = Geometry.Parse("M11 5.8A5.2 5.2 0 0 1 11 16.2Z");
    private static Pen Pen(Brush brush, double thickness) => new(brush, thickness)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
    };
    private static void Arc(DrawingContext dc, double radius, Pen pen, double fraction)
    {
        if (fraction <= 0) return;
        if (fraction >= .9999) { dc.DrawEllipse(null, pen, Center, radius, radius); return; }
        var angle = 2 * Math.PI * fraction;
        var path = new StreamGeometry();
        using (var geometry = path.Open())
        {
            geometry.BeginFigure(new Point(11, 11 - radius), false, false);
            geometry.ArcTo(new Point(11 + Math.Sin(angle) * radius, 11 - Math.Cos(angle) * radius),
                new Size(radius, radius), 0, fraction > .5, SweepDirection.Clockwise, true, true);
        }
        dc.DrawGeometry(null, pen, path);
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var track = (Brush)FindResource("Track");
        var dim = (Brush)FindResource("Knob");
        dc.PushTransform(new ScaleTransform(ActualWidth / 22, ActualHeight / 22));
        switch (_face)
        {
            case Face.Weekly:
                Arc(dc, 9.1, Pen(track, 2.6), 1);
                Arc(dc, 9.1, Pen(_ink, 2.6), _share);
                Arc(dc, 4.3, Pen(track, 2.2), 1);
                Arc(dc, 4.3, Pen(dim, 2.2), _time);
                break;
            case Face.Armed:
                dc.DrawEllipse(_ink, null, Center, 11, 11);
                Arc(dc, 9, Pen(new SolidColorBrush(Color.FromArgb(86, 255, 255, 255)), 1.6), 1);
                Arc(dc, 9, Pen(Brushes.White, 1.6), _time);
                dc.DrawGeometry(null, Pen(Brushes.White, 1.9), Check);
                break;
            case Face.Working:
                dc.DrawEllipse(track, null, Center, 11, 11);
                dc.PushTransform(new RotateTransform(_time * 360, 11, 11));
                dc.DrawEllipse(null, Pen(dim, 1.7), Center, 5.2, 5.2);
                dc.DrawGeometry(dim, null, Half);
                dc.Pop();
                break;
            default:
                dc.DrawEllipse(_share >= .8 ? _ink : track, null, Center, 11, 11);
                dc.DrawGeometry(null, Pen(_share >= .8 ? Brushes.White : _share >= .6 ? _ink : dim, 1.5), Arrows);
                break;
        }
        dc.Pop();
    }
}
