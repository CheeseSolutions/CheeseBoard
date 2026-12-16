using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.ThreeD;

namespace CheeseBoard.Formats.Tests;

/// <summary>STEP files hold closed solids: checked by their topology (a CAD kernel has checked the samples by hand).</summary>
public sealed partial class StepExporterTests
{
    [GeneratedRegex(@"^#(\d+)=(.*);$", RegexOptions.Multiline)]
    private static partial Regex Entity();

    [GeneratedRegex(@"#(\d+)")]
    private static partial Regex Reference();

    private static Dictionary<int, string> Read(byte[] step)
    {
        var text = Encoding.ASCII.GetString(step);
        Assert.StartsWith("ISO-10303-21;", text, StringComparison.Ordinal);
        Assert.EndsWith("END-ISO-10303-21;\n", text, StringComparison.Ordinal);
        return Entity().Matches(text).ToDictionary(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m => m.Groups[2].Value);
    }

    private static List<int> References(string entity) => [.. Reference().Matches(entity).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))];

    // Every reference is to an earlier entity, and in each shell every edge is used once each way: the solid is closed.
    private static int CheckSolids(Dictionary<int, string> entities)
    {
        foreach (var (id, entity) in entities) Assert.All(References(entity), r => Assert.True(entities.ContainsKey(r) && r < id));
        var shells = entities.Values.Where(e => e.StartsWith("CLOSED_SHELL", StringComparison.Ordinal)).ToList();
        foreach (var shell in shells)
        {
            var uses = new Dictionary<int, (int Forward, int Back)>();
            foreach (var face in References(shell))
            {
                foreach (var bound in References(entities[face]).Where(b => entities[b].StartsWith("FACE_", StringComparison.Ordinal)))
                {
                    foreach (var oriented in References(entities[References(entities[bound]).Single()]))
                    {
                        var edge = References(entities[oriented]).Single();
                        var (forward, back) = uses.GetValueOrDefault(edge);
                        uses[edge] = entities[oriented].EndsWith(".T.)", StringComparison.Ordinal) ? (forward + 1, back) : (forward, back + 1);
                    }
                }
            }
            Assert.All(uses.Values, u => Assert.Equal((1, 1), u));
        }
        return shells.Count;
    }

    [Theory]
    [InlineData("class-a-tube.cheeseboard")]
    [InlineData("starter.cheeseboard")]
    [InlineData("tremolo.cheeseboard")]
    public void Every_solid_is_closed(string sample)
    {
        var project = Samples.Load(sample);
        var scene = BoardModel.Build(project, project.Layouts.Single());
        var plain = CheckSolids(Read(new StepExporter().Export(scene)));
        var detailed = CheckSolids(Read(new StepExporter(detailed: true).Export(scene)));
        Assert.True(plain > 1);
        Assert.True(detailed > plain);
    }

    [Fact]
    public void A_mirrored_part_is_closed_too()
    {
        var builder = new MeshBuilder("It's a \"µ\" part", Rgba.Parse("#804020"), v => new(-v.X, v.Y, v.Z));
        builder.Box(new(0, 0, 0), new(1, 2, 3)).RoundedBox(new(5, 0, 0), new(9, 4, 2), 1).Cylinder(new(0, 0, 5), new(0, 4, 5), 1).Sphere(new(9, 9, 9), 1);
        var entities = Read(new StepExporter().Export(new([builder.Build()])));
        Assert.Equal(4, CheckSolids(entities));
        Assert.Contains(entities.Values, e => e.StartsWith("MANIFOLD_SOLID_BREP('It''s a \"_\" part 1'", StringComparison.Ordinal));
    }

    [Fact]
    public void Screw_holes_are_in_the_plain_file_too()
    {
        var project = Samples.Load("starter.cheeseboard");
        static int Cylinders(Project p) => Read(new StepExporter().Export(BoardModel.Build(p, p.Layouts[0]))).Values.Count(e => e.StartsWith("CYLINDRICAL_SURFACE", StringComparison.Ordinal) && e.EndsWith(",1.6)", StringComparison.Ordinal));
        var holed = LayoutEdits.AddCornerHoles(project.Layouts[0].Id, ScrewSize.M3).Apply(project);
        Assert.Equal(Cylinders(project) + 4, Cylinders(holed));
        CheckSolids(Read(new StepExporter().Export(BoardModel.Build(holed, holed.Layouts[0]))));
    }

    [Fact]
    public void Only_the_detailed_file_has_the_hole_grid()
    {
        var project = Samples.Load("starter.cheeseboard");
        var layout = project.Layouts.Single();
        var scene = new Scene3([BoardModel.Build(project, layout).Meshes.Single(m => m.Name == "Board")]);
        int Cylinders(bool detailed) => Read(new StepExporter(detailed).Export(scene)).Values.Count(e => e.StartsWith("CYLINDRICAL_SURFACE", StringComparison.Ordinal));
        // The four rounded corners, and a wall per hole.
        Assert.Equal(4, Cylinders(false));
        Assert.Equal(4 + layout.Board.Rows * layout.Board.Columns, Cylinders(true));
    }
}
