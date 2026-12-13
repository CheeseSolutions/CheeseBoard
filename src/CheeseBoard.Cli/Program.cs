using System.Reflection;
using CheeseBoard.Core.Checks;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Formats;

const string Usage = """
    usage: cheeseboard-cli <command> [arguments]

      info <file.cheeseboard>   the project's components and parts
      nets <file.cheeseboard>   the nets derived from the schematic, and unconnected pins
      check <file.cheeseboard>  the electrical rules check; exit code 1 on errors
      netlist <file.cheeseboard> [--format spice|kicad] [-o <out>]
                                a SPICE (default) or KiCad netlist, to the file or standard output
      bom <file.cheeseboard> [-o <out>]
                                the bill of materials as CSV
      --version                 the version
    """;

switch (args)
{
    case ["--version"]:
        Console.WriteLine(typeof(ProjectFile).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        return 0;
    case ["info", var path]:
        return Run(path, project =>
        {
            Console.WriteLine($"{project.Name}: {project.Schematic.Components.Length} components, {project.Library.Length} parts, {project.Schematic.Wires.Length} wires");
            foreach (var c in project.Schematic.Components)
            {
                Console.WriteLine($"  {c.Designator,-6} {c.Value,-12} {project.FindPart(c.PartId)?.Name}");
            }
        });
    case ["nets", var path]:
        return Run(path, project =>
        {
            var netlist = SchematicNetlist.Compute(project);
            string Pin(PinRef p) => $"{project.Schematic.Find(p.Component)?.Designator}-{p.Pin}";
            foreach (var net in netlist.Nets)
            {
                Console.WriteLine($"{net.Name}: {string.Join(' ', net.Pins.Select(Pin))}");
            }
            if (netlist.Unconnected.Length > 0) Console.WriteLine($"unconnected: {string.Join(' ', netlist.Unconnected.Select(Pin))}");
        });
    case ["check", var path]:
        {
            var errors = 0;
            var code = Run(path, project =>
            {
                var diagnostics = Erc.Check(project);
                foreach (var d in diagnostics) Console.WriteLine($"{d.Severity.ToString().ToLowerInvariant()} {d.Code}: {d.Message}");
                errors = diagnostics.Count(d => d.Severity == Severity.Error);
                var warnings = diagnostics.Count(d => d.Severity == Severity.Warning);
                Console.WriteLine(diagnostics.IsEmpty ? "No problems found" : $"{errors} errors, {warnings} warnings");
            });
            return code != 0 ? code : errors > 0 ? 1 : 0;
        }
    case ["netlist", var path, .. var options]:
        return Export(path, Option(options, "--format") ?? "spice", Option(options, "-o"), ["spice", "kicad"]);
    case ["bom", var path, .. var options]:
        return Export(path, "bom", Option(options, "-o"), ["bom"]);
    default:
        Console.Error.WriteLine(Usage);
        return 2;
}

static string? Option(string[] options, string name)
{
    var i = Array.IndexOf(options, name);
    return i >= 0 && i + 1 < options.Length ? options[i + 1] : null;
}

// Writes the export to the output file (or standard output); warnings go to standard error.
static int Export(string path, string format, string? output, string[] formats)
{
    if (!formats.Contains(format, StringComparer.OrdinalIgnoreCase) || Exporters.Find(format) is not { } exporter)
    {
        Console.Error.WriteLine($"unknown format {format}: {string.Join(" or ", formats)}");
        return 2;
    }
    return Run(path, project =>
    {
        var result = exporter.Export(project);
        foreach (var warning in result.Warnings) Console.Error.WriteLine($"warning: {warning}");
        if (output is null) Console.Write(result.Text);
        else File.WriteAllText(output, result.Text);
    });
}

static int Run(string path, Action<Project> action)
{
    try
    {
        action(ProjectFile.Load(path));
        return 0;
    }
    catch (Exception e) when (e is ProjectFileException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"{path}: {e.Message}");
        return 1;
    }
}
