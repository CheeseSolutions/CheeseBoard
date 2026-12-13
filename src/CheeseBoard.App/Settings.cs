using System.Text.Json.Serialization;
using CheeseSolutions.Avalonia;

namespace CheeseBoard.App;

/// <summary>CheeseBoard's settings, one JSON file in the config folder (CheeseHub config-paths.md).</summary>
public sealed class Settings
{
    /// <summary>The file format, for later migrations.</summary>
    public int Version { get; set; } = 1;

    /// <summary>One of <c>CheeseTheme.Choices</c>: System, Light, Dark, High contrast.</summary>
    public string Theme { get; set; } = "System";

    /// <summary>The main window's last size, position and state (CheeseSolutions.Avalonia).</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>An AppImage not in the applications menu said so once, on start.</summary>
    public bool DesktopEntryHinted { get; set; }

    /// <summary>Recently opened or saved projects, newest first (<see cref="RecentFiles"/>).</summary>
    public List<string> RecentFiles { get; set; } = [];

    /// <summary>The updater's state (CheeseSolutions.Updater): checks on/off, skipped version, What's new, nightlies.</summary>
    public UpdateSettings Updates { get; set; } = new();
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
