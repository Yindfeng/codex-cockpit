using System;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace CodexCockpit;

/// <summary>All rectangles are physical screen pixels, including on mixed-DPI desktops.</summary>
public sealed record DockTarget(IntPtr Handle, Rect Window, Rect? Composer, string? ThreadTitle)
{
    internal bool QuestionOpen { get; init; }
    internal AutomationElement? ComposerControls { get; init; }
    internal AutomationElement? Editor { get; init; }
    internal AutomationElement? ChatTitle { get; init; }
}

public enum HostState { Closed, Minimized, Visible }

public static class Anchor
{
    private delegate bool WindowCallback(IntPtr window, IntPtr arg);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Size, Flags, ShowCommand, MinX, MinY, MaxX, MaxY;
        public Bounds Normal;
    }

    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr arg);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr window, ref Placement placement);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Bounds rect);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, int flag);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(int access, bool inheritHandle, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle handle, int flags, StringBuilder path, ref int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder text, int count);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Bounds rect, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int flag, int size);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(IntPtr window, uint objectId, ref Guid iid, out IntPtr result);

    private static bool IsCodex(IntPtr window, StringBuilder path)
    {
        if (GetWindowThreadProcessId(window, out int pid) == 0) return false;
        const int queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, pid);
        int length = path.Capacity;
        if (process.IsInvalid || !QueryFullProcessImageName(process, 0, path, ref length)) return false;
        string executable = path.ToString();
        // Recent MSIX builds have a ChatGPT.exe GUI and a separate codex.exe CLI.
        return executable.EndsWith(@"\Codex.exe", StringComparison.OrdinalIgnoreCase)
            || (executable.EndsWith(@"\ChatGPT.exe", StringComparison.OrdinalIgnoreCase)
                && executable.Contains(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Check window lifetime without starting an accessibility query or inspecting any text.</summary>
    public static HostState State() => FindWindow().State;
    public static (HostState State, DockTarget? Target) Snapshot() => FindWindow();

    private static (HostState State, DockTarget? Target) FindWindow()
    {
        const int owner = 4, style = -16, exStyle = -20, toolWindow = 0x80,
            noActivate = 0x08000000, appWindow = 0x40000, minimizeBox = 0x20000;
        const int cloaked = 14, extendedFrameBounds = 9;
        DockTarget? target = null;
        var state = HostState.Closed;
        var name = new StringBuilder(64);
        var path = new StringBuilder(1024);
        EnumWindows((window, _) =>
        {
            // A closed Electron app can leave a full-size hidden window, a background
            // process and several floating widgets. None of them is the main window.
            if (!IsWindowVisible(window) || GetWindow(window, owner) != IntPtr.Zero ||
                GetClassName(window, name, name.Capacity) == 0 || name.ToString() != "Chrome_WidgetWin_1") return true;
            int extra = GetWindowLongW(window, exStyle);
            if ((extra & (toolWindow | noActivate)) != 0 ||
                ((extra & appWindow) == 0 && (GetWindowLongW(window, style) & minimizeBox) == 0)) return true;

            bool minimized = IsIconic(window);
            Bounds b;
            if (minimized)
            {
                // A minimized window may be 0x0 or positioned at (-32000,-32000).
                var placement = new Placement { Size = Marshal.SizeOf<Placement>() };
                if (!GetWindowPlacement(window, ref placement)) return true;
                b = placement.Normal;
            }
            else
            {
                if (DwmGetWindowAttribute(window, cloaked, out int hidden, 4) == 0 && hidden != 0)
                {
                    // A main window on another virtual desktop is still open.
                    const int cloakedByShell = 2;
                    if (hidden != cloakedByShell) return true;
                    minimized = true;
                }
                if (DwmGetWindowAttribute(window, extendedFrameBounds, out b, 16) != 0 &&
                    !GetWindowRect(window, out b)) return true;
            }
            if (b.Right - b.Left < 300 || b.Bottom - b.Top < 200 || !IsCodex(window, path)) return true;
            if (minimized)
            {
                state = HostState.Minimized;
                return true; // Prefer a visible second window over a minimized one.
            }
            state = HostState.Visible;
            target = new(window, new Rect(b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top), null, null);
            return false; // EnumWindows traverses visible top-level windows in Z order.
        }, IntPtr.Zero);
        return (state, target);
    }

    private static readonly object Gate = new();
    private static Task<DockTarget>? _probe;
    // Cache provider nodes, never their screen coordinates. Accessed by one probe at a time.
    private sealed record Nodes(IntPtr Handle, AutomationElement? Title, AutomationElement Edit,
        AutomationElement? Parent);
    private static Nodes? _nodes;
    private static IntPtr _scanned;
    private static long _nextScan, _nextTitleScan;

    internal static Rect? ComposerBounds(Rect window, Rect field, Rect outer, double scale)
    {
        static bool Valid(Rect r) => r.Width > 0 && r.Height > 0 &&
            double.IsFinite(r.Left) && double.IsFinite(r.Top) && double.IsFinite(r.Right) && double.IsFinite(r.Bottom);
        if (!Valid(field) || field.Width < 72 * scale) return null;
        double tolerance = Math.Ceiling(2 * scale);
        Rect safe = window;
        safe.Inflate(tolerance, tolerance);
        // The free-form reply in a question also uses ProseMirror. Its immediate
        // parent can be empty, a text-only wrapper or the entire question card.
        // Never promote the bare edit to a dock, even for one reflow frame.
        if (!Valid(outer) || !safe.Contains(outer) || outer.Bottom < window.Top + window.Height * .5 ||
            outer.Height < 28 * scale ||
            outer.Width > Math.Max(field.Width * 1.65, field.Width + 300 * scale) ||
            (outer.Height > field.Height + 260 * scale &&
             (outer.Top < field.Top - 120 * scale || outer.Top <= window.Top + 24 * scale))) return null;

        if (outer.Left > field.Left + tolerance || outer.Right < field.Right - tolerance ||
            !outer.IntersectsWith(field)) return null;
        // A scrolling editor can extend past its viewport. Otherwise require
        // space for the toolbar below the edit, or a recognizable inline row.
        if (field.Height <= outer.Height)
        {
            if (field.Top < outer.Top - tolerance || field.Bottom > outer.Bottom + tolerance) return null;
            if (outer.Bottom - field.Bottom < 22 * scale && !QuestionPanel.IsCondensed(field, outer, scale))
                return null;
        }
        outer.Intersect(window);
        return outer.Width >= 72 * scale && outer.Height > 0 ? outer : null;
    }

    // The reply field can be much narrower than the composer below it.
    // Compare horizontal overlap, not the margins of the two input boxes.
    internal static bool Stacked(Rect upper, Rect lower, double scale) =>
        lower.Top >= upper.Bottom - 2 * scale &&
        Math.Min(upper.Right, lower.Right) - Math.Max(upper.Left, lower.Left) >=
            .8 * Math.Min(upper.Width, lower.Width);

    private static DockTarget? Measure(DockTarget host, Nodes nodes, double scale)
    {
        var edit = nodes.Edit.Current;
        if (edit.IsOffscreen || !edit.IsKeyboardFocusable ||
            !edit.ClassName.StartsWith("ProseMirror", StringComparison.Ordinal)) return null;
        var field = edit.BoundingRectangle;
        var outer = nodes.Parent?.Current.BoundingRectangle ?? Rect.Empty;
        if (ComposerBounds(host.Window, field, outer, scale) is not { } box) return null;
        string? title = nodes.Title is { } button && !button.Current.IsOffscreen ? button.Current.Name.Trim() : null;
        return host with
        {
            ThreadTitle = string.IsNullOrWhiteSpace(title) ? null : title,
            QuestionOpen = QuestionPanel.Detected(nodes.Parent, field, box, host.Window, scale),
            Composer = box, ComposerControls = nodes.Parent, Editor = nodes.Edit, ChatTitle = nodes.Title
        };
    }

    /// <summary>Call from a worker. A slow accessibility provider must never stall tracking.</summary>
    public static DockTarget? Locate()
    {
        var host = Snapshot().Target;
        if (host is null) return null;
        uint dpi = GetDpiForWindow(host.Handle);
        if (dpi == 0) return null;
        Task<DockTarget> probe;
        lock (Gate)
        {
            // A timed-out query may populate the node cache, but must never return
            // its old coordinates after a sidebar toggle or a window move.
            if (_probe is { IsCompleted: false }) return host;
            _probe = probe = Task.Run(() => Inspect(host, dpi / 96d));
        }
        bool ready = probe.Wait(110);
        var latest = Snapshot().Target;
        if (!ready || latest?.Handle != host.Handle || latest.Window != host.Window ||
            GetDpiForWindow(host.Handle) != dpi) return latest;
        return probe.Result;
    }

    internal static DockTarget Inspect(DockTarget host, double scale)
    {
        long now = Environment.TickCount64;
        if (_nodes is { } cached && cached.Handle == host.Handle)
        {
            try
            {
                if (Measure(host, cached, scale) is { } live)
                {
                    if (live.ThreadTitle != null || now < _nextTitleScan) return live;
                    // The editor may appear before the title bar. Retry the toolbar only.
                    _nextTitleScan = now + 3000;
                    var title = FindTitle(AutomationElement.FromHandle(host.Handle), host.Window);
                    _nodes = cached with { Title = title };
                    return Measure(host, _nodes, scale) ?? host;
                }
            }
            catch (Exception) { /* The renderer may have replaced the editor. */ }
        }
        // During transitions (or when a settings page is open) bound full-tree scans.
        if (_scanned == host.Handle && now < _nextScan) return host;
        _nodes = null;
        _scanned = host.Handle;
        _nextScan = now + 650;
        _nextTitleScan = now + 1400;
        try
        {
            // Request the standard MSAA client object. Without this initial accessibility
            // request Electron can expose just the outer chrome to Windows UI Automation.
            var iid = new Guid("618736e0-3c3d-11cf-810c-00aa00389b71"); // IAccessible
            const uint client = 0xFFFFFFFC; // OBJID_CLIENT
            if (AccessibleObjectFromWindow(host.Handle, client, ref iid, out var obj) >= 0 && obj != IntPtr.Zero)
                Marshal.Release(obj);
            var root = AutomationElement.FromHandle(host.Handle);
            var button = FindTitle(root, host.Window);
            if (button != null && !button.Current.IsOffscreen && button.Current.Name.Trim() is { Length: > 0 } title)
                host = host with { ThreadTitle = title };
            // Keep the primary pane when a second pane also exposes a rich editor.
            // A question can add a second editor directly above the regular prompt.
            DockTarget? selected = null;
            foreach (AutomationElement edit in root.FindAll(TreeScope.Descendants, IsType(ControlType.Edit)))
            {
                if (!edit.Current.ClassName.StartsWith("ProseMirror", StringComparison.Ordinal)) continue;
                var parent = TreeWalker.RawViewWalker.GetParent(edit);
                var nodes = new Nodes(host.Handle, button, edit, parent);
                if (Measure(host, nodes, scale) is not { } target) continue;
                if (selected?.Composer is { } current && target.Composer is { } next &&
                    !Stacked(current, next, scale)) continue;
                _nodes = nodes;
                selected = target;
                if (target.QuestionOpen || target.Composer?.Bottom >= host.Window.Bottom - 40 * scale) break;
            }
            if (selected != null) return selected;
        }
        catch (Exception)
        {
            // A detached render process, unavailable control, or missing UIA support
            // is normal while switching threads or closing the application.
        }
        return host;
    }

    private static PropertyCondition IsType(ControlType type) => new(AutomationElement.ControlTypeProperty, type);

    // Restrict name reads to the first toolbar button. Never fetch the editable
    // value, conversation text, or document contents.
    private static AutomationElement? FindTitle(AutomationElement root, Rect window)
    {
        var toolbar = root.FindFirst(TreeScope.Descendants, IsType(ControlType.ToolBar));
        return toolbar != null && toolbar.Current.BoundingRectangle.Top < window.Top + window.Height * .30
            ? toolbar.FindFirst(TreeScope.Descendants, IsType(ControlType.Button)) : null;
    }
}
