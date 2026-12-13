using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Persistence;

/// <summary>
/// The native file format, <c>.cheeseboard</c>: a zip of JSON. <c>manifest.json</c> (format, schema version, app
/// version, name, layout order), <c>library.json</c> (every part the project uses), <c>schematic.json</c> and
/// <c>layouts/&lt;id&gt;.json</c> per layout. Older schema versions
/// are migrated on load (<see cref="Migrations"/>); a newer one is refused rather than half-read.
/// </summary>
public static class ProjectFile
{
    /// <summary>The <c>format</c> value of the manifest.</summary>
    public const string FormatName = "cheeseboard";

    /// <summary>The file extension, with the dot.</summary>
    public const string Extension = ".cheeseboard";

    /// <summary>The schema version this build writes.</summary>
    public const int CurrentVersion = 2;

    private const string ManifestEntry = "manifest.json";
    private const string LibraryEntry = "library.json";
    private const string SchematicEntry = "schematic.json";

    private const string LayoutFolder = "layouts/";

    /// <summary>
    /// The migrations: entry <c>i</c> turns a version <c>i + 1</c> file into version <c>i + 2</c>, on the parsed JSON of
    /// its entries (by entry name). Each version bump adds one, with sample files of the old version in the tests.
    /// </summary>
    internal static IReadOnlyList<Action<Dictionary<string, JsonNode?>>> Migrations { get; } =
    [
        // 1 → 2: layouts arrived; a version 1 file has none, so nothing changes.
        _ => { },
    ];

    /// <summary>Writes a project to a stream.</summary>
    public static void Save(Project project, Stream stream, string appVersion)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        Write(zip, ManifestEntry, new Manifest(FormatName, CurrentVersion, appVersion, project.Name) { Layouts = [.. project.Layouts.Select(l => l.Id)] },
            ProjectJsonContext.Default.Manifest);
        Write(zip, LibraryEntry, project.Library, ProjectJsonContext.Default.ImmutableArrayPart);
        Write(zip, SchematicEntry, project.Schematic, ProjectJsonContext.Default.Schematic);
        var components = project.Schematic.Components.Select(c => c.Id).ToHashSet();
        foreach (var layout in project.Layouts)
        {
            // Parts whose component left the schematic leave the layout too.
            Write(zip, LayoutFolder + layout.Id.Value.ToString("N") + ".json", layout with { Parts = layout.Parts.RemoveAll(p => !components.Contains(p.Component)) },
                ProjectJsonContext.Default.Layout);
        }
    }

    /// <summary>
    /// Writes a project to a file without ever leaving a half-written file: it writes a temporary file next to the
    /// target, flushes it to disk, then renames it over the target.
    /// </summary>
    public static void Save(Project project, string path, string appVersion)
    {
        var full = Path.GetFullPath(path);
        var temp = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Save(project, stream, appVersion);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, full, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>Reads a project from a file.</summary>
    /// <exception cref="ProjectFileException">The file is damaged, not a CheeseBoard project, or too new.</exception>
    public static Project Load(string path)
    {
        using var stream = File.OpenRead(path);
        return Load(stream);
    }

    /// <summary>Reads a project from a stream.</summary>
    /// <exception cref="ProjectFileException">The data is damaged, not a CheeseBoard project, or too new.</exception>
    public static Project Load(Stream stream)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var entries = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.EndsWith(".json", StringComparison.Ordinal)) continue;
                using var s = entry.Open();
                entries[entry.FullName] = JsonNode.Parse(s);
            }
            if (!entries.TryGetValue(ManifestEntry, out var manifestNode) || manifestNode?["format"]?.GetValue<string>() != FormatName)
            {
                throw new ProjectFileException("This is not a CheeseBoard project.");
            }
            var version = manifestNode["version"]?.GetValue<int>() ?? 0;
            if (version > CurrentVersion)
            {
                throw new ProjectFileException($"This project was saved by a newer CheeseBoard (file version {version}); update CheeseBoard to open it.");
            }
            if (version < 1) throw new ProjectFileException($"Unknown file version {version}.");
            for (var v = version; v < CurrentVersion; ++v)
            {
                Migrations[v - 1](entries);
            }
            var manifest = Read(entries, ManifestEntry, ProjectJsonContext.Default.Manifest);
            var library = Read(entries, LibraryEntry, ProjectJsonContext.Default.ImmutableArrayPart);
            var schematic = Read(entries, SchematicEntry, ProjectJsonContext.Default.Schematic);
            var layouts = manifest.Layouts.Select(id => Read(entries, LayoutFolder + id.Value.ToString("N") + ".json", ProjectJsonContext.Default.Layout));
            return Validate(new Project(manifest.Name, library, schematic) { Layouts = [.. layouts] });
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or InvalidOperationException or FormatException)
        {
            throw new ProjectFileException("The project file is damaged: " + e.Message, e);
        }
    }

    private static void Write<T>(ZipArchive zip, string name, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var s = entry.Open();
        JsonSerializer.Serialize(s, value, type);
    }

    private static T Read<T>(Dictionary<string, JsonNode?> entries, string name, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        if (!entries.TryGetValue(name, out var node) || node is null) throw new ProjectFileException($"The project file is missing {name}.");
        return node.Deserialize(type) ?? throw new ProjectFileException($"The project file has an empty {name}.");
    }

    /// <summary>Checks what JSON cannot: unique ids, and that every component's part is in the library.</summary>
    private static Project Validate(Project project)
    {
        var parts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in project.Library)
        {
            if (!parts.Add(part.Id)) throw new ProjectFileException($"The project file has the part '{part.Id}' twice.");
        }
        var ids = new HashSet<Guid>();
        var s = project.Schematic;
        foreach (var c in s.Components)
        {
            if (!parts.Contains(c.PartId)) throw new ProjectFileException($"{c.Designator} uses the part '{c.PartId}', which the file does not contain.");
            if (!ids.Add(c.Id.Value)) throw new ProjectFileException($"The project file has the id {c.Id} twice.");
        }
        foreach (var id in s.Wires.Select(w => w.Id).Concat(s.Labels.Select(l => l.Id)).Concat(s.Ports.Select(p => p.Id))
            .Concat(project.Layouts.Select(l => l.Id)).Concat(project.Layouts.SelectMany(l => l.Wires.Select(w => w.Id))))
        {
            if (!ids.Add(id.Value)) throw new ProjectFileException($"The project file has the id {id} twice.");
        }
        foreach (var layout in project.Layouts)
        {
            if (layout.Parts.Select(p => p.Component).Distinct().Count() != layout.Parts.Length)
            {
                throw new ProjectFileException($"The layout {layout.Name} lists a part twice.");
            }
        }
        return project;
    }

}
