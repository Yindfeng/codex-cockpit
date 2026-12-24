using System;
using System.Windows;
using System.Windows.Automation;

namespace CodexCockpit;

internal static class QuestionPanel
{
    // When a question takes the input area, Codex collapses the regular composer
    // to a single toolbar row. Avoid that row even if the card is not in UIA yet.
    internal static bool IsCondensed(Rect field, Rect box, double scale) =>
        box.Height - field.Height <= 26 * scale && box.Bottom - field.Bottom <= 18 * scale &&
        box.Width - field.Width >= 70 * scale && field.Left - box.Left >= 24 * scale &&
        box.Right - field.Right >= 36 * scale;

    internal static bool Adjacent(Rect panel, Rect box, Rect window, double scale) =>
        !panel.IsEmpty && panel.Height >= 32 * scale && panel.Height < window.Height &&
        panel.IntersectsWith(window) &&
        Math.Abs(panel.Bottom - box.Top) <= 24 * scale &&
        Math.Abs(panel.Left - box.Left) <= 32 * scale &&
        Math.Abs(panel.Right - box.Right) <= 32 * scale;

    internal static bool Detected(AutomationElement? composer, Rect field, Rect box, Rect window, double scale)
    {
        if (IsCondensed(field, box, scale)) return true;
        // Electron can insert several wrappers and empty siblings before the
        // composer. Bound the walk to the area alongside the input.
        // A detached node must invalidate this measurement, not signal "clear".
        var walker = TreeWalker.RawViewWalker;
        for (int depth = 0; depth < 8 && composer != null; depth++)
        {
            var sibling = composer;
            for (int i = 0; i < 3; i++)
            {
                sibling = walker.GetPreviousSibling(sibling);
                if (sibling == null) break;
                var panel = sibling.Current.BoundingRectangle;
                if (Adjacent(panel, box, window, scale) && !sibling.Current.IsOffscreen &&
                    HasAnswerControls(sibling, box, scale)) return true;
            }
            composer = walker.GetParent(composer);
            if (composer != null && composer.Current.BoundingRectangle.Height >= window.Height * .85) break;
        }
        return false;
    }

    private static bool HasAnswerControls(AutomationElement panel, Rect box, double scale)
    {
        var actions = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        foreach (AutomationElement element in panel.FindAll(TreeScope.Descendants, actions))
        {
            var control = element.Current;
            if (control.IsOffscreen) continue;
            var bounds = control.BoundingRectangle;
            if (bounds.IsEmpty || bounds.Right <= box.Left || bounds.Left >= box.Right || bounds.Top >= box.Top) continue;
            if (control.ControlType == ControlType.RadioButton) return true;
            if (bounds.Bottom < box.Top - 68 * scale) continue;
            if (control.ControlType == ControlType.Edit || control.Name.Trim().ToLowerInvariant() is
                "跳过" or "下一题" or "下一步" or "提交" or "发送" or "发送回复" or
                "skip" or "next" or "submit" or "send" or "send reply") return true;
        }
        return false;
    }
}
