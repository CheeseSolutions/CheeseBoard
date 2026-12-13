using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Tests.Geometry;

public sealed class GeometryTests
{
    [Fact]
    public void A_tenth_of_an_inch_is_exactly_2_54_mm() => Assert.Equal(Units.StandardPitch, Units.FromMm(2.54));

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(4, 10, 0)]
    [InlineData(5, 10, 10)]
    [InlineData(-5, 10, -10)]
    [InlineData(-4, 10, 0)]
    [InlineData(26, 10, 30)]
    public void Snap_rounds_halves_away_from_zero(long nm, long grid, long expected) => Assert.Equal(expected, Units.Snap(nm, grid));

    [Fact]
    public void Four_quarter_turns_are_the_identity()
    {
        var p = new Point(3, 7);
        var r = Rotation.R0;
        for (var i = 0; i < 4; ++i)
        {
            p = Rotation.R90.Apply(p);
            r = r.Clockwise();
        }
        Assert.Equal(new Point(3, 7), p);
        Assert.Equal(Rotation.R0, r);
    }

    [Fact]
    public void A_quarter_turn_is_clockwise_with_y_down() => Assert.Equal(new Point(0, 1), Rotation.R90.Apply(new Point(1, 0)));

    [Theory]
    [InlineData(Rotation.R0, false)]
    [InlineData(Rotation.R90, false)]
    [InlineData(Rotation.R270, true)]
    [InlineData(Rotation.R180, true)]
    public void Unapply_inverts_apply(Rotation rotation, bool mirrored)
    {
        var t = new Transform(new Point(100, -50), rotation, mirrored);
        var local = new Point(12, 34);
        Assert.Equal(local, t.Unapply(t.Apply(local)));
    }

    [Fact]
    public void Mirroring_happens_before_rotating()
    {
        var t = new Transform(Point.Zero, Rotation.R90, Mirrored: true);
        // (1, 0) mirrors to (-1, 0), which a quarter turn takes to (0, -1).
        Assert.Equal(new Point(0, -1), t.Apply(new Point(1, 0)));
    }

    [Fact]
    public void Rectangles_that_only_touch_do_not_overlap()
    {
        var a = new Rect(new(0, 0), new(10, 10));
        Assert.False(a.Overlaps(new Rect(new(10, 0), new(20, 10))));
        Assert.True(a.Overlaps(new Rect(new(9, 9), new(20, 20))));
    }

    [Fact]
    public void A_transformed_rect_is_normalised()
    {
        var r = new Transform(Point.Zero, Rotation.R180).Apply(new Rect(new(0, 0), new(10, 20)));
        Assert.Equal(new Rect(new(-10, -20), new(0, 0)), r);
    }

    [Fact]
    public void Grid_lines_include_both_ends_and_diagonals()
    {
        Assert.Equal([new(0, 0), new(1, 1), new(2, 2)], GridPoint.Line(new(0, 0), new(2, 2)));
        Assert.Equal([new(3, 1), new(2, 1)], GridPoint.Line(new(3, 1), new(2, 1)));
        Assert.Throws<ArgumentException>(() => GridPoint.Line(new(0, 0), new(1, 2)).ToList());
    }

    [Fact]
    public void Nearest_hole_rounds_to_the_pitch()
    {
        var pitch = Units.StandardPitch;
        Assert.Equal(new GridPoint(2, -1), GridPoint.Nearest(new Point(2 * pitch + pitch / 3, -pitch + pitch / 3), pitch));
        Assert.Equal(new Point(2 * pitch, -pitch), new GridPoint(2, -1).ToPoint(pitch));
    }
}
