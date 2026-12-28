using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace DoDoLauncher;

/// <summary>Small decode of a mod's preview picture for the list.</summary>
public sealed class ThumbnailConverter : IValueConverter
{
    readonly Dictionary<string, (DateTime Written, BitmapImage? Image)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path) return null;
        var written = File.GetLastWriteTimeUtc(path);
        if (_cache.TryGetValue(path, out var cached) && cached.Written == written) return cached.Image;
        BitmapImage? image = null;
        try
        {
            image = new BitmapImage();
            image.BeginInit();
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 160;
            image.EndInit();
            image.Freeze();
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FormatException or COMException)
        {
            image = null;
        }
        _cache[path] = (written, image);
        return image;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Shows the "update available" dot for mod ids found by the last update check.</summary>
public sealed class OutdatedConverter : IValueConverter
{
    public HashSet<string> Ids { get; } = [];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string id && Ids.Contains(id) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>What the tile shows about a mod after its files have been inspected.</summary>
public sealed record ModMarks(string? Broken = null, string? Duplicate = null, string? Panel = null)
{
    public Visibility BrokenVisibility => Broken is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DuplicateVisibility => Duplicate is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility PanelVisibility => Panel is null ? Visibility.Collapsed : Visibility.Visible;
}

public sealed class MarksConverter : IValueConverter
{
    public Dictionary<string, ModMarks> Marks { get; } = [];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string id && Marks.TryGetValue(id, out var marks) ? marks : new ModMarks();

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class InitialsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Concat((value as string ?? "").Split([' ', '_', '-', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Take(2).Select(word => char.ToUpperInvariant(word[0])));

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>1234 → "1.2k".</summary>
public sealed class CompactConverter : IValueConverter
{
    public static string Format(int n) => n < 1000 ? n.ToString(CultureInfo.InvariantCulture)
        : (n / 1000.0).ToString(n < 10_000 ? "0.#" : "0", CultureInfo.InvariantCulture) + "k";

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int n ? Format(n) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Eases mouse-wheel scrolling instead of jumping. Works on pixel-scrolling viewers.</summary>
public static class SmoothScroll
{
    const double Speed = 11;
    static readonly Dictionary<ScrollViewer, (double Position, double Target)> Moving = [];
    static TimeSpan _lastFrame;

    public static void Attach(Window window) => window.PreviewMouseWheel += OnWheel;

    static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || !SystemParameters.ClientAreaAnimation) return;
        for (var node = e.OriginalSource as DependencyObject; node is not null; node = Parent(node))
        {
            if (node is not ScrollViewer viewer || viewer.CanContentScroll || viewer.ScrollableHeight <= 0) continue;
            var (position, target) = Moving.TryGetValue(viewer, out var state) ? state : (viewer.VerticalOffset, viewer.VerticalOffset);
            var next = Math.Clamp(target - e.Delta, 0, viewer.ScrollableHeight);
            // Already at this end: let an outer viewer take the wheel.
            if (next == target) continue;
            if (Moving.Count == 0)
            {
                _lastFrame = TimeSpan.Zero;
                CompositionTarget.Rendering += OnFrame;
            }
            Moving[viewer] = (position, next);
            e.Handled = true;
            return;
        }
    }

    static DependencyObject? Parent(DependencyObject node) =>
        (node is Visual ? VisualTreeHelper.GetParent(node) : null) ?? LogicalTreeHelper.GetParent(node);

    static void OnFrame(object? sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        var elapsed = _lastFrame == TimeSpan.Zero ? 1.0 / 60 : (time - _lastFrame).TotalSeconds;
        if (elapsed <= 0) return;
        _lastFrame = time;
        var blend = 1 - Math.Exp(-Speed * elapsed);

        foreach (var (viewer, state) in Moving.ToList())
        {
            var goal = Math.Min(state.Target, viewer.ScrollableHeight);
            var position = state.Position + (goal - state.Position) * blend;
            if (Math.Abs(goal - position) < 0.5 || !viewer.IsVisible)
            {
                position = goal;
                Moving.Remove(viewer);
            }
            else Moving[viewer] = (position, state.Target);
            viewer.ScrollToVerticalOffset(position);
        }
        if (Moving.Count == 0) CompositionTarget.Rendering -= OnFrame;
    }
}

public static class Motion
{
    const double KnobTravel = 16;

    // Read by the XAML storyboards; zero when Windows has animations turned off.
    public static Duration Fast { get; } = Timed(160);
    public static Duration Slow { get; } = Timed(220);
    static Duration Timed(int milliseconds) =>
        TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? milliseconds : 0);

    // Last drawn state per Key, so a row rebuilt after a toggle still slides from where it was.
    static readonly Dictionary<string, bool> Drawn = [];

    public static readonly DependencyProperty SwitchProperty = DependencyProperty.RegisterAttached(
        "Switch", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnSwitchChanged));
    public static void SetSwitch(DependencyObject element, bool value) => element.SetValue(SwitchProperty, value);
    public static bool GetSwitch(DependencyObject element) => (bool)element.GetValue(SwitchProperty);

    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(Motion));
    public static void SetKey(DependencyObject element, string? value) => element.SetValue(KeyProperty, value);
    public static string? GetKey(DependencyObject element) => (string?)element.GetValue(KeyProperty);

