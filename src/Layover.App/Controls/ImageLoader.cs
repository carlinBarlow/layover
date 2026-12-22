using System.Collections.Concurrent;
using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Layover.App.Controls;

/// <summary>
/// Loads a local image file into an <see cref="Image"/> off the UI thread, decoded at display size, with a short
/// fade in. Usage: <c>&lt;Image controls:ImageLoader.Path="{Binding PosterPath}" controls:ImageLoader.DecodeWidth="342"/&gt;</c>.
/// <para>
/// Decoding a full size JPEG on the UI thread for every card is what makes poster grids stutter. Here the file is
/// read and decoded on the thread pool, the bitmap is frozen (so it can cross threads), and recycled grid items
/// never show a stale picture because the result is dropped if the path changed meanwhile.
/// </para>
/// </summary>
public static class ImageLoader
{
    public static readonly DependencyProperty PathProperty = DependencyProperty.RegisterAttached(
        "Path", typeof(string), typeof(ImageLoader), new PropertyMetadata(null, OnPathChanged));

    /// <summary>Width in pixels to decode at. 0 keeps the file's own size.</summary>
    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.RegisterAttached(
        "DecodeWidth", typeof(int), typeof(ImageLoader), new PropertyMetadata(0));

    public static string? GetPath(Image image) => (string?)image.GetValue(PathProperty);
    public static void SetPath(Image image, string? value) => image.SetValue(PathProperty, value);
    public static int GetDecodeWidth(Image image) => (int)image.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(Image image, int value) => image.SetValue(DecodeWidthProperty, value);

    // Weak references: bitmaps stay shared while some card shows them, and the GC can drop the rest
    private static readonly ConcurrentDictionary<(string Path, int Width), WeakReference<BitmapSource>> Cache = new();

    /// <summary>Forgets decoded images, after the files behind them were deleted or replaced.</summary>
    public static void ClearMemoryCache() => Cache.Clear();

    private static void OnPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image) return;
        var path = e.NewValue as string;
        var width = GetDecodeWidth(image);

        if (string.IsNullOrEmpty(path))
        {
            image.Source = null;
            return;
        }
        if (Cache.TryGetValue((path, width), out var weak) && weak.TryGetTarget(out var cached))
        {
            image.BeginAnimation(UIElement.OpacityProperty, null);
            image.Opacity = 1;
            image.Source = cached;
            return;
        }

        image.Source = null;
        _ = LoadAsync(image, path, width);
    }

    private static async Task LoadAsync(Image image, string path, int width)
    {
        var bitmap = await Task.Run(() => Decode(path, width));
        if (bitmap is null || GetPath(image) != path) return;   // failed, or the card now shows something else

        Cache[(path, width)] = new WeakReference<BitmapSource>(bitmap);
        image.Source = bitmap;
        image.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    private static BitmapSource? Decode(string path, int width)
    {
        try
        {
            if (!File.Exists(path)) return null;
            // Read the bytes ourselves: BitmapImage with a UriSource keeps the file locked and caches by URI
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 0) bitmap.DecodePixelWidth = width;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            return null;   // a corrupt or locked image just shows the placeholder
        }
    }
}
