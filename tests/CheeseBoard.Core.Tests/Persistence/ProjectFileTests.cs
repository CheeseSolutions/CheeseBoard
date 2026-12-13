using System.IO.Compression;
using System.Text;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using static CheeseBoard.Core.Tests.TestParts;

namespace CheeseBoard.Core.Tests.Persistence;

public sealed class ProjectFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>A project that uses every kind of element and shape.</summary>
    internal static Project Sample()
    {
        var shapes = new Part(
            "test:shapes", "Shapes", "Test", "X",
            new Symbol(
                [new("1", "A", At(-2, 0), At(-1, 0), PinType.Input)],
                new Rect(At(-1, -1), At(1, 1)),
                [
                    new PolylineShape([At(-1, -1), At(1, 0), At(-1, 1), At(-1, -1)], Fill.Solid),
                    new RectShape(new Rect(At(-1, -1), At(1, 1)), Fill.Background),
                    new CircleShape(Point.Zero, G / 2),
                    new ArcShape(Point.Zero, G, 0, 180),
                    new TextShape(At(0, -1), "+", G),
                ],
                ShowPinNumbers: true))
        { Keywords = ["test", "shapes"], Description = "Every shape" };
        var h = new History(Project.Empty with { Name = "Sample" });
        var r = ComponentId.New();
        var q = ComponentId.New();
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0), Rotation.R90), r));
        h.Do(SchematicEdits.AddComponent(Npn, new Transform(At(10, 0), Rotation.R0, Mirrored: true), q));
        h.Do(SchematicEdits.AddComponent(shapes, new Transform(At(20, 0)), ComponentId.New()));
        h.Do(SchematicEdits.SetProperty(r, "Tolerance", "1%"));
        h.Do(SchematicEdits.AddWire(At(0, 2), At(12, 2), ElementId.New()));
        h.Do(SchematicEdits.AddLabel("OUT", At(0, -2), Rotation.R180, ElementId.New()));
        h.Do(SchematicEdits.AddPort("GND", At(11, 2), PowerStyle.Ground, ElementId.New()));
        h.Do(SchematicEdits.Annotate());
        return h.Current;
    }

    private static Project RoundTrip(Project project)
    {
        using var stream = new MemoryStream();
        ProjectFile.Save(project, stream, "0.0.0-test");
        stream.Position = 0;
        return ProjectFile.Load(stream);
    }

    [Fact]
    public void A_project_survives_a_round_trip()
    {
        var project = Sample();
        var loaded = RoundTrip(project);
        Assert.Equal(project.Name, loaded.Name);
        Assert.Equal(project.Library, loaded.Library, PartEquals);
        Assert.Equal(project.Schematic.Components, loaded.Schematic.Components, (a, b) =>
            a with { Properties = b.Properties } == b && a.Properties.SequenceEqual(b.Properties));
        Assert.Equal(project.Schematic.Wires, loaded.Schematic.Wires);
        Assert.Equal(project.Schematic.Labels, loaded.Schematic.Labels);
        Assert.Equal(project.Schematic.Ports, loaded.Schematic.Ports);
        Assert.Equal(Describe(SchematicNetlist.Compute(project)), Describe(SchematicNetlist.Compute(loaded)));
    }

    [Fact]
    public void The_json_is_compact_and_readable()
    {
        using var stream = new MemoryStream();
        ProjectFile.Save(Sample(), stream, "0.0.0-test");
        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        var schematic = Read(zip, "schematic.json");
        Assert.Contains("\"rotation\": \"R90\"", schematic, StringComparison.Ordinal);
        Assert.Contains("\"offset\": [", schematic, StringComparison.Ordinal);
        var library = Read(zip, "library.json");
        Assert.Contains("\"kind\": \"arc\"", library, StringComparison.Ordinal);
        Assert.Contains("\"valueUnit\": \"Ohm\"", library, StringComparison.Ordinal);
    }

    [Fact]
    public void Saving_to_a_path_replaces_the_file_and_leaves_no_temporary_files()
    {
        var path = Path.Combine(_dir, "amp.cheeseboard");
        File.WriteAllText(path, "old");
        ProjectFile.Save(Sample(), path, "0.0.0-test");
        Assert.Equal("Sample", ProjectFile.Load(path).Name);
        Assert.Equal(["amp.cheeseboard"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public void A_file_from_a_newer_version_is_refused()
    {
        var e = Assert.Throws<ProjectFileException>(() => ProjectFile.Load(Zip(("manifest.json", """{"format":"cheeseboard","version":99,"app":"9.0.0","name":"x"}"""))));
        Assert.Contains("newer CheeseBoard", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not a zip")]
    [InlineData("")]
    public void Garbage_is_reported_as_damaged(string content) =>
        Assert.Throws<ProjectFileException>(() => ProjectFile.Load(new MemoryStream(Encoding.UTF8.GetBytes(content))));

    [Fact]
    public void Another_zip_is_not_a_project() =>
        Assert.Throws<ProjectFileException>(() => ProjectFile.Load(Zip(("readme.txt", "hello"))));

    [Fact]
    public void A_missing_required_field_is_reported_as_damaged()
    {
        var e = Assert.Throws<ProjectFileException>(() => ProjectFile.Load(Zip(
            ("manifest.json", """{"format":"cheeseboard","version":1,"app":"0","name":"x"}"""),
            ("library.json", "[]"),
            ("schematic.json", """{"components":[],"wires":[],"labels":[]}"""))));
        Assert.Contains("damaged", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_component_without_its_part_is_refused()
    {
        var project = Sample();
        var broken = project with { Library = project.Library.RemoveAt(0) };
        using var stream = new MemoryStream();
        ProjectFile.Save(broken, stream, "0");
        stream.Position = 0;
        Assert.Throws<ProjectFileException>(() => ProjectFile.Load(stream));
    }

    [Fact]
    public void The_stored_version_1_sample_still_opens()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Persistence", "Samples", "v1");
        var project = ProjectFile.Load(Zip([.. Directory.GetFiles(dir).Select(f => (Path.GetFileName(f), File.ReadAllText(f)))]));
        Assert.Equal("Sample", project.Name);
        Assert.Equal(3, project.Schematic.Components.Length);
        Assert.NotNull(SchematicNetlist.Compute(project).Find("GND"));
    }

    private static string Describe(Netlist netlist) =>
        string.Join(';', netlist.Nets.Select(n => n.Name + ":" + string.Join(',', n.Pins.Select(p => $"{p.Component.Value:N}/{p.Pin}"))));

    private static bool PartEquals(Part a, Part b) =>
        a.Id == b.Id && a.Name == b.Name && a.ReferencePrefix == b.ReferencePrefix && a.ValueUnit == b.ValueUnit
        && a.DefaultValue == b.DefaultValue && a.Keywords.SequenceEqual(b.Keywords) && a.Description == b.Description
        && a.Symbol.Body == b.Symbol.Body && a.Symbol.ShowPinNumbers == b.Symbol.ShowPinNumbers
        && a.Symbol.Pins.SequenceEqual(b.Symbol.Pins) && a.Symbol.Shapes.SequenceEqual(b.Symbol.Shapes, ShapeEquals);

    private static bool ShapeEquals(Shape a, Shape b) => (a, b) switch
    {
        (PolylineShape x, PolylineShape y) => x.Fill == y.Fill && x.Points.SequenceEqual(y.Points),
        _ => a == b,
    };

    private static string Read(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private static MemoryStream Zip(params (string Name, string Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        }
        stream.Position = 0;
        return stream;
    }
}
