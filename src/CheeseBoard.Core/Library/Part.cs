using System.Collections.Immutable;
using System.Text.Json.Serialization;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Library;

/// <summary>
/// A library part: what a component in the schematic is an instance of. Projects embed a copy of every part they use,
/// so a file opens the same everywhere.
/// </summary>
/// <param name="Id">A unique, stable id, like <c>cheeseboard:resistor</c>; parametric parts encode their parameters.</param>
/// <param name="Name">A human readable name.</param>
/// <param name="Category">A category for browsing the library ("Passives/Resistors").</param>
/// <param name="ReferencePrefix">The designator prefix (R, C, Q, U, V for tubes, ...).</param>
/// <param name="Symbol">The schematic symbol.</param>
/// <param name="ValueUnit">The unit of the value (Ω for resistors), or <see cref="Unit.None"/> for a part number.</param>
/// <param name="DefaultValue">The value a new component gets.</param>
public sealed record Part(
    string Id,
    string Name,
    string Category,
    string ReferencePrefix,
    Symbol Symbol,
    Unit ValueUnit = Unit.None,
    string DefaultValue = "")
{
    /// <summary>Search keywords.</summary>
    public ImmutableArray<string> Keywords { get; init; } = [];

    /// <summary>A short description.</summary>
    public string Description { get; init; } = "";

    /// <summary>How the part is simulated and exported to SPICE, or null if it is not.</summary>
    public SpiceModel? Spice { get; init; }

    /// <summary>The footprint it gets on a grid board (an id for <see cref="Layouts.Footprints.Find"/>), or null for one guessed from the part.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Footprint { get; init; }

    /// <summary>
    /// The C# script that made the part, or null. What it drew is in the part itself, so the script runs only to change the
    /// part, and to simulate one whose <see cref="SpiceKind"/> is <see cref="SpiceKind.Behaviour"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Script { get; init; }
}
