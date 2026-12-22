using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using TypeD.Models.Data;
using TypeD.Models.Providers.Interfaces;
using TypeDCore.Models.Data;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class ContentThumbnailTests
{
    [Fact]
    public async Task Cache_PersistsAndInvalidatesForBytesAndRecipeChanges()
    {
        await Run(async directory =>
        {
            CachedContent.Generations = 0;
            CachedContent.Initializations = 0;
            CachedContent.Recipe = "1";
            var path = Path.Combine(directory, "asset.test");
            File.WriteAllBytes(path, [1, 2, 3]);
            var provider = Provider(directory);
            provider.AddSupportedContentType<CachedContent>("test");
            using var first = (await provider.GetContentAsync(path)).Thumbnail;
            Assert.Equal(1, CachedContent.Generations);

            var reopened = Provider(directory);
            reopened.AddSupportedContentType<CachedContent>("test");
            using var cached = (await reopened.GetContentAsync(path)).Thumbnail;
            Assert.Equal(first.PixelSize, cached.PixelSize);
            Assert.Equal(1, CachedContent.Generations);
            Assert.Equal(2, CachedContent.Initializations);

            var modified = File.GetLastWriteTimeUtc(path);
            File.WriteAllBytes(path, [3, 2, 1]);
            File.SetLastWriteTimeUtc(path, modified);
            using var changed = (await reopened.GetContentAsync(path)).Thumbnail;
            Assert.Equal(2, CachedContent.Generations);

            CachedContent.Recipe = "2";
            using var recipeChanged = (await reopened.GetContentAsync(path)).Thumbnail;
            Assert.Equal(3, CachedContent.Generations);
        });
    }

    [Fact]
    public async Task Cache_ReportsCorruptionAndWriteFailuresWithoutLosingPreview()
    {
        await Run(async directory =>
        {
            CachedContent.Generations = 0;
            var path = Path.Combine(directory, "asset.test");
            File.WriteAllBytes(path, [1]);
            var messages = new List<string>();
            var provider = Provider(directory, messages.Add);
            provider.AddSupportedContentType<CachedContent>("test");
            using var first = (await provider.GetContentAsync(path)).Thumbnail;
            var cachePath = Directory.GetFiles(Path.Combine(directory, "cache"), "*.png").Single();
            File.WriteAllText(cachePath, "not an image");
            using var regenerated = (await provider.GetContentAsync(path)).Thumbnail;
            Assert.Equal(2, CachedContent.Generations);
            Assert.Contains(messages, message => message.Contains("regenerating"));
            using var repaired = new Bitmap(cachePath);
            Assert.Equal(first.PixelSize, repaired.PixelSize);

            File.Delete(cachePath);
            Directory.Delete(Path.Combine(directory, "cache"));
            File.WriteAllText(Path.Combine(directory, "cache"), "blocks directory creation");
            using var uncached = (await provider.GetContentAsync(path)).Thumbnail;
            Assert.NotNull(uncached);
            Assert.Contains(messages, message => message.Contains("Could not cache thumbnail"));
        });
    }

    [Fact]
    public async Task UncachedAndLegacyContent_PreserveGenerationBehavior()
    {
        await Run(async directory =>
        {
            CachedContent.Generations = 0;
            var path = Path.Combine(directory, "asset.test");
            File.WriteAllBytes(path, [1]);
            var provider = Provider(directory);
            provider.AddSupportedContentType<UncachedContent>("test");
            using var first = (await provider.GetContentAsync(path)).Thumbnail;
            using var second = (await provider.GetContentAsync(path)).Thumbnail;
            Assert.Equal(2, CachedContent.Generations);
            Assert.False(Directory.Exists(Path.Combine(directory, "cache")));

            provider.RemoveSupportedContentType<UncachedContent>("test");
            provider.AddSupportedContentType<LegacyContent>("test");
            using var legacy = (await provider.GetContentAsync(path)).Thumbnail;
            Assert.Equal(new PixelSize(12, 8), legacy.PixelSize);
        });
    }

    [Fact]
    public async Task Font_RendersVisibleSampleAndRejectsInvalidFont()
    {
        await Run(async directory =>
        {
            var path = Path.Combine(directory, "sample.ttf");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Mock", "Content", "Lato-Black.ttf"), path);
            var provider = Provider(directory);
            provider.AddSupportedContentType<FontContent>("ttf");
            var content = await provider.GetContentAsync(path);
            using var thumbnail = content.Thumbnail;
            Assert.Equal(new PixelSize(400, 240), thumbnail.PixelSize);
            var tooltip = Assert.IsType<StackPanel>(content.CreateToolTip());
            var preview = Assert.IsType<Image>(tooltip.Children[0]);
            Assert.Same(thumbnail, preview.Source);
            foreach (var availableWidth in new[] { tooltip.MaxWidth, 200 })
            {
                var expectedWidth = availableWidth;
                var expectedHeight = expectedWidth * thumbnail.Size.Height / thumbnail.Size.Width;
                preview.Measure(new Size(availableWidth, double.PositiveInfinity));
                preview.Arrange(new Rect(0, 0, availableWidth, preview.DesiredSize.Height));
                Assert.Equal(expectedWidth, preview.DesiredSize.Width);
                Assert.Equal(expectedHeight, preview.DesiredSize.Height);
                Assert.True(preview.Bounds.Width <= availableWidth);
                Assert.Equal(expectedHeight, preview.Bounds.Height);
            }
            var metadata = tooltip.Children.OfType<Grid>().Single().Children.OfType<TextBlock>().Select(block => block.Text);
            Assert.Contains("sample.ttf", metadata);
            var stride = thumbnail.PixelSize.Width * 4;
            var buffer = Marshal.AllocHGlobal(stride * thumbnail.PixelSize.Height);
            try
            {
                thumbnail.CopyPixels(new PixelRect(thumbnail.PixelSize), buffer, stride * thumbnail.PixelSize.Height, stride);
                var pixels = new byte[stride * thumbnail.PixelSize.Height];
                Marshal.Copy(buffer, pixels, 0, pixels.Length);
                Assert.True(Enumerable.Range(0, pixels.Length / 4).Count(index => pixels[index * 4] > 200) > 500);
                Assert.True(Enumerable.Range(0, pixels.Length / 4).Count(index => pixels[index * 4] < 100) > 500);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            File.WriteAllBytes(path, [1, 2, 3]);
            await Assert.ThrowsAsync<InvalidDataException>(() => provider.GetContentAsync(path));
        });
    }

    [Theory]
    [InlineData(1200, 600, 400, 200)]
    [InlineData(600, 1200, 150, 300)]
    [InlineData(12, 8, 12, 8)]
    public async Task Texture_BoundsPreviewAndPreservesOriginalMetadata(int width, int height, int previewWidth, int previewHeight)
    {
        await Run(async directory =>
        {
            var path = Path.Combine(directory, "image.png");
            using (var original = new RenderTargetBitmap(new PixelSize(width, height)))
                original.Save(path, PngBitmapEncoderOptions.Default);
            var provider = Provider(directory);
            provider.AddSupportedContentType<Texture2dContent>("png");
            var content = await provider.GetContentAsync(path);
            using var thumbnail = content.Thumbnail;
            Assert.Equal(new PixelSize(previewWidth, previewHeight), thumbnail.PixelSize);
            var tooltip = Assert.IsType<StackPanel>(content.CreateToolTip());
            var values = tooltip.Children.OfType<Grid>().Single().Children.OfType<TextBlock>().Select(block => block.Text);
            Assert.Contains($"{width} x {height} px", values);
        });
    }

    private static IContentProvider Provider(string directory, Action<string> log = null)
    {
        var type = typeof(Content).Assembly.GetType("TypeD.Models.Providers.ContentProvider", throwOnError: true);
        return (IContentProvider)Activator.CreateInstance(type, Path.Combine(directory, "cache"), log ?? (_ => { }));
    }

    private static async Task Run(Func<string, Task> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"TypeDThumbnailTest-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
            await session.Dispatch(async () =>
            {
                await action(directory);
                return true;
            }, CancellationToken.None);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    public class CachedContent : Content
    {
        public static int Generations;
        public static int Initializations;
        public static string Recipe = "1";
        public override bool CacheThumbnail => true;
        public override string ThumbnailCacheKey => Recipe;
        public override void Initialize() => Initializations++;
        public override async Task<Bitmap> CreateThumbnailAsync()
        {
            Generations++;
            return await Dispatcher.UIThread.InvokeAsync(() => (Bitmap)new RenderTargetBitmap(new PixelSize(12, 8)));
        }
    }

    public class UncachedContent : CachedContent
    {
        public override bool CacheThumbnail => false;
    }

    public class LegacyContent : Content
    {
        public override void Initialize() => Thumbnail = new WriteableBitmap(new PixelSize(12, 8), new Vector(96, 96));
    }
}
