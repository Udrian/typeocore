using Avalonia;
using Avalonia.Headless;

namespace TypeOCoreTest;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Application>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public static class AvaloniaTestSession
{
    public static async Task Run(Action action)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder));
        await session.Dispatch(action, CancellationToken.None);
    }
}
