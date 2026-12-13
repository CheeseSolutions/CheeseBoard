using System.Text.Json;
using System.Text.Json.Serialization;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Persistence;

namespace CheeseBoard.App;

/// <summary>
/// Autosave and crash recovery. While a document has unsaved changes, it is written now and then to
/// <c>&lt;data&gt;/autosave/&lt;session&gt;.cheeseboard</c> with a small JSON file saying where it came from. The session holds
/// a lock file open; when the document is saved or the app closes, the files go. Files whose lock nobody holds were left
/// by a session that crashed: <see cref="FindOrphans"/> offers them for recovery. A second window's files are locked, so
/// they are never offered while it runs.
/// </summary>
public sealed class Autosave(string folder) : IDisposable
{
    private readonly string _id = Guid.NewGuid().ToString("N");
    private FileStream? _lock;

    public string Folder { get; } = folder;

    private string ProjectPath => Path.Combine(Folder, _id + ProjectFile.Extension);

    private string InfoPath => Path.Combine(Folder, _id + ".json");

    private string LockPath => Path.Combine(Folder, _id + ".lock");

    /// <summary>Whether this session has an autosave on disk.</summary>
    public bool HasCopy => File.Exists(ProjectPath);

    /// <summary>Writes the document (atomically) and where it was opened from.</summary>
    public void Write(Project project, string? originalPath, string appVersion)
    {
        Directory.CreateDirectory(Folder);
        _lock ??= new FileStream(LockPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        ProjectFile.Save(project, ProjectPath, appVersion);
        File.WriteAllText(InfoPath, JsonSerializer.Serialize(new AutosaveInfo(project.Name, originalPath, DateTimeOffset.Now), AutosaveJson.Default.AutosaveInfo));
    }

    /// <summary>Removes this session's autosave (the document was saved, or is gone).</summary>
    public void Clear()
    {
        if (_lock is null && !Directory.Exists(Folder)) return;
        File.Delete(ProjectPath);
        File.Delete(InfoPath);
        _lock?.Dispose();
        _lock = null;
        File.Delete(LockPath);
    }

    public void Dispose() => Clear();

    /// <summary>Autosaves that crashed sessions left behind, newest first.</summary>
    public static IReadOnlyList<Recovery> FindOrphans(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var found = new List<Recovery>();
        foreach (var info in Directory.EnumerateFiles(folder, "*.json"))
        {
            var id = Path.GetFileNameWithoutExtension(info);
            var project = Path.Combine(folder, id + ProjectFile.Extension);
            if (!File.Exists(project) || IsLocked(Path.Combine(folder, id + ".lock"))) continue;
            try
            {
                if (JsonSerializer.Deserialize(File.ReadAllText(info), AutosaveJson.Default.AutosaveInfo) is { } data)
                {
                    found.Add(new Recovery(folder, id, data));
                }
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                // A half-written info file: the project may still be readable, but without a name or origin.
                found.Add(new Recovery(folder, id, new AutosaveInfo("Untitled", null, File.GetLastWriteTime(project))));
            }
        }
        return [.. found.OrderByDescending(r => r.Info.SavedAt)];
    }

    private static bool IsLocked(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }
}

/// <summary>What an autosave is of: the project name, the file it was opened from (or null), when it was written.</summary>
public sealed record AutosaveInfo(string Name, string? OriginalPath, DateTimeOffset SavedAt);

/// <summary>An autosave left by a crashed session.</summary>
public sealed record Recovery(string Folder, string Id, AutosaveInfo Info)
{
    public Project Load() => ProjectFile.Load(Path.Combine(Folder, Id + ProjectFile.Extension));

    public void Delete()
    {
        foreach (var ext in (string[])[ProjectFile.Extension, ".json", ".lock"]) File.Delete(Path.Combine(Folder, Id + ext));
    }
}

[JsonSerializable(typeof(AutosaveInfo))]
internal sealed partial class AutosaveJson : JsonSerializerContext;
