using System.Collections.Immutable;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Formats;

/// <summary>A project made from another program's file, and what did not come over as it was.</summary>
public sealed record SchematicImport(Project Project, ImmutableArray<string> Warnings);

/// <summary>Reads other programs' circuits as projects.</summary>
public static class SchematicImports
{
    /// <summary>The files that can be read, as patterns.</summary>
    public static ImmutableArray<string> Patterns { get; } = ["*.asc", "*.net"];

    /// <summary>Whether a file is one to import, by its extension.</summary>
    public static bool Handles(string path) => Path.GetExtension(path).ToLowerInvariant() is ".asc" or ".net";

    /// <summary>Reads an LTspice schematic or a KiCad netlist.</summary>
    /// <param name="path">The file.</param>
    /// <param name="parts">The user's own parts: a KiCad symbol among them is used for its components.</param>
    /// <exception cref="FormatException">It is not such a file.</exception>
    /// <exception cref="IOException">It cannot be read.</exception>
    public static SchematicImport Read(string path, IReadOnlyList<Part>? parts = null)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (string.Equals(Path.GetExtension(path), ".asc", StringComparison.OrdinalIgnoreCase)) return LtspiceSchematic.Read(LtspiceSchematic.Decode(File.ReadAllBytes(path)), name, new LtspiceFiles(Path.GetDirectoryName(Path.GetFullPath(path))));
        var text = File.ReadAllText(path);
        if (!KiCadNetlist.CanRead(text)) throw new FormatException("it is not a KiCad netlist (File > Export > Netlist in KiCad's schematic editor writes one)");
        return KiCadNetlistImport.Read(text, name, parts ?? []);
    }
}
