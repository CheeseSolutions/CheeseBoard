using System.ComponentModel;
using System.Runtime.CompilerServices;
using CheeseBoard.App.Schematic;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Scripting;
using CheeseSolutions.Avalonia;
using CheeseSolutions.Avalonia.Updates;
using CheeseSolutions.Platform;

namespace CheeseBoard.App;

/// <summary>The main window's state: the settings panel, the update banner and the app's notices.</summary>
internal sealed class MainViewModel : INotifyPropertyChanged, IUpdateHost
{
    private readonly AppMain _app;
    private readonly CheeseTheme _theme;
    private bool _settingsOpen;
    private string? _status;

    public MainViewModel(AppMain app, CheeseTheme theme)
    {
        _app = app;
        _theme = theme;
        Document = new(CheeseApp.Version, new UserLibraryFile(Path.Combine(app.Paths.Data, UserLibraryFile.FileName)),
            new SnippetFolder(Path.Combine(app.Paths.Data, SnippetFolder.FolderName)),
            new MacroFolder(Path.Combine(app.Paths.Data, MacroFolder.FolderName)), new ScriptTrust(Path.Combine(app.Paths.Data, ScriptTrust.FileName)))
        {
            Recent = new(app.Settings.Settings.RecentFiles, () => app.Settings.Save()),
            Autosave = new Autosave(AutosaveFolder(app.Paths)),
        };
        Document.Listen.Player = new Audio.SystemAudioPlayer(Path.Combine(app.Paths.Cache, "audio"));
        Updates = new UpdateBannerViewModel(AppMain.UpdaterOptions, app.Updates, this);
        MenuEntry = new DesktopEntryViewModel(LauncherEntry, typeof(MainViewModel).Assembly, Notify);
    }

    /// <summary>
    /// The AppImage's applications-menu entry (CheeseHub R30): the text is the metainfo's and the desktop file's, through
    /// the SDK's CheeseApp, so it matches the packages.
    /// </summary>
    public static DesktopEntryInfo LauncherEntry { get; } = new(
        CheeseApp.Id, CheeseApp.Id + ".desktop", CheeseApp.Name, CheeseApp.GenericName, CheeseApp.Summary, CheeseApp.Categories, CheeseApp.Keywords);

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; } = CheeseApp.Name;

    /// <summary>The open document: the schematic editor, the parts panel, the file.</summary>
    public DocumentViewModel Document { get; }

    /// <summary>Where autosaves go: the data folder (it moves with <c>CHEESEBOARD_HOME</c>).</summary>
    public static string AutosaveFolder(AppPaths paths) => Path.Combine(paths.Data, "autosave");

    public string VersionText { get; } = $"{CheeseApp.Name} {CheeseApp.Version}";

    /// <summary>The update banner, What's new and the update settings (CheeseSolutions.Avalonia).</summary>
    public UpdateBannerViewModel Updates { get; }

    /// <summary>"Add to applications menu" for an AppImage (CheeseSolutions.Avalonia); the settings panel offers it.</summary>
    public DesktopEntryViewModel MenuEntry { get; }

    /// <summary>On start: an AppImage that is not in the applications menu says so once.</summary>
    public void CheckMenuEntry()
    {
        if (!MenuEntry.Check() || _app.Settings.Settings.DesktopEntryHinted) return;
        _app.Settings.Settings.DesktopEntryHinted = true;
        _app.Settings.Save();
        Notify(MenuEntry.Prompt + " See Settings.");
    }

    public IReadOnlyList<string> ThemeChoices { get; } = CheeseTheme.Choices;

    public string SelectedTheme
    {
        get => _theme.Choice;
        set
        {
            if (value == _theme.Choice) return;
            _theme.Select(value);
            _app.Settings.Settings.Theme = _theme.Choice;
            _app.Settings.Save();
            Raise();
        }
    }

    /// <summary>Shows a theme while its entry is hovered; null goes back to the chosen one.</summary>
    public void PreviewTheme(string? choice) => _theme.Preview(choice);

    /// <summary>Raised on every step of a theme's fade: drawings that paint themselves redraw.</summary>
    public event Action? ThemeTick
    {
        add => _theme.Tick += value;
        remove => _theme.Tick -= value;
    }

    public bool SettingsOpen
    {
        get => _settingsOpen;
        set => Set(ref _settingsOpen, value);
    }

    /// <summary>Whether the parts library panel (left) is shown.</summary>
    public bool LibraryOpen
    {
        get => _libraryOpen;
        set => Set(ref _libraryOpen, value);
    }

    private bool _libraryOpen = true;

    /// <summary>Whether the properties panel (right) is shown.</summary>
    public bool PropertiesOpen
    {
        get => _propertiesOpen;
        set => Set(ref _propertiesOpen, value);
    }

    private bool _propertiesOpen = true;

    /// <summary>A short notice in the status bar (the updater's messages).</summary>
    public string? Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    /// <summary>Opens a web page; the window sets it (its launcher).</summary>
    public Func<string, Task>? OpenUrl { get; set; }

    public void Notify(string message) => Status = message;

    public Task OpenUrlAsync(string url) => OpenUrl?.Invoke(url) ?? Task.CompletedTask;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
    }

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
