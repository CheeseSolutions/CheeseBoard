using Avalonia;
using CheeseSolutions.Avalonia.Desktop;

namespace CheeseBoard.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack's install, update and uninstall hooks run first: they start the app with special arguments and exit here.
        // Called here, not through CheeseUpdates.RunStartupHooks (same settings): `vpk pack` checks that Main calls
        // VelopackApp.Build().Run() and refuses a JIT build without it (AOT apps are not checked).
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        if (CliLauncher.IsCall(args)) return CliLauncher.Run(args, AppContext.BaseDirectory);

        using var services = AppMain.Start(AppPaths.For(CheeseApp.Name));
        App.Services = services;
        App.FileToOpen = args.FirstOrDefault(a => !a.StartsWith('-') && File.Exists(a)) is { } file ? Path.GetFullPath(file) : null;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the previewer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            // Launchers match windows to the desktop file by WM_CLASS / Wayland app id: the app id. nativeWayland: true
            // runs on Wayland itself where a compositor is (CheeseSolutions.Avalonia.Desktop).
            .UseCheeseDesktop(CheeseApp.Id)
            .LogToTrace();
}
