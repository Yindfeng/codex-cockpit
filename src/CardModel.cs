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
    // Older fixed palette preferences should not lock the new adaptive palette.
    [System.Text.Json.Serialization.JsonPropertyName("Appearance")]
    public string Theme { get; set; } = "跟随 Codex";
    public bool PositionLocked { get; set; }
    public bool AlwaysOnTop { get; set; }

    public static Preferences Load()
    {
        try
        {
            // Dragged screen coordinates from older versions no longer describe this layout.
            return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) ?? new();
        }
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
        foreach (var key in Palette.Keys)
        {
            var brush = new SolidColorBrush(ColorFor(key, dark));
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
    }

    private static readonly Dictionary<string, (string Light, string Dark)> Palette = new()
    {
        ["Band"]     = ("#EFEEEC", "#222220"),
        ["Surface"]  = ("#FFFFFF", "#1F1E1D"),
        ["Edge"]     = ("#DDDBD6", "#2E2D2B"),
        ["Subtle"]   = ("#E4E3DF", "#343331"),
        ["Hover"]    = ("#F0EFEC", "#2C2B29"),
        ["Text"]     = ("#1A1A19", "#F2F1EC"),
        ["Dim"]      = ("#666666", "#A3A29C"),
        ["Focus"]    = ("#666666", "#A3A29C"),
        ["Accent"]   = ("#C15F3C", "#D97757"),
        ["Quota"]    = ("#2A4FA3", "#B1B9F9"),
        ["Warning"]  = ("#966C1E", "#FFC107"),
        ["Critical"] = ("#AB2B3F", "#FF6B80"),
        ["Fill"]     = ("#D97757", "#D97757"),
        ["QuotaArc"] = ("#6B8AFD", "#6B8AFD"),
        ["WarnFill"] = ("#E0A030", "#E0A030"),
        ["HotFill"]  = ("#E5484D", "#E5484D"),
        ["OnFill"]   = ("#FFFFFF", "#FFFFFF"),
        ["Muted"]    = ("#CC888888", "#CC888888"),
        ["Track"]    = ("#44888888", "#44888888")
    };

    internal static Color ColorFor(string key, bool dark)
    {
        var pair = Palette[key];
        return (Color)ColorConverter.ConvertFromString(dark ? pair.Dark : pair.Light);
    }
}
