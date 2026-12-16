using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Theme;

namespace CheeseBoard.App;

public sealed partial class App : Application
{
    /// <summary>The app's composition (<see cref="Program.Main"/>); null in the previewer and in tests.</summary>
    internal static AppMain? Services { get; set; }

    /// <summary>The file the app was started with, or null.</summary>
    internal static string? FileToOpen { get; set; }

    /// <summary>The suite theme: palette resources, the Dark / Light / High contrast switch, the app's accent.</summary>
    public CheeseTheme Themes { get; private set; } = null!;

    /// <summary>The suite accent (ADR 0017): read colours from <see cref="Tokens"/> with it.</summary>
    public const SuiteAccent Accent = SuiteAccent.Teal;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Themes = new CheeseTheme(this, Accent, Services?.Settings.Settings.Theme);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Services is { } services)
        {
            desktop.MainWindow = new MainWindow(services, new MainViewModel(services, Themes));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