    public static readonly DependencyProperty CornerProperty = DependencyProperty.RegisterAttached(
        "Corner", typeof(CornerRadius), typeof(Motion), new PropertyMetadata(new CornerRadius(12)));
    public static void SetCorner(DependencyObject element, CornerRadius value) => element.SetValue(CornerProperty, value);
    public static CornerRadius GetCorner(DependencyObject element) => (CornerRadius)element.GetValue(CornerProperty);

    /// <summary>Corner radius for elements that have none of their own, such as Image.</summary>
    public static readonly DependencyProperty RoundProperty = DependencyProperty.RegisterAttached(
        "Round", typeof(double), typeof(Motion), new PropertyMetadata(0d, OnRoundChanged));
    public static void SetRound(DependencyObject element, double value) => element.SetValue(RoundProperty, value);
    public static double GetRound(DependencyObject element) => (double)element.GetValue(RoundProperty);

    static void OnRoundChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not FrameworkElement element) return;
        element.SizeChanged += (_, size) =>
        {
            var radius = GetRound(element);
            element.Clip = new RectangleGeometry(new Rect(size.NewSize), radius, radius);
        };
    }

    public static void FadeIn(FrameworkElement element)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        element.BeginAnimation(UIElement.OpacityProperty, Tween(0, 1, 200));
        shift.BeginAnimation(TranslateTransform.YProperty, Tween(6, 0, 200));
    }

    static DoubleAnimation Tween(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 } };

    static void OnSwitchChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not CheckBox box || e.NewValue is not true) return;
        box.Loaded += (_, _) =>
        {
            var now = box.IsChecked == true;
            var key = GetKey(box);
            var before = key is not null && Drawn.TryGetValue(key, out var last) ? last : now;
            Draw(box, before, now);
            if (key is not null) Drawn[key] = now;
        };
        box.Checked += (_, _) => { if (box.IsLoaded) Draw(box, false, true); };
        box.Unchecked += (_, _) => { if (box.IsLoaded) Draw(box, true, false); };
    }

    static void Draw(CheckBox box, bool from, bool to)
    {
        box.ApplyTemplate();
        if (box.Template?.FindName("Knob", box) is not FrameworkElement knob
            || box.Template.FindName("On", box) is not UIElement track
            || box.Template.FindName("KnobOn", box) is not UIElement dot) return;

        if (knob.RenderTransform is not TranslateTransform shift || shift.IsFrozen)
            knob.RenderTransform = shift = new TranslateTransform();

        var time = from != to && SystemParameters.ClientAreaAnimation ? 180 : 0;
        shift.BeginAnimation(TranslateTransform.XProperty, Tween(from ? KnobTravel : 0, to ? KnobTravel : 0, time));
        track.BeginAnimation(UIElement.OpacityProperty, Tween(from ? 1 : 0, to ? 1 : 0, time));
        dot.BeginAnimation(UIElement.OpacityProperty, Tween(from ? 1 : 0, to ? 1 : 0, time));
    }
}

/// <summary>Dark caption, rounded corners and Mica where Windows offers them.</summary>
public static class DarkTitleBar
{
    const int UseImmersiveDarkMode = 20;
    const int WindowCornerPreference = 33;
    const int SystemBackdropType = 38;
    const int CornerRound = 2;
    const int BackdropMica = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);

    static int Set(IntPtr window, int attribute, int value) =>
        DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));

    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        // Older builds reject unknown attributes with an error code, which leaves the solid look.
        _ = Set(handle, UseImmersiveDarkMode, 1);
        _ = Set(handle, WindowCornerPreference, CornerRound);

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || SystemParameters.HighContrast) return;
        var whole = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        if (DwmExtendFrameIntoClientArea(handle, ref whole) != 0 || Set(handle, SystemBackdropType, BackdropMica) != 0) return;
        if (HwndSource.FromHwnd(handle)?.CompositionTarget is not { } target) return;
        target.BackgroundColor = Colors.Transparent;
        // Mostly opaque so text contrast does not depend on the wallpaper.
        window.Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x05, 0x05, 0x05));
    }
}
