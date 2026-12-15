namespace CheeseBoard.Core.Persistence;

/// <summary>File names out of names people give.</summary>
public static class FileNames
{
    /// <summary>A name that works as a file's on every system: characters none may have become "-".</summary>
    /// <param name="name">The name given.</param>
    /// <param name="fallback">What to use if nothing is left of it.</param>
    public static string Clean(string name, string fallback)
    {
        var clean = string.Concat(name.Trim().Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c, StringComparison.Ordinal) ? '-' : c)).Trim('.', ' ');
        if (clean.Length > 80) clean = clean[..80].TrimEnd('.', ' ');
        // Windows keeps these names for devices, with any extension.
        var stem = clean.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]))) clean = "_" + clean;
        return clean.Length == 0 ? fallback : clean;
    }
}
