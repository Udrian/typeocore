using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using TypeD.Models.Data;

namespace TypeDCore.Models.Data
{
    /// <summary>
    /// Represents font content with a sample rendered using the file's own typeface.
    /// </summary>
    public class FontContent : Content
    {
        /// <summary>
        /// Caches the rendered font sample on disk.
        /// </summary>
        public override bool CacheThumbnail => true;

        /// <summary>Fits the entire font sample within the tooltip above its file metadata.</summary>
        public override Control CreateToolTip()
        {
            var panel = CreateToolTipPanel();
            if (Thumbnail != null)
            {
                panel.Children.Add(new Image
                {
                    Source = Thumbnail,
                    MaxWidth = panel.MaxWidth,
                    Stretch = Stretch.Uniform
                });
            }
            AddToolTipRows(panel, GetToolTipProperties());
            return panel;
        }

        /// <summary>
        /// Renders sample text without installing the font or retaining an open file handle.
        /// </summary>
        public override async Task<Bitmap> CreateThumbnailAsync()
        {
            return await Dispatcher.UIThread.InvokeAsync(() =>
            {
                using var stream = new MemoryStream(Data, writable: false);
                using var fonts = new PreviewFontCollection();
                if (!fonts.TryAddGlyphTypeface(stream, out var typeface))
                    throw new InvalidDataException($"Could not load font '{Path}' for its thumbnail.");
                var thumbnail = new RenderTargetBitmap(new PixelSize(400, 240), new Vector(96, 96));
                try
                {
                    using var context = thumbnail.CreateDrawingContext();
                    context.DrawRectangle(new SolidColorBrush(Color.Parse("#FF303030")), null, new Rect(0, 0, 400, 240));
                    DrawSample(context, typeface, "Aa Bb Cc", 52, 16);
                    DrawSample(context, typeface, "The quick brown fox", 28, 100);
                    DrawSample(context, typeface, "jumps over the lazy dog.", 28, 145);
                    DrawSample(context, typeface, "0123456789", 28, 190);
                    return thumbnail;
                }
                catch
                {
                    thumbnail.Dispose();
                    throw;
                }
            });
        }

        private static void DrawSample(DrawingContext context, GlyphTypeface typeface, string text, double fontSize, double top)
        {
            var glyphs = text.Select(character => typeface.CharacterToGlyphMap.GetGlyph(character)).ToArray();
            using var sample = new GlyphRun(typeface, fontSize, text.AsMemory(), glyphs);
            var bounds = sample.InkBounds;
            var scale = Math.Min(1, 368 / Math.Max(1, bounds.Width));
            using (context.PushTransform(Matrix.CreateScale(scale, scale) *
                Matrix.CreateTranslation(16 - bounds.X * scale, top - bounds.Y * scale)))
                context.DrawGlyphRun(Brushes.White, sample);
        }

        private sealed class PreviewFontCollection : FontCollectionBase
        {
            public override Uri Key { get; } = new("fonts:TypeDThumbnail");
        }
    }
}
