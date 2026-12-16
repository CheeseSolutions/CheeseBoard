using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Editing;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Persistence;
using static CheeseBoard.Core.Tests.TestParts;

namespace CheeseBoard.Core.Tests.Library;

public sealed class UserLibraryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cheeseboard-tests-").FullName;

    private UserLibraryFile File => new(Path.Combine(_dir, "data", UserLibraryFile.FileName));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Parts_are_kept_replaced_and_removed()
    {
        Assert.Empty(File.Load().Parts);
        File.Update(l => l.With([Resistor, Npn], ["custom:a|1@0,0|0,0,1,1|5"]));
        File.Update(l => l.With([Npn with { Name = "Newer" }], ["custom:a|1@0,0|0,0,1,1|5"]));
        var library = File.Load();
        Assert.Equal(["Resistor", "Newer"], library.Parts.Select(p => p.Name));
        Assert.Single(library.Footprints);
        Assert.Equal(Resistor.Symbol.Pins, library.Parts[0].Symbol.Pins);
        Assert.Single(File.Update(l => l.Without(Resistor.Id)).Parts);
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("{}")]
    [InlineData("")]
    public void A_damaged_library_is_set_aside_not_overwritten(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File.Path)!);
        System.IO.File.WriteAllText(File.Path, text);
        Assert.Throws<ProjectFileException>(() => File.Load());
        File.Update(l => l.With([Resistor], []));
        Assert.Single(File.Load().Parts);
        var aside = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(File.Path)!, "*.damaged-*"));
        Assert.Equal(text, System.IO.File.ReadAllText(aside));
    }

    [Fact]
    public void A_newer_copy_with_other_pins_joins_beside_the_one_in_use()
    {
        var h = new History(Project.Empty);
        h.Do(SchematicEdits.AddComponent(Resistor, new Transform(At(0, 0)), ComponentId.New()));
        h.Do(SchematicEdits.AddComponent(Resistor with { Name = "Same pins" }, new Transform(At(10, 0)), ComponentId.New()));
        Assert.Equal("Same pins", Assert.Single(h.Current.Library).Name);
        var moved = Resistor with { Symbol = Npn.Symbol };
        h.Do(SchematicEdits.AddComponent(moved, new Transform(At(20, 0)), ComponentId.New()));
        h.Do(SchematicEdits.AddComponent(moved, new Transform(At(30, 0)), ComponentId.New()));
        Assert.Equal([Resistor.Id, Resistor.Id + "~2"], h.Current.Library.Select(p => p.Id));
        Assert.Equal([Resistor.Id, Resistor.Id, Resistor.Id + "~2", Resistor.Id + "~2"], h.Current.Schematic.Components.Select(c => c.PartId));
    }
}
