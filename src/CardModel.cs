using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace CodexCockpit;

public static class CardModel
{
    public static string Number(long? count) => count switch
    {
        null or < 0 => "—",
        < 1000 => count.Value.ToString(CultureInfo.InvariantCulture),
        < 999950 => (count.Value / 1000d).ToString("0.#", CultureInfo.InvariantCulture) + "k",
        _ => (count.Value / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "M"
    };

    public static int? Percent(long? used, long? window) =>
        used is >= 0 && window is > 0
            ? (int)Math.Round(Math.Clamp(100d * used.Value / window.Value, 0, 999), MidpointRounding.AwayFromZero) : null;

    public static int Rounded(double n) => (int)Math.Round(Math.Clamp(n, 0, 100), MidpointRounding.AwayFromZero);
    public static string ContextTone(int? pct) => pct switch { null => "Dim", >= 80 => "Red", >= 60 => "Amber", _ => "Accent" };
    public static string LimitTone(int? pct) => pct switch { null => "Dim", >= 90 => "Red", >= 75 => "Amber", _ => "Iris" };

    public static double ElapsedShare(Quota q, DateTimeOffset now) =>
        q.ResetsAt is { } end && q.Minutes > 0 ?
        Math.Clamp(1 - (end - now).TotalMinutes / q.Minutes, 0, 1) : 0;
    public static string Countdown(DateTimeOffset? end, DateTimeOffset now)
    {
        if (end is null) return "";
        if (end <= now) return "待刷新";
        int min = (int)Math.Ceiling((end.Value - now).TotalMinutes);
        return min >= 1440 ? $"{min / 1440}天 {min % 1440 / 60}时" :
               min >= 60 ? $"{min / 60}时 {min % 60}分" : $"{min}分钟";
    }

    public static IReadOnlyList<long> Presets(long? window)
    {
        if (window is not > 0) return [];
        if (window > 600000) return [400000L, 500000L, 600000L];
        return new[] { .5, .7, .85 }.Select(f => (long)Math.Floor(window.Value * f / 1000) * 1000)
            .Where(n => n > 0).Distinct().ToArray();
    }

    // A title match is useful only if there is exactly one. Never silently repin a missing thread.
    public static (SessionInfo? Session, string Mode) Choose(IReadOnlyList<SessionInfo> list, string? pin, string? title)
    {
        if (pin != null) return (list.FirstOrDefault(x => x.Id == pin), "已固定");
        if (!string.IsNullOrWhiteSpace(title))
        {
            var matches = list.Where(x => string.Equals(x.Title.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (matches.Length == 1) return (matches[0], "窗口会话");
        }
        return (list.FirstOrDefault(), "最近活动");
    }
}

internal sealed class Preferences
{
    private static string FileName => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexCockpit", "preferences.json");
    public string Theme { get; set; } = "深色";
    public bool Follow { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = 760;

    public static Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
            File.Move(FileName + ".tmp", FileName, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static bool SystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch { return false; }
    }

    public static void ApplyTheme(bool dark)
    {
        var resources = Application.Current.Resources;
        void Tone(string key, string day, string night)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(dark ? night : day)!;
            brush.Freeze();
            resources[key] = brush;
        }
        void Gradient(string key, double angle, string dayStart, string dayEnd, string start, string end)
        {
            var brush = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(dark ? start : dayStart),
                (Color)ColorConverter.ConvertFromString(dark ? end : dayEnd), angle);
            brush.Freeze();
            resources[key] = brush;
        }
        Gradient("Band", 12, "#F2EDFF", "#F8F7FC", "#302540", "#191720");
        Gradient("Surface", 65, "#F8F5FF", "#FDFBFF", "#2D233D", "#191720");
        Gradient("Bar", 0, "#8052DF", "#AD79E8", "#A57CFA", "#D6B1FF");
        Tone("Edge", "#DBD2ED", "#4B3B63");
        Tone("Subtle", "#EDE7FA", "#362A4A");
        Tone("Text", "#201A2C", "#F7F3FF");
        Tone("Dim", "#655D75", "#C1B7D2");
        Tone("Chip", "#E7DDF7", "#423353");
        Tone("Hover", "#DDCFF4", "#493A5F");
        Tone("Accent", "#6932BB", "#D3ABFF");
        Tone("Iris", "#5242B1", "#BEB9FF");
        Tone("Ring", "#6551C8", "#B3A1FC");
        Tone("Amber", "#894A1E", "#F2C597");
        Tone("Red", "#B32B60", "#FF93BA");
        Tone("Active", "#7041C1", "#C49CFF");
        Tone("Track", "#40644E87", "#57AE97D1");
        Tone("Knob", "#C0563D72", "#E2C9BADF");
    }
}
