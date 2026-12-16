using System.Collections.Immutable;
using System.Text.Json.Serialization;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;

namespace CheeseBoard.Core.Persistence;

/// <summary>The manifest of a <c>.cheeseboard</c> file.</summary>
/// <param name="Format">Always <see cref="ProjectFile.FormatName"/>.</param>
/// <param name="Version">The schema version the file was written with.</param>
/// <param name="App">The version of the app that wrote it, for diagnostics.</param>
/// <param name="Name">The project name.</param>
internal sealed record Manifest(string Format, int Version, string App, string Name)
{
    /// <summary>The layouts' ids in tab order: each is in <c>layouts/&lt;id&gt;.json</c>.</summary>
    public ImmutableArray<ElementId> Layouts { get; init; } = [];
}

/// <summary>The source-generated JSON contract of the native file format (no reflection).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    WriteIndented = true,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    Converters = [typeof(PointConverter), typeof(RectConverter), typeof(ComponentIdConverter), typeof(ElementIdConverter)])]
[JsonSerializable(typeof(Manifest))]
[JsonSerializable(typeof(UserLibrary))]
[JsonSerializable(typeof(Editing.ClipboardData))]
[JsonSerializable(typeof(Schematic))]
[JsonSerializable(typeof(ImmutableArray<Part>))]
[JsonSerializable(typeof(Layouts.Layout))]
internal sealed partial class ProjectJsonContext : JsonSerializerContext;
