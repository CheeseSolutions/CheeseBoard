using Microsoft.Extensions.Logging;

namespace CheeseBoard.App;

/// <summary>
/// The app's composition: folders, log, settings and the updater (CheeseHub ADR 0016), made before the UI starts.
/// </summary>
internal sealed partial class AppMain : IDisposable
{
    private readonly ILoggerFactory _logs;
    private readonly ILogger _log;

    private AppMain(AppPaths paths, ILoggerFactory logs, JsonSettingsStore<Settings> settings, UpdateFlow updates)
    {
        Paths = paths;
        _logs = logs;
        _log = logs.CreateLogger("CheeseBoard");
        Settings = settings;
        Updates = updates;
    }

    /// <summary>
    /// Who the app is, for the updater: the identity CheeseSolutions.Sdk generates (<see cref="CheeseApp"/>, from
    /// CheeseAppName and the build's version).
    /// </summary>
    public static UpdaterOptions UpdaterOptions { get; } = new(CheeseApp.Name, CheeseApp.Repository, CheeseApp.Version)
    {
        HowToUpdate = "This copy of CheeseBoard is updated by its package manager; the AppImage and the Windows and macOS installs update themselves.",
    };

    public AppPaths Paths { get; }

    public JsonSettingsStore<Settings> Settings { get; }

    /// <summary>The update banner's logic: check at start, download, restart, skip, What's new.</summary>
    public UpdateFlow Updates { get; }


    /// <param name="paths">The app's folders; <c>CHEESEBOARD_HOME</c> moves them all (tests do).</param>
    /// <param name="updates">Replaces this copy's updater (tests).</param>
    public static AppMain Start(AppPaths paths, IUpdateService? updates = null)
    {
        var logs = AppLog.Create(CheeseApp.Name, paths.Logs);
        var settings = JsonSettingsStore.Load(Path.Combine(paths.Config, "settings.json"), SettingsJson.Default.Settings);
        var service = updates ?? CheeseUpdates.Create(UpdaterOptions, settings.Settings.Updates.NightlyBuilds);
        var app = new AppMain(paths, logs, settings, new UpdateFlow(service, settings.Settings.Updates.Bind(() => settings.Save()), CheeseApp.Version));
        if (settings.LoadProblem is { } problem)
        {
            Log.SettingsReset(app._log, problem);
        }
        if (settings.IsNew)
        {
            settings.Save();
        }
        Log.Started(app._log, CheeseApp.Version, service.Mode);
        return app;
    }


    public void Dispose()
    {
        Settings.Save();
        _logs.Dispose();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "CheeseBoard {Version} started (updates: {Mode})")]
        public static partial void Started(ILogger log, string version, UpdateMode mode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Settings could not be read and start from the defaults: {Problem}")]
        public static partial void SettingsReset(ILogger log, string problem);

    }
}
