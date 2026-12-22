using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Collections.Generic;
using System.IO;
using TypeD.Models.Data;

namespace TypeDCore.Models.Data
{
    /// <summary>
    /// Represents texture content with a bitmap thumbnail and image metadata.
    /// </summary>
    public class Texture2dContent : Content
    {
        /// <summary>
        /// Caches resized previews rather than retaining full-resolution images.
        /// </summary>
        public override bool CacheThumbnail => true;

        /// <summary>Creates a preview no larger than 400 by 300 pixels.</summary>
        public override Task<Bitmap> CreateThumbnailAsync()
        {
            using var stream = new MemoryStream(Data, writable: false);
            using var original = new Bitmap(stream);
            var scale = Math.Min(1, Math.Min(400.0 / original.PixelSize.Width, 300.0 / original.PixelSize.Height));
            return Task.FromResult(original.CreateScaledBitmap(new PixelSize(
                Math.Max(1, (int)Math.Round(original.PixelSize.Width * scale)),
                Math.Max(1, (int)Math.Round(original.PixelSize.Height * scale)))));
        }

        /// <summary>
        /// Creates a tooltip containing the texture thumbnail and metadata.
        /// </summary>
        public override Control CreateToolTip()
        {
            var panel = CreateToolTipPanel();

            if (Thumbnail != null)
            {
                panel.Children.Add(new Border
                {
                    BorderBrush = new SolidColorBrush(Color.Parse("#FFCCCCCC")),
                    BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(Color.Parse("#FF404040")),
                    Child = new Image
                    {
                        Source = Thumbnail,
                        Stretch = Stretch.Uniform,
                        StretchDirection = StretchDirection.DownOnly,
                        MaxWidth = 400,
                        MaxHeight = 300
                    }
                });
            }

            AddToolTipRows(panel, GetToolTipProperties());
            return panel;
        }

        /// <summary>
        /// Gets the file and image metadata displayed in the tooltip.
        /// </summary>
        protected override List<KeyValuePair<string, string>> GetToolTipProperties()
        {
            var properties = new List<KeyValuePair<string, string>>
            {
                new("File", System.IO.Path.GetFileName(Path)),
                new("Folder", System.IO.Path.GetDirectoryName(Path))
            };

            using var stream = new MemoryStream(Data, writable: false);
            using var original = new Bitmap(stream);
            var size = original.PixelSize;
            var divisor = Gcd(size.Width, size.Height);
            properties.Add(new("Dimensions", $"{size.Width} x {size.Height} px"));
            if (divisor > 0)
                properties.Add(new("Aspect ratio", $"{size.Width / divisor}:{size.Height / divisor}"));
            properties.Add(new("Power of two", IsPowerOfTwo(size.Width) && IsPowerOfTwo(size.Height) ? "Yes" : "No"));
            properties.Add(new("Pixels", $"{(long)size.Width * size.Height:N0}"));
            properties.Add(new("DPI", $"{original.Dpi.X:0.##} x {original.Dpi.Y:0.##}"));
            properties.Add(new("Uncompressed memory", FormatSize((long)size.Width * size.Height * 4)));

            properties.Add(new("File size", FormatSize(Data?.LongLength ?? 0)));
            if (!string.IsNullOrEmpty(Path) && System.IO.File.Exists(Path))
                properties.Add(new("Modified", System.IO.File.GetLastWriteTime(Path).ToString("g")));

            return properties;
        }

        private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

        private static int Gcd(int a, int b)
        {
            while (b != 0)
                (a, b) = (b, a % b);
            return a;
        }
    }
}
