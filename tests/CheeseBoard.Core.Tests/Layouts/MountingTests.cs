using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Layouts;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using CheeseBoard.Core.Tests.Samples;
using CheeseBoard.Core.ThreeD;

namespace CheeseBoard.Core.Tests.Layouts;

public sealed class MountingTests
{
    private static SchematicComponent Component(Part part, string value = "") => new(ComponentId.New(), part.Id, "X1", value.Length > 0 ? value : part.DefaultValue, Transform.Identity);

    [Fact]
    public void Every_part_can_be_mounted_off_the_board_with_a_wire_for_each_pin()
    {
        foreach (var part in BuiltInParts.All)
        {
            if (part.Symbol.Pins.Length == 0 || Footprints.Find(Footprints.DefaultFor(part, Component(part))) is null) continue;
            var ways = Mounting.For(part, Component(part), LayoutKind.Perfboard);
            Assert.True(ways.Count > 0 && ways[^1].IsOffBoard, part.Name);
            Assert.Equal(ways.Count, ways.Select(w => w.Name).Distinct().Count());
            var wires = Footprints.Find(ways[^1].Footprint)!;
            // Each pin has a wire of its own.
            var pads = part.Symbol.Pins.Select(pin => Assert.Single(wires.PadsFor(pin.Number, pin.Name)).Name).ToList();
            Assert.Equal(pads.Count, pads.Distinct().Count());
            // The usual footprint is one of the ways.
            Assert.NotNull(Mounting.Of(ways, Footprints.DefaultFor(part, Component(part))));
        }
    }

    [Theory]
    [InlineData("resistor", "Lying flat,Standing up,Off the board, on wires")]
    [InlineData("potentiometer", "Trimmer,Pot, shaft up,Pot, shaft sideways,Off the board, on wires")]
    [InlineData("jack", "Screw terminal,Pin header,Off the board, on wires")]
    [InlineData("switch", "On the board,Screw terminal,Pin header,Off the board, on wires")]
    [InlineData("switch-spdt", "On the board,Screw terminal,Pin header,Off the board, on wires")]
    public void The_ways_suit_the_part(string id, string expected)
    {
        var part = BuiltInParts.Find(BuiltInParts.Prefix + id)!;
        Assert.Equal(expected, string.Join(',', Mounting.For(part, Component(part), LayoutKind.Perfboard).Select(w => w.Name)));
    }

    [Fact]
    public void A_resistor_on_longer_leads_still_lies_flat()
    {
        var part = BuiltInParts.Find(BuiltInParts.Prefix + "resistor")!;
        var ways = Mounting.For(part, Component(part), LayoutKind.Perfboard);
        Assert.Equal("Lying flat", Mounting.Of(ways, "axial-r-6")?.Name);
        Assert.Equal("Standing up", Mounting.Of(ways, "axial-r-standing-1")?.Name);
    }

    private static (Project Project, ElementId Layout, ComponentId Id) Placed(string designator, BoardPlacement at)
    {
        var project = SampleProjects.ClassATransistor() with { Layouts = [] };
        var layout = Layout.Create("Board", new BoardSpec(30, 20));
        var id = project.Schematic.Components.Single(c => c.Designator == designator).Id;
        return (LayoutEdits.Place(layout.Id, id, at).Apply(project.WithLayout(layout)), layout.Id, id);
    }

    private static GridPoint[] Holes(Project project, ElementId layout, ComponentId id) =>
        [.. BoardAnalysis.PlacedParts(project, project.FindLayout(layout)!).Single(p => p.Component.Id == id).Pads.Select(p => p.Hole)];

    [Fact]
    public void Taken_off_the_board_a_parts_wires_stay_where_its_leads_were()
    {
        var (project, layout, q) = Placed("Q1", new(new(10, 8), Rotation.R90));
        var before = Holes(project, layout, q);
        var part = project.FindPart(project.Schematic.Find(q)!.PartId)!;
        project = LayoutEdits.SetFootprint(layout, q, Footprints.OffBoardFor(part, project.Schematic.Find(q)!)).Apply(project);
        Assert.Equal(before.Order(Comparer<GridPoint>.Create((a, b) => (a.X, a.Y).CompareTo((b.X, b.Y)))), Holes(project, layout, q).Order(Comparer<GridPoint>.Create((a, b) => (a.X, a.Y).CompareTo((b.X, b.Y)))));

        // And back.
        project = LayoutEdits.SetFootprint(layout, q, null).Apply(project);
        Assert.Null(project.FindLayout(layout)!.Find(q)!.Placement!.Value.Leads);
    }

    [Fact]
    public void Each_wire_of_an_off_board_part_goes_anywhere_and_is_saved()
    {
        var (project, layout, v) = Placed("V1", new(new(3, 3)));
        project = LayoutEdits.MoveLead(layout, v, 1, new(20, 15)).Apply(project);
        Assert.Equal([new(3, 3), new(20, 15)], Holes(project, layout, v));
        project = LayoutEdits.MoveLead(layout, v, 0, new(7, 1)).Apply(project);
        Assert.Equal([new(7, 1), new(20, 15)], Holes(project, layout, v));

        using var file = new MemoryStream();
        ProjectFile.Save(project, file, "test");
        file.Position = 0;
        var loaded = ProjectFile.Load(file);
        Assert.Equal(project.FindLayout(layout)!.Find(v)!.Placement, loaded.FindLayout(layout)!.Find(v)!.Placement);
        Assert.Equal([new(7, 1), new(20, 15)], Holes(loaded, layout, v));

        // Moving and turning the part takes all its wires along.
        project = LayoutEdits.Move(layout, [v], [], new(1, 2)).Apply(project);
        Assert.Equal([new(8, 3), new(21, 17)], Holes(project, layout, v));
        project = LayoutEdits.Rotate(layout, [v], []).Apply(project);
        Assert.Equal(new GridPoint(-14, 13), Holes(project, layout, v)[1] - Holes(project, layout, v)[0]);
    }

