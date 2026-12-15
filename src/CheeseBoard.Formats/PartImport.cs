using System.Collections.Immutable;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Formats;

/// <summary>What was read from library files: parts, footprints, and what could not be taken over as it was.</summary>
/// <param name="Footprints">Footprint ids (<see cref="CustomFootprint"/>).</param>
public sealed record PartImport(ImmutableArray<Part> Parts, ImmutableArray<string> Footprints, ImmutableArray<string> Notes)
{
    /// <summary>The kinds of files there are importers for, as patterns.</summary>
    public static ImmutableArray<string> Patterns { get; } = ["*.kicad_sym", "*.kicad_mod", "*.lib", "*.mod", "*.sub", "*.subckt", "*.cir", "*.txt"];

    /// <summary>
    /// Reads library files, by extension: KiCad symbols and footprints, anything else as SPICE models. A symbol whose
    /// footprint is among the files gets it.
    /// </summary>
    /// <exception cref="IOException">A file cannot be read.</exception>
    public static PartImport Read(IEnumerable<string> paths)
    {
        var parts = ImmutableArray.CreateBuilder<Part>();
        var footprints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var notes = ImmutableArray.CreateBuilder<string>();
        foreach (var path in paths)
        {
            var file = Path.GetFileName(path);
            try
            {
                var text = File.ReadAllText(path);
                switch (Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".kicad_sym":
                        parts.AddRange(KiCadLibrary.ReadSymbols(text, Path.GetFileNameWithoutExtension(path), notes));
                        break;
                    case ".kicad_mod":
                        if (KiCadLibrary.ReadFootprint(text, notes) is { } footprint) footprints[footprint.Name] = footprint.Id;
                        break;
                    default:
                        parts.AddRange(SpiceLibrary.ReadParts(text, notes));
                        break;
                }
            }
            catch (FormatException e)
            {
                notes.Add($"{file} could not be read: {e.Message}");
            }
        }
        // "Package_TO_SOT_THT:TO-92_Inline": the library's name does not matter.
        var linked = parts.Select(p => p.Footprint is { } wanted ? p with { Footprint = footprints.GetValueOrDefault(wanted[(wanted.IndexOf(':', StringComparison.Ordinal) + 1)..]) } : p);
        return new([.. linked.DistinctBy(p => p.Id)], [.. footprints.Values], notes.ToImmutable());
    }
}
