using CheeseBoard.Core.Documents;

namespace CheeseBoard.Core.Persistence;

/// <summary>The user's snippets: a folder of project files, one per snippet, named after it.</summary>
public sealed class SnippetFolder(string path)
{
    public const string FolderName = "snippets";

    public string Path { get; } = path;

    /// <summary>The snippets by name. Files that cannot be read are left alone and named in <paramref name="problems"/>.</summary>
    public IReadOnlyList<(string File, Project Snippet)> Load(out IReadOnlyList<string> problems)
    {
        var (found, bad) = (new List<(string, Project)>(), new List<string>());
        problems = bad;
        if (!Directory.Exists(Path)) return found;
        foreach (var file in Directory.EnumerateFiles(Path, "*" + ProjectFile.Extension).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                // The file's name is the snippet's: it can be renamed there.
                found.Add((file, ProjectFile.Load(file) with { Name = System.IO.Path.GetFileNameWithoutExtension(file) }));
            }
            catch (Exception e) when (e is ProjectFileException or IOException or UnauthorizedAccessException)
            {
                bad.Add($"{System.IO.Path.GetFileName(file)}: {e.Message}");
            }
        }
        return found;
    }

    /// <summary>The file a snippet of this name has; characters no file name may have become "-".</summary>
    public string FileOf(string name)
    {
        var clean = string.Concat(name.Trim().Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c, StringComparison.Ordinal) ? '-' : c)).Trim('.', ' ');
        if (clean.Length > 80) clean = clean[..80].TrimEnd('.', ' ');
        // Windows keeps these names for devices, with any extension.
        var stem = clean.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]))) clean = "_" + clean;
        return System.IO.Path.Combine(Path, (clean.Length == 0 ? "Snippet" : clean) + ProjectFile.Extension);
    }

    /// <summary>Saves a snippet under its name, over one of the same name.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public void Save(Project snippet, string appVersion)
    {
        Directory.CreateDirectory(Path);
        ProjectFile.Save(snippet, FileOf(snippet.Name), appVersion);
    }
}
