using System;
using System.Windows;

namespace CodexCockpit;

internal static class DragContextTests
{
    internal static void Run()
    {
        const double dpi = 1.75;
        var frame = new Rect(0, 0, 2560, 1356);
        var full = new Rect(664, 1157, 1289, 172);
        var split = new Rect(622, 1158, 578, 171);
        var host = new DockTarget((IntPtr)1, frame, full, "First");
        var missing = host with { Composer = null, ThreadTitle = null };
        var drag = new DragContext(host, dpi);
        void Expect(bool redock, DockTarget sample, string scenario, double scale = dpi)
        {
            if (drag.ShouldRedock(sample, scale) != redock)
                throw new InvalidOperationException("Drag context mismatch: " + scenario);
        }

        Expect(false, host, "unchanged");
        Expect(false, missing, "window-only snapshot");
        Expect(false, host with { Composer = Rect.Empty, ThreadTitle = " " }, "empty values");
        Expect(false, host with { Composer = new Rect(664, 900, 1289, 429) }, "multiline input");
        Expect(false, host with { Composer = new Rect(667, 1157, 1289, 172), ThreadTitle = " First " }, "jitter");
        Expect(true, host with { Composer = split }, "175% split view in same window");
        Expect(true, host with { Composer = new Rect(664, 1157, 900, 172) }, "right edge changed");
        Expect(true, host with { Composer = new Rect(734, 1157, 1219, 172) }, "left edge changed");
        Expect(true, host with { ThreadTitle = "Second" }, "new conversation after missing title");
        Expect(true, missing with { Handle = (IntPtr)2 }, "new window");
        Expect(true, missing with { Window = new Rect(-2560, 0, 2560, 1356) }, "moved to another display");
        Expect(true, missing with { Window = new Rect(0, 0, 2560, 900) }, "height changed");
        Expect(true, missing, "display scale changed", 1.5);
        Expect(false, missing with { Window = new Rect(0, 0, 2556, 1356) }, "small resize");
        Expect(true, missing with { Window = new Rect(0, 0, 2552, 1356) }, "cumulative resize");

        drag = new DragContext(missing, dpi);
        Expect(false, host, "late editor and title");
        Expect(false, missing, "provider temporarily unavailable");
        Expect(true, host with { Composer = split }, "split after provider recovery");
        Expect(true, host with { ThreadTitle = "Second" }, "chat after provider recovery");
        Console.WriteLine("OK  Drag location scoped to chat, pane, host window and DPI");
    }
}
