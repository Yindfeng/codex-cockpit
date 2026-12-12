using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace CodexCockpit;

/// <summary>All rectangles are physical screen pixels, including on mixed-DPI desktops.</summary>
public sealed record DockTarget(IntPtr Handle, Rect Window, Rect? Composer, string? ThreadTitle);

public static class Anchor
{
    private delegate bool WindowCallback(IntPtr window, IntPtr arg);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr arg);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder text, int count);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Bounds rect, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int flag, int size);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(IntPtr window, uint objectId, ref Guid iid, out IntPtr result);

    private static bool IsCodex(IntPtr window)
    {
        GetWindowThreadProcessId(window, out int pid);
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName.Equals("Codex", StringComparison.OrdinalIgnoreCase)) return true;
            // Recent MSIX builds have a ChatGPT.exe GUI and a separate codex.exe CLI.
            return process.ProcessName.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase)
                && process.MainModule?.FileName.Contains(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException or InvalidOperationException)
        {
            return false; // Window closed or belongs to an inaccessible process.
        }
    }

    private static DockTarget? FindWindow()
    {
        DockTarget? target = null;
        var name = new StringBuilder(64);
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window)
                || GetClassName(window, name, name.Capacity) == 0 || name.ToString() != "Chrome_WidgetWin_1"
                || !IsCodex(window)) return true;

            const int cloaked = 14, extendedFrameBounds = 9;
            if (DwmGetWindowAttribute(window, cloaked, out int hidden, 4) == 0 && hidden != 0) return true;
            if (DwmGetWindowAttribute(window, extendedFrameBounds, out Bounds b, 16) != 0
                || b.Right - b.Left < 300 || b.Bottom - b.Top < 200) return true;
            target = new(window, new Rect(b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top), null, null);
            return false; // EnumWindows traverses visible top-level windows in Z order.
        }, IntPtr.Zero);
        return target;
    }

    private static readonly object Gate = new();
    private static Task<DockTarget>? _probe;
    private static DockTarget? _last;
    private static long _started;
    // Inspect runs on one worker at a time. Electron usually retains the same editor
    // while its bounds and title change. Avoid walking a large transcript on every tick.
    private static (IntPtr Handle, AutomationElement? Title, AutomationElement Edit, AutomationElement? Box, long At)? _nodes;

    private static DockTarget? Cached(DockTarget host)
    {
        if (_nodes is not { } nodes || nodes.Handle != host.Handle ||
            Environment.TickCount64 - nodes.At >= 30000) return null;
        try
        {
            var edit = nodes.Edit.Current;
            if (edit.IsOffscreen || !edit.IsKeyboardFocusable) return null;
            Rect field = edit.BoundingRectangle;
            if (field.Width < 150 || !host.Window.Contains(field)
                || field.Bottom < host.Window.Top + host.Window.Height * .5) return null;
            Rect outer = nodes.Box?.Current.BoundingRectangle ?? Rect.Empty;
            bool wrap = outer.Contains(field) && outer.Width <= field.Width * 1.6 &&
                outer.Height <= field.Height + 420 && outer.Top >= host.Window.Top;
            if (nodes.Title == null || nodes.Title.Current.IsOffscreen) return null;
            string title = nodes.Title.Current.Name.Trim();
            if (title.Length == 0) return null;
            return host with { ThreadTitle = title, Composer = wrap ? outer : field };
        }
        catch (Exception) { return null; }
    }

    /// <summary>Call from a worker. A slow accessibility provider must never stall tracking.</summary>
    public static DockTarget? Locate()
    {
        var host = FindWindow();
        if (host is null) return null;
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (_probe?.IsCompletedSuccessfully == true)
            {
                _last = _probe.Result;
                _probe = null;
            }
            if (_probe == null && (now - _started >= 400 || _last?.Handle != host.Handle || _last.Window != host.Window))
            {
                _started = now;
                _probe = Task.Run(() => Inspect(host));
                // At most one in-flight query; keep the completed result even if the
                // previous poll timed out, so slower providers still update the card.
                if (_probe.Wait(_last?.Handle == host.Handle ? 75 : 240))
                {
                    _last = _probe.Result;
                    _probe = null;
                }
            }
            if (_last?.Handle != host.Handle || (_probe != null && now - _started > 1500))
                return host;
            if (_last.Window == host.Window) return _last;
            return host;
        }
    }

    private static DockTarget Inspect(DockTarget host)
    {
        if (Cached(host) is { } live) return live;
        _nodes = null;
        try
        {
            // Request the standard MSAA client object. Without this initial accessibility
            // request Electron can expose just the outer chrome to Windows UI Automation.
            var iid = new Guid("618736e0-3c3d-11cf-810c-00aa00389b71"); // IAccessible
            const uint client = 0xFFFFFFFC; // OBJID_CLIENT
            if (AccessibleObjectFromWindow(host.Handle, client, ref iid, out var obj) >= 0 && obj != IntPtr.Zero)
                Marshal.Release(obj);
            var root = AutomationElement.FromHandle(host.Handle);
            static PropertyCondition Type(ControlType type) => new(AutomationElement.ControlTypeProperty, type);
            // Restrict name reads to the first toolbar button. Never fetch the editable
            // value, conversation text, or document contents.
            AutomationElement? button = null;
            var toolbar = root.FindFirst(TreeScope.Descendants, Type(ControlType.ToolBar));
            if (toolbar != null && toolbar.Current.BoundingRectangle.Top < host.Window.Top + host.Window.Height * .30)
            {
                var first = toolbar.FindFirst(TreeScope.Descendants, Type(ControlType.Button));
                if (first != null && !first.Current.IsOffscreen && first.Current.Name.Trim() is { Length: > 0 } title)
                {
                    button = first;
                    host = host with { ThreadTitle = title };
                }
            }
            foreach (AutomationElement edit in root.FindAll(TreeScope.Descendants, Type(ControlType.Edit)))
            {
                if (!edit.Current.ClassName.StartsWith("ProseMirror", StringComparison.Ordinal)
                    || edit.Current.IsOffscreen || !edit.Current.IsKeyboardFocusable) continue;
                Rect field = edit.Current.BoundingRectangle;
                if (field.Width < 150 || !host.Window.Contains(field)
                    || field.Bottom < host.Window.Top + host.Window.Height * .5) continue;
                var parent = TreeWalker.RawViewWalker.GetParent(edit);
                _nodes = (host.Handle, button, edit, parent, Environment.TickCount64);
                var box = parent?.Current.BoundingRectangle ?? Rect.Empty;
                if (box.Contains(field) && box.Width <= field.Width * 1.6
                    && box.Height <= field.Height + 420 && box.Top >= host.Window.Top)
                    return host with { Composer = box };
                return host with { Composer = field };
            }
        }
        catch (Exception)
        {
            // A detached render process, unavailable control, or missing UIA support
            // is normal while switching threads or closing the application.
        }
        return host;
    }
}
