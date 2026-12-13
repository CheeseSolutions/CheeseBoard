namespace CheeseBoard.App;

/// <summary>The recently opened and saved projects, newest first, kept in the settings.</summary>
/// <param name="paths">The list in the settings, changed in place.</param>
/// <param name="save">Saves the settings after a change.</param>
public sealed class RecentFiles(List<string> paths, Action save)
{
    public const int Max = 10;

    /// <summary>A list that is not saved anywhere (tests, previews).</summary>
    public static RecentFiles InMemory() => new([], () => { });

    public IReadOnlyList<string> Paths => paths;

    private static StringComparison Comparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>Puts a file at the top (moving it if it is there already) and drops the oldest past <see cref="Max"/>.</summary>
    public void Add(string path)
    {
        var full = Path.GetFullPath(path);
        paths.RemoveAll(p => string.Equals(p, full, Comparison));
        paths.Insert(0, full);
        if (paths.Count > Max) paths.RemoveRange(Max, paths.Count - Max);
        save();
    }

    /// <summary>Forgets a file (it was moved or deleted).</summary>
    public void Remove(string path)
    {
        if (paths.RemoveAll(p => string.Equals(p, path, Comparison)) > 0) save();
    }

    public void Clear()
    {
        paths.Clear();
        save();
    }
}
