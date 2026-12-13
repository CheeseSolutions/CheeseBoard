using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(CheeseBoard.App.Tests.TestApp))]

namespace CheeseBoard.App.Tests;

/// <summary>
/// The real <see cref="App"/> (styles, theme) on Avalonia's headless platform; each test gets a fresh one. Skia renders
/// for real, so tests can capture frames (<c>CaptureRenderedFrame</c>).
/// </summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
