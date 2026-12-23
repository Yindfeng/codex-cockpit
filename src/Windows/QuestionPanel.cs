using System;
using System.Windows;
using System.Windows.Automation;

namespace CodexCockpit;

internal static class QuestionPanel
{
    // When a question takes the input area, Codex collapses the regular composer
    // to a single toolbar row. Avoid that row even if the card is not in UIA yet.
    internal static bool IsCondensed(Rect field, Rect box, double scale) =>
        box.Height <= 55 * scale && field.Height <= 36 * scale &&
        box.Width - field.Width >= 70 * scale && field.Left - box.Left >= 24 * scale &&
        box.Right - field.Right >= 36 * scale;

    internal static bool Adjacent(Rect panel, Rect box, Rect window, double scale) =>
        !panel.IsEmpty && panel.Height >= 48 * scale && panel.Height < window.Height * .8 &&
        Math.Abs(panel.Bottom - box.Top) <= 24 * scale &&
        Math.Abs(panel.Left - box.Left) <= 32 * scale &&
        Math.Abs(panel.Right - box.Right) <= 32 * scale;

    internal static bool Detected(AutomationElement? composer, Rect field, Rect box, Rect window, double scale)
    {
        if (composer == null) return false;
        if (IsCondensed(field, box, scale)) return true;
        // A second layout leaves the normal controls visible below the question.
        // Only inspect nearby siblings. Do not query chat text or editor values.
        var walker = TreeWalker.RawViewWalker;
        try
        {
            for (int i = 0; i < 4 && composer != null; i++)
            {
                var panel = walker.GetPreviousSibling(composer);
                if (panel != null && Adjacent(panel.Current.BoundingRectangle, box, window, scale) &&
                    !panel.Current.IsOffscreen && HasAnswerControls(panel, box, scale)) return true;
                composer = walker.GetParent(composer);
                if (composer != null && composer.Current.BoundingRectangle.Height >= window.Height * .85) break;
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or
            System.Runtime.InteropServices.COMException) { /* A sibling disappeared during reflow. */ }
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
            if (control.ControlType == ControlType.RadioButton) return true;
            var bounds = control.BoundingRectangle;
            if (bounds.IsEmpty || bounds.Bottom < box.Top - 60 * scale || bounds.Top >= box.Top) continue;
            if (control.ControlType == ControlType.Edit || control.Name.Trim().ToLowerInvariant() is
                "跳过" or "下一题" or "提交" or "发送" or "skip" or "next" or "submit" or "send") return true;
        }
        return false;
    }
}
