using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Piece_Launcher.Helpers
{
    public static class ImageAsyncHelper
    {
        private static readonly HttpClient _httpClient = new HttpClient();
        private static readonly ConcurrentDictionary<(string Url, int Width), Task<Bitmap?>> _cache = new();

        public static readonly AttachedProperty<string?> SourceUrlProperty =
            AvaloniaProperty.RegisterAttached<Image, string?>("SourceUrl", typeof(ImageAsyncHelper));

        public static readonly AttachedProperty<int> DecodeWidthProperty =
            AvaloniaProperty.RegisterAttached<Image, int>("DecodeWidth", typeof(ImageAsyncHelper), 640);

        public static int GetDecodeWidth(Image element) => element.GetValue(DecodeWidthProperty);

        public static void SetDecodeWidth(Image element, int value) => element.SetValue(DecodeWidthProperty, value);

        static ImageAsyncHelper()
        {
            SourceUrlProperty.Changed.AddClassHandler<Image>(OnSourceUrlChanged);
        }

        public static string? GetSourceUrl(Image element)
        {
            return element.GetValue(SourceUrlProperty);
        }

        public static void SetSourceUrl(Image element, string? value)
        {
            element.SetValue(SourceUrlProperty, value);
        }

        private static async void OnSourceUrlChanged(Image sender, AvaloniaPropertyChangedEventArgs e)
        {
            var url = e.NewValue as string;
            sender.Source = null;

            if (string.IsNullOrWhiteSpace(url))
                return;

            try
            {
                var key = (Url: url, Width: GetDecodeWidth(sender));
                var bitmap = await _cache.GetOrAdd(key, k => Task.Run(() => LoadBitmapAsync(k.Url, k.Width)));
                if (bitmap == null)
                    _cache.TryRemove(key, out _);

                if (GetSourceUrl(sender) == url)
                    sender.Source = bitmap;
            }
            catch
            {
                sender.Source = null;
            }
        }

        private static async Task<Bitmap?> LoadBitmapAsync(string url, int maxWidth)
        {
            try
            {
                if (url.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
                {
                    var uri = new Uri(url);
                    if (!AssetLoader.Exists(uri))
                    {
                        var alternate = url.Contains("%20") ? url.Replace("%20", " ") : url.Replace(" ", "%20");
                        uri = new Uri(alternate);
                    }

                    if (AssetLoader.Exists(uri))
                    {
                        using var stream = AssetLoader.Open(uri);
                        return Downscale(new Bitmap(stream), maxWidth);
                    }

                    return null;
                }

                using var response = await _httpClient.GetAsync(url);
                response.EnsureSuccessStatusCode();
                await using var responseStream = await response.Content.ReadAsStreamAsync();
                using var bitmapStream = new MemoryStream();
                await responseStream.CopyToAsync(bitmapStream);
                bitmapStream.Position = 0;
                return Downscale(new Bitmap(bitmapStream), maxWidth);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to load image '{url}': {ex.Message}");
                return null;
            }
        }

        private static Bitmap Downscale(Bitmap source, int maxWidth)
        {
            var size = source.PixelSize;
            if (size.Width <= maxWidth)
                return source;

            using (source)
                return source.CreateScaledBitmap(
                    new PixelSize(maxWidth, Math.Max(1, size.Height * maxWidth / size.Width)),
                    BitmapInterpolationMode.HighQuality);
        }
    }
}
