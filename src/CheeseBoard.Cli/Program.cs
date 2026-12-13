using System.Reflection;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Persistence;

const string Usage = """
    usage: cheeseboard-cli <command> [arguments]

      info <file.cheeseboard>   the project's components and parts
      nets <file.cheeseboard>   the nets derived from the schematic, and unconnected pins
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
    default:
        Console.Error.WriteLine(Usage);
        return 2;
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
