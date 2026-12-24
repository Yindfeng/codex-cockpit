using System;
using System.Windows;

namespace CodexCockpit;

internal static class QuestionOcclusionTests
{
    internal static void Run(Action<bool, string> check)
    {
        // Reproduce the old 940 x 56 strip over option 2 using the reply edit.
        var answer = new Rect(93, 593, 940, 34);
        var frame = new Rect(0, 0, 1333, 778);
        check(CardBounds.Fit(frame, answer, 1.75) == new CardBounds(93, 525, 940, 56), "reproduction coordinates");
        foreach (var parent in new[] { Rect.Empty, answer, new Rect(16, 0, 1288, 661) })
            check(Anchor.ComposerBounds(frame, answer, parent, 1.75) == null, "never dock to free-form reply");

        check(Anchor.Stacked(answer, new Rect(16, 675, 1288, 77), 1.75), "narrow answer above wide prompt");
        check(!Anchor.Stacked(answer, new Rect(1060, 675, 240, 77), 1.75), "ignore another column");
        int cycles = 0;
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5, 3 })
        foreach (int origin in new[] { -2560, 0, 1920 })
        foreach (int width in new[] { 260, 350, 537, 736 })
        {
            Rect Box(double x, double y, double w, double h) =>
                new(origin + x * scale, y * scale, w * scale, h * scale);
            var window = Box(0, 0, 960, 780);
            var normal = Box(70, 666, width, 98);
            var input = Box(82, 680, width - 24, 40);
            var inline = Box(70, 720, width, 44);
            var reply = Box(114, 675, width - 150, 20);
            var panel = Box(70, 15, width, 697);
            check(Anchor.ComposerBounds(window, input, normal, scale) == normal, "regular composer");
            check(Anchor.ComposerBounds(window, reply, panel, scale) == null, "tall answer card");
            check(QuestionPanel.Adjacent(panel, inline, window, scale), "question taller than 80% of host");
            check(QuestionPanel.IsCondensed(Box(110, 724, width - 116, 36.5), inline, scale), "rounded toolbar");
            check(QuestionPanel.IsCondensed(Box(110, 680, width - 116, 80),
                Box(70, 676, width, 88), scale), "multiline inline toolbar");
            var host = new DockTarget((IntPtr)1, window, normal, "chat");
            var question = host with { Composer = inline, QuestionOpen = true };
            var missing = host with { Composer = null };
            var guard = new DockGuard();
            void Expect(DockTarget sample, bool expected)
            {
                guard.Sample(sample);
                check(guard.Ready == expected, "unsafe visibility during question transition");
            }
            Expect(host, false);
            Expect(host, true);
            for (int i = 0; i < 20; i++)
            {
                Expect(question, false);
                Expect(missing, false);
                Expect(host, false); // transient opening/closing frame
                Expect(question, false);
                Expect(host, false);
                Expect(host, true);
                Expect(host with { Composer = Box(70, 615, width, 149) }, true);
                Expect(missing, false);
                Expect(missing, false);
                Expect(host, false);
                Expect(host, true);
                Expect(host with { ThreadTitle = "other" }, false);
                Expect(host, false);
                Expect(host, true);
                guard.Reset();
                Expect(host, false);
                Expect(host, true);
                cycles++;
            }
        }
        Console.WriteLine($"OK  {cycles} question/reflow/recovery cycles at 7 scales");
    }
}
