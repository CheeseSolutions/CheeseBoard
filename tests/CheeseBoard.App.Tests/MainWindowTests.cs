using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Avalonia.Updates;

namespace CheeseBoard.App.Tests;

/// <summary>The main window headless, in a temporary home folder (never the user's settings).</summary>
public sealed class MainWindowTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    private AppPaths Paths => new(Path.Combine(_home, "config"), Path.Combine(_home, "data"), Path.Combine(_home, "cache"), Path.Combine(_home, "logs"));

    private static App CurrentApp => (App)Application.Current!;

    [AvaloniaFact]
    public void Opens_with_the_schematic_editor_and_no_update_banner()
    {
        using var app = AppMain.Start(Paths, new NoUpdateService());
        var window = new MainWindow(app, new MainViewModel(app, CurrentApp.Themes));
        window.Show();

        Assert.NotNull(window.FindControl<CheeseBoard.App.Schematic.SchematicCanvas>("Canvas"));
        Assert.False(window.GetVisualDescendants().OfType<UpdateBanner>().Single().IsVisible);
        Assert.False(window.FindControl<Border>("SettingsPanel")!.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Keeps_the_theme_and_the_window_placement()
    {
        using (var app = AppMain.Start(Paths, new NoUpdateService()))
        {
            var viewModel = new MainViewModel(app, CurrentApp.Themes);
            var window = new MainWindow(app, viewModel);
            window.Show();
            viewModel.SettingsOpen = true;
            Assert.True(window.FindControl<Border>("SettingsPanel")!.IsVisible);

            viewModel.SelectedTheme = "Light";
            Assert.Equal("Light", CurrentApp.Themes.Choice);
            window.Close();
        }

        using var again = AppMain.Start(Paths, new NoUpdateService());
        Assert.Equal("Light", again.Settings.Settings.Theme);
        Assert.NotNull(again.Settings.Settings.Window);
    }

    [AvaloniaFact]
    public async Task A_found_update_shows_the_banner_and_skip_is_kept()
    {
        var service = new CannedUpdateService(latest: new AvailableUpdate("99.0.0", "- New things", "https://example.invalid/99.0.0"));
        using (var app = AppMain.Start(Paths, service))
        {
            var viewModel = new MainViewModel(app, CurrentApp.Themes);
            await viewModel.Updates.CheckOnStartAsync();
            Assert.True(viewModel.Updates.ShowBanner);
            Assert.Equal(["check"], service.Calls);
            app.Updates.Skip(viewModel.Updates.Available!);
        }

        using var again = AppMain.Start(Paths, new NoUpdateService());
        Assert.Equal("99.0.0", again.Settings.Settings.Updates.SkippedVersion);
    }

    [AvaloniaFact]
    public void The_sdk_embeds_the_app_icon()
    {
        // The PNG's IHDR (the headless platform does not decode images): 512 px wide.
        using var icon = AppIcon.Open("CheeseBoard");
        var header = new byte[24];
        icon.ReadExactly(header);
        Assert.Equal(512, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16)));
    }

    public void Dispose() => Directory.Delete(_home, recursive: true);
}
