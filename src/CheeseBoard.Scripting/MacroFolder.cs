namespace CheeseBoard.Scripting;

/// <summary>The user's macros: a folder of <c>.csx</c> files, each named after its macro.</summary>
public sealed class MacroFolder(string path)
{
    public const string FolderName = "scripts";

    public const string Extension = ".csx";

    public string Path { get; } = path;

    /// <summary>The macros' files by name.</summary>
    public IReadOnlyList<string> Files() =>
        Directory.Exists(Path) ? [.. Directory.EnumerateFiles(Path, "*" + Extension).Order(StringComparer.OrdinalIgnoreCase)] : [];

    /// <summary>The file a macro of this name has; characters no file name may have become "-".</summary>
    public string FileOf(string name) => System.IO.Path.Combine(Path, Core.Persistence.FileNames.Clean(name, "Macro") + Extension);

    /// <summary>Saves a macro and returns its file.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public string Save(string name, string code)
    {
        Directory.CreateDirectory(Path);
        var file = FileOf(name);
        // The old one stays whole if writing fails.
        var written = file + ".tmp";
        File.WriteAllText(written, code);
        File.Move(written, file, overwrite: true);
        return file;
    }
}
