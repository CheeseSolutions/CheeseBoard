using System.Text.Json;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Persistence;

/// <summary>
/// The user library's file, a JSON file in the data folder. Every change reads it again first, so two open windows do
/// not undo each other's. A damaged file is set aside, never overwritten.
/// </summary>
public sealed class UserLibraryFile(string path)
{
    public const string FileName = "library.json";

    public string Path { get; } = path;

    /// <summary>The library; empty if there is no file yet.</summary>
    /// <exception cref="ProjectFileException">The file is damaged.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public UserLibrary Load()
    {
        if (!File.Exists(Path)) return UserLibrary.Empty;
        try
        {
            using var stream = File.OpenRead(Path);
            var library = JsonSerializer.Deserialize(stream, ProjectJsonContext.Default.UserLibrary) ?? throw new JsonException("it is empty");
            return library.Parts.IsDefault || library.Footprints.IsDefault ? throw new JsonException("it is incomplete") : library;
        }
        catch (JsonException e)
        {
            throw new ProjectFileException($"The parts library {Path} is damaged: {e.Message}", e);
        }
    }

    /// <summary>Changes the library on disk and returns it.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public UserLibrary Update(Func<UserLibrary, UserLibrary> change)
    {
        UserLibrary library;
        try
        {
            library = Load();
        }
        catch (ProjectFileException)
        {
            File.Move(Path, $"{Path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);
            library = UserLibrary.Empty;
        }
        library = change(library);
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;
        Directory.CreateDirectory(folder);
        var temp = System.IO.Path.Combine(folder, $".{FileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, library, ProjectJsonContext.Default.UserLibrary);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, Path, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
        return library;
    }
}
