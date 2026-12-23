using System;
using System.Windows;

namespace CodexCockpit;
internal static class ResizeTests
{
    internal static void Run(Action<bool,string> check)
    {
        int tests = 0;
        foreach (var scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5, 3 })
        foreach (int left in new[] { -2560, 0, 1920 })
        foreach (int width in new[] { 180, 280, 330, 480, 770, 1280, 2000 })
        {
            var desktop = new Rect(left, -200, width * scale, 700 * scale);
            int sidebar = width >= 770 ? 240 : 0;
            var editor = new Rect(left + (sidebar + 12) * scale, -200 + 550 * scale, (width - sidebar - 24) * scale, 118 * scale);
            var place = CardBounds.Fit(desktop, editor, scale);
            var tab = CardBounds.Fit(desktop, editor, scale, folded: true);
            check(tab.X + tab.Width == place.X + place.Width && tab.Y + tab.Height == place.Y + place.Height &&
                Math.Abs(tab.Width - Math.Min(CardBounds.TabWidth * scale, place.Width)) <= 1 &&
                Math.Abs(tab.Height - CardBounds.HeightFor(tab.Width / scale, true) * scale) <= 1,
                "small tab remains on the top right edge of the input");
            check(place.X >= editor.Left && editor.Right - place.Width - place.X is >= 0 and < 1 &&
                Math.Abs(place.Width - editor.Width) < 2,
                "right aligned within input in physical px");
            check(Math.Abs(editor.Top - place.Y - place.Height - 7 * scale) < 1.6, "vertical gap");
            var host = new DockTarget(IntPtr.Zero, desktop, editor, null);
            var reduced = new Rect(-1800, 250, 370, 420);
            var interim = CardBounds.Fit(reduced, CardBounds.Project(host, reduced, 1.25, scale), 1.25);
            var fallback = CardBounds.Fit(reduced, null, 1.25);
            foreach (var box in new[] {interim, fallback})
                check(box.Width > 0 && reduced.Contains(new Rect(box.X, box.Y, box.Width, box.Height)), "resize within host");
            tests++;
        }
        check(CardBounds.Fit(new Rect(0,0,800,400),new Rect(0,35,800,340),1).Width == 0, "do not cover tall editor");
        var parent = new Rect(664, 1157, 1289, 172);
        check(Anchor.ComposerBounds(new Rect(0,0,2560,1356), new Rect(742,1170,940,34), parent, 1.75) == parent,
            "allow room for actions around the text field at 175% zoom");
        foreach (var scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
        {
            Rect Box(double x, double y, double w, double h) => new(x * scale, y * scale, w * scale, h * scale);
            var host = Box(0, 0, 1450, 770);
            var input = Box(380, 717, 736, 42);
            var panel = Box(380, 486, 736, 224);
            check(QuestionPanel.Adjacent(panel, input, host, scale), "question immediately above the composer");
            check(!QuestionPanel.Adjacent(Box(12, 486, 350, 224), input, host, scale), "ignore another pane");
            check(!QuestionPanel.Adjacent(Box(380, 385, 736, 224), input, host, scale), "ignore earlier conversation");
            check(QuestionPanel.IsCondensed(Box(425, 728, 566, 20), input, scale), "question composer in screenshot");
            check(!QuestionPanel.IsCondensed(Box(425, 672, 566, 20), Box(380, 661, 736, 98), scale), "normal prompt");
            check(!QuestionPanel.IsCondensed(input, input, scale), "a bare edit is not a collapsed toolbar");
            var mini = CardBounds.Fit(host, input, scale, true);
            check(Math.Abs(mini.Width - 70 * scale) <= 1 && Math.Abs(mini.Height - 26 * scale) <= 1,
                "single-number tab geometry");
        }
        Console.WriteLine($"OK  {tests} resize/DPI cases and question panel geometry");
    }
}
