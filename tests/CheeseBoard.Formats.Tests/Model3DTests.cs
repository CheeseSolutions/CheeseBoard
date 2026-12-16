using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using CheeseBoard.Core.ThreeD;

namespace CheeseBoard.Formats.Tests;

/// <summary>The 3D exporters write files the formats' readers accept: checked structurally, field by field.</summary>
public sealed class Model3DTests
{
    private static readonly string[] Corners = ["v1", "v2", "v3"];

    private static Scene3 Tube()
    {
        var project = Samples.Load("class-a-tube.cheeseboard");
        return BoardModel.Build(project, project.Layouts.Single());
    }

    [Fact]
    public void Glb_has_a_valid_header_json_and_buffer()
    {
        var scene = Tube();
        var glb = new GlbExporter().Export(scene);
        Assert.Equal(0x46546C67u, BinaryPrimitives.ReadUInt32LittleEndian(glb));
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(4)));
        Assert.Equal((uint)glb.Length, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(8)));
        var jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        Assert.Equal(0, jsonLength % 4);
        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(glb, 20, jsonLength));
        var root = json.RootElement;
        Assert.Equal("2.0", root.GetProperty("asset").GetProperty("version").GetString());
        var binLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(20 + jsonLength));
        Assert.Equal(0x004E4942u, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(24 + jsonLength)));
        Assert.True(root.GetProperty("buffers")[0].GetProperty("byteLength").GetInt32() <= binLength);
        var vertices = root.GetProperty("accessors").EnumerateArray().Where((_, i) => i % 2 == 0).Sum(a => a.GetProperty("count").GetInt32());
        Assert.Equal(scene.TriangleCount * 3, vertices);
        foreach (var view in root.GetProperty("bufferViews").EnumerateArray())
        {
            Assert.True(view.GetProperty("byteOffset").GetInt32() + view.GetProperty("byteLength").GetInt32() <= binLength);
        }
        // Y is up in glTF: the tube stands tall along +Y (metres).
        var maxY = root.GetProperty("accessors").EnumerateArray().Where((_, i) => i % 2 == 0).Max(a => a.GetProperty("max")[1].GetDouble());
        Assert.InRange(maxY, 0.04, 0.2);
    }

    [Fact]
    public void Stl_has_one_record_per_triangle()
    {
        var scene = Tube();
        var stl = new StlExporter().Export(scene);
        Assert.Equal((uint)scene.TriangleCount, BinaryPrimitives.ReadUInt32LittleEndian(stl.AsSpan(80)));
        Assert.Equal(84 + 50 * scene.TriangleCount, stl.Length);
    }

    [Fact]
    public void ThreeMf_is_a_package_with_a_model_in_millimetres()
    {
        var scene = Tube();
        using var zip = new ZipArchive(new MemoryStream(new ThreeMfExporter().Export(scene)));
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("_rels/.rels"));
        using var stream = zip.GetEntry("3D/3dmodel.model")!.Open();
        var model = XDocument.Load(stream).Root!;
        Assert.Equal("millimeter", model.Attribute("unit")!.Value);
        XNamespace ns = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
        var objects = model.Descendants(ns + "object").ToList();
        Assert.Equal(scene.Meshes.Count(m => m.TriangleCount > 0), objects.Count);
        foreach (var o in objects)
        {
            var count = o.Descendants(ns + "vertex").Count();
            Assert.All(o.Descendants(ns + "triangle"), t =>
            {
                foreach (var v in Corners) Assert.InRange(int.Parse(t.Attribute(v)!.Value, System.Globalization.CultureInfo.InvariantCulture), 0, count - 1);
            });
        }
        Assert.Equal(objects.Count, model.Descendants(ns + "item").Count());
    }

    [Theory]
    [InlineData("board.glb", "glb")]
    [InlineData("BOARD.STL", "stl")]
    [InlineData("x.3mf", "3mf")]
    [InlineData("x.step", "step")]
    [InlineData("x.STP", "step")]
    public void The_format_comes_from_the_extension(string file, string id) => Assert.Equal(id, ModelExporters.ForFile(file)!.Id);
}
