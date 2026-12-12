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
    // Older fixed palette preferences should not lock the new adaptive palette.
    [System.Text.Json.Serialization.JsonPropertyName("Appearance")]
    public string Theme { get; set; } = "跟随 Codex";
    public bool Follow { get; set; } = true;
    public bool AlwaysOnTop { get; set; }
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = 760;

    public static Preferences Load()
    {
        try
        {
            using var source = JsonDocument.Parse(File.ReadAllText(FileName));
            var prefs = source.RootElement.Deserialize<Preferences>() ?? new();
            // Version 1.0 stored a fixed screen rectangle even after a single drag.
            // Its dimensions no longer describe the current editor.
            if (!source.RootElement.TryGetProperty("Appearance", out _))
                prefs.Follow = true;
            return prefs;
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
        var resources = Application.Current.Resources;
        void Tone(string key, string day, string night)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(dark ? night : day)!;
            brush.Freeze();
            resources[key] = brush;
        }
        // Warm neutrals, with the reference card's terracotta fill and blue plan ring.
        Tone("Band", "#EFEEEC", "#222220");
        Tone("Surface", "#FFFFFF", "#242422");
        Tone("Bar", "#D97757", "#D97757");
        Tone("Edge", "#DEDCD7", "#3D3C39");
        Tone("BandEdge", "#E9E7E3", "#2D2D2A");
        Tone("Subtle", "#F1F0ED", "#32312F");
        Tone("Text", "#1A1A19", "#F2F1EC");
        Tone("Dim", "#666666", "#ACABA5");
        Tone("Chip", "#E4E3DF", "#343331");
        Tone("Hover", "#DBDAD6", "#41403C");
        Tone("Accent", "#B65231", "#E88764");
        Tone("Iris", "#2A4FA3", "#ABC0FF");
        Tone("Ring", "#6486F0", "#7897FF");
        Tone("Amber", "#975913", "#E7AF43");
        Tone("Red", "#C1323A", "#FA7176");
        Tone("Active", "#49856D", "#7CB99F");
        Tone("Track", "#43888888", "#44888888");
        Tone("Knob", "#C470706E", "#DE989893");
    }
}
