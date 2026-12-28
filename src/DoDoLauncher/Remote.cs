using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DoDoLauncher.Core;

namespace DoDoLauncher;

/// <summary>Fills a Border with an online picture once it has arrived.</summary>
public static class Remote
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(Remote), new PropertyMetadata(null, OnUrlChanged));

    public static string? GetUrl(DependencyObject target) => (string?)target.GetValue(UrlProperty);
    public static void SetUrl(DependencyObject target, string? value) => target.SetValue(UrlProperty, value);

    static async void OnUrlChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var border = (Border)target;
        border.Background = null;
        if (e.NewValue is not string url) return;
        var image = await Load(url, 420);
        if (image is not null && GetUrl(border) == url)
            border.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }

    /// <summary>Null when the picture cannot be fetched or decoded.</summary>
    public static async Task<BitmapImage?> Load(string url, int width = 0, IProgress<long>? progress = null)
    {
        try
        {
            var path = await ImageCache.Get(url, progress);
            using var stream = File.OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.DecodePixelWidth = width;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or FormatException
            or NotSupportedException or OperationCanceledException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            // A file that did not decode is fetched again next time.
            ImageCache.Forget(url);
            return null;
        }
    }
}