    [Fact]
    public void Other_parts_fit_between_an_off_board_parts_wires()
    {
        var (project, layout, v) = Placed("V1", new(new(3, 3)));
        project = LayoutEdits.MoveLead(layout, v, 1, new(20, 15)).Apply(project);
        var r1 = project.Schematic.Components.Single(c => c.Designator == "R1").Id;
        project = LayoutEdits.Place(layout, r1, new(new(8, 8))).Apply(project);
        Assert.DoesNotContain(BoardAnalysis.Analyze(project, project.FindLayout(layout)!).Problems, p => p.Code is "DRC002" or "DRC003");
        project = LayoutEdits.Place(layout, r1, new(new(18, 15))).Apply(project);
        Assert.Contains(BoardAnalysis.Analyze(project, project.FindLayout(layout)!).Problems, p => p.Code == "DRC003");
    }

    [Theory]
    [InlineData(LayoutKind.Perfboard)]
    [InlineData(LayoutKind.Stripboard)]
    [InlineData(LayoutKind.Breadboard)]
    [InlineData(LayoutKind.Pcb)]
    public void Auto_layout_puts_wires_where_they_are_needed(LayoutKind kind)
    {
        var project = SampleProjects.ClassATransistor() with { Layouts = [] };
        var layout = Layout.Create("Board", kind == LayoutKind.Breadboard ? new BoardSpec(63, 18) : new BoardSpec(30, 20), kind);
        project = project.WithLayout(layout);
        var result = AutoLayout.Run(project, layout.Id, new AutoLayoutOptions { MaxRounds = 12, Workers = 1, TimeLimit = TimeSpan.FromMinutes(2) }, null, TestContext.Current.CancellationToken);
        var applied = LayoutEdits.ReplaceAutoWires(layout.Id, result.Wires).Apply(LayoutEdits.SetPlacements(layout.Id, result.Placements).Apply(project));
        var analysis = BoardAnalysis.Analyze(applied, applied.FindLayout(layout.Id)!);
        Assert.True(analysis.IsDone, string.Join("; ", analysis.Problems.Select(p => p.Message)));
        // The supply's two wires are not bound to a row two holes apart any more.
        Assert.Contains(analysis.Placed.Where(p => p.Footprint.IsWires), p => p.Placement.Leads is { } leads && leads[0] != new GridPoint(2, 0));
    }

    [Fact]
    public void A_standing_pots_shaft_goes_out_over_the_edge()
    {
        var project = SampleProjects.Tremolo() with { Layouts = [] };
        var layout = Layout.Create("Board", new BoardSpec(48, 32));
        project = project.WithLayout(layout);
        var pots = project.Schematic.Components.Where(c => c.PartId == BuiltInParts.Prefix + "potentiometer" || c.PartId == BuiltInParts.Prefix + "trimmer").ToList();
        Assert.NotEmpty(pots);
        project = LayoutEdits.SetFootprints(layout.Id, pots.ToDictionary(p => p.Id, _ => (string?)"pot-16mm-standing")).Apply(project);
        var result = AutoLayout.Run(project, layout.Id, new AutoLayoutOptions { MaxRounds = 40, Workers = 1, TimeLimit = TimeSpan.FromMinutes(2) }, null, TestContext.Current.CancellationToken);
        var placed = LayoutEdits.SetPlacements(layout.Id, result.Placements).Apply(project);
        placed = LayoutEdits.ReplaceAutoWires(layout.Id, result.Wires).Apply(placed);
        placed = LayoutEdits.Crop(layout.Id).Apply(placed);
        var cropped = placed.FindLayout(layout.Id)!;
        foreach (var pot in BoardAnalysis.PlacedParts(placed, cropped).Where(p => p.Footprint.Front is not null))
        {
            Assert.InRange(PlaceableParts.ToEdge(pot.Body, cropped.Board.Outline, pot.Placement.Rotation.Apply(pot.Footprint.Front!.Value)), -0.01, 1);
        }
        Assert.DoesNotContain(BoardAnalysis.Analyze(placed, cropped).Problems, p => p.Message.Contains("shaft", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("pot-16mm-standing", 16.5, 22.8)]
    [InlineData("radial-cp-2-d8-lying", 8, 17.5)]
    [InlineData("to220-lying", 10.1, 19.5)]
    [InlineData("switch-1pdt", 6.8, 12.7)]
    public void The_3d_body_is_what_the_footprint_shows(string id, double width, double depth)
    {
        var footprint = Footprints.Find(id)!;
        var all = footprint.Overhang is { } o ? footprint.Body.Union(o) : footprint.Body;
        Assert.InRange(all.Width * 2.54, width - 0.2, width * 1.1);
        Assert.InRange(all.Height * 2.54, depth - 0.2, depth * 1.15);
    }

    [Fact]
    public void A_transistor_seen_from_above_is_more_than_half_a_circle()
    {
        var body = Footprints.Find("to92")!.Artwork.OfType<PolygonArt>().Single();
        var (width, depth) = (body.Points.Max(p => p.X) - body.Points.Min(p => p.X), body.Points.Max(p => p.Y) - body.Points.Min(p => p.Y));
        Assert.InRange(depth / width, 0.75, 0.9);
        Assert.InRange(width * 2.54, 4.4, 5.2);
    }
}
