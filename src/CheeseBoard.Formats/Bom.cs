using System.Text;
using CheeseBoard.Core.Documents;

namespace CheeseBoard.Formats;

/// <summary>A bill of materials as CSV: one row per part and value, with the quantity and the designators.</summary>
public sealed class BomExporter : IExporter
{
    public string Id => "bom";

    public string Name => "Bill of materials (CSV)";

    public string Extension => ".csv";

    public ExportResult Export(Project project)
    {
        var sb = new StringBuilder("Quantity,Designators,Value,Part,Category\n");
        var rows = project.Schematic.Components
            .GroupBy(c => (c.PartId, c.Value))
            .Select(g => (Group: g, Designators: g.Select(c => c.Designator).Order(DesignatorComparer.Instance).ToList()))
            .OrderBy(r => r.Designators[0], DesignatorComparer.Instance);
        foreach (var (group, designators) in rows)
        {
            var part = project.FindPart(group.Key.PartId);
            sb.Append(designators.Count).Append(',')
                .Append(Csv(string.Join(' ', designators))).Append(',')
                .Append(Csv(group.Key.Value)).Append(',')
                .Append(Csv(part?.Name ?? group.Key.PartId)).Append(',')
                .Append(Csv(part?.Category ?? "")).Append('\n');
        }
        return new(sb.ToString(), []);
    }

    /// <summary>A CSV field, quoted when it has to be (RFC 4180).</summary>
    internal static string Csv(string field) =>
        field.AsSpan().IndexOfAny(",\"\n\r") >= 0 ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : field;
}
