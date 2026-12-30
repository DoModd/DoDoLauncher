using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DoDoLauncher;

/// <summary>
/// UI language. Vietnamese is the source text of every string; <see cref="LocText"/> maps it to English.
/// A missing key falls back to Vietnamese, so a partial translation never breaks the interface.
/// Code-set texts go through <see cref="T"/>/<see cref="TF"/> at set time; static XAML texts are swapped
/// by <see cref="Apply"/> walking the visual tree, in both directions.
/// </summary>
public static class Loc
{
    public static string Lang { get; private set; } = Detect();

    /// <summary>English on an English Windows UI culture, Vietnamese otherwise.</summary>
    public static string Detect() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "vi";

    /// <summary>"en"/"vi" pick directly; anything else (including "auto" and null) follows the Windows UI culture.</summary>
    public static void Set(string? choice) => Lang = choice is "en" or "vi" ? choice : Detect();

    public static string T(string vi) => Lang == "en" && LocText.Plain.TryGetValue(vi, out var en) ? en : vi;

    public static string TF(string pattern, params object?[] args)
    {
        var fmt = Lang == "en" && LocText.Interp.TryGetValue(pattern, out var en) ? en : pattern;
        if (args.Length == 0) return fmt;
        try
        {
            return string.Format(Lang == "en" ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture, fmt, args);
        }
        catch (FormatException)
        {
            // A literal brace from the source pattern; fall back to plain substitution instead of crashing.
            var text = fmt;
            for (var i = args.Length - 1; i >= 0; i--) text = text.Replace("{" + i + "}", args[i]?.ToString(), StringComparison.Ordinal);
            return text;
        }
    }

    static Dictionary<string, string>? _reverse;

    static Dictionary<string, string> Reverse => _reverse ??= BuildReverse();

    static Dictionary<string, string> BuildReverse()
    {
        var map = new Dictionary<string, string>();
        foreach (var (vi, en) in LocText.Plain) map.TryAdd(en, vi);
        foreach (var (vi, en) in LocText.Interp) map.TryAdd(en, vi);
        return map;
    }

    static string Swap(string s) => Lang == "en"
        ? LocText.Plain.TryGetValue(s, out var en) ? en : s
        : Reverse.TryGetValue(s, out var vi) ? vi : s;

    /// <summary>Swaps every static text under <paramref name="root"/> to the current language. Idempotent.</summary>
    public static void Apply(DependencyObject? root)
    {
        if (root is not null) ApplyTo(root, new HashSet<object>());
    }

    static void ApplyTo(DependencyObject o, HashSet<object> seen)
    {
        if (!seen.Add(o)) return;
        // Popups and context menus live outside the visual tree.
        if (o is FrameworkElement fe)
        {
            if (fe.ContextMenu is { } menu) ApplyTo(menu, seen);
            if (fe.ToolTip is string tip) fe.ToolTip = Swap(tip);
        }
        if (o is ContextMenu cm)
            foreach (var item in cm.Items)
                if (item is DependencyObject d) ApplyTo(d, seen);
        if (o is Window window) window.Title = Swap(window.Title);
        if (o is TextBlock tb)
        {
            if (tb.Inlines.Count == 1 && tb.Inlines.First() is Run run) run.Text = Swap(run.Text);
            else if (tb.Inlines.Count == 0) tb.Text = Swap(tb.Text);
        }
        if (o is HeaderedContentControl hc && hc.Header is string header) hc.Header = Swap(header);
        if (o is ContentControl cc && cc.Content is string content) cc.Content = Swap(content);
        var count = VisualTreeHelper.GetChildrenCount(o);
        for (var i = 0; i < count; i++)
            if (VisualTreeHelper.GetChild(o, i) is DependencyObject child) ApplyTo(child, seen);
    }
}
