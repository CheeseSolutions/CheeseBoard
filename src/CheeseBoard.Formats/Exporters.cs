using System.Collections.Immutable;
using CheeseBoard.Core.Documents;

namespace CheeseBoard.Formats;

/// <summary>What an export produced: the file's text and what could not be exported faithfully.</summary>
public sealed record ExportResult(string Text, ImmutableArray<string> Warnings);

/// <summary>Writes a project in another format.</summary>
public interface IExporter
{
    /// <summary>A short name for menus and the command line (spice, kicad, bom).</summary>
    string Id { get; }

    /// <summary>A name for people.</summary>
    string Name { get; }

    /// <summary>The file extension, with the dot.</summary>
    string Extension { get; }

    ExportResult Export(Project project);
}

/// <summary>The exporters CheeseBoard has.</summary>
public static class Exporters
{
    public static ImmutableArray<IExporter> All { get; } = [new SpiceNetlistExporter(), new KiCadNetlistExporter(), new BomExporter()];

    /// <summary>An exporter by id, or null.</summary>
    public static IExporter? Find(string id) => All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
}
