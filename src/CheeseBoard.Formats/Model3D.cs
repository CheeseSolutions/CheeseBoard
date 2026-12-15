using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;
using CheeseBoard.Core.ThreeD;

namespace CheeseBoard.Formats;

/// <summary>Writes a 3D model (a board from <see cref="BoardModel"/>) in a mesh format.</summary>
public interface IModelExporter
{
    /// <summary>A short name for the command line (glb, stl, 3mf).</summary>
    string Id { get; }

    string Name { get; }

    /// <summary>The file extension, with the dot.</summary>
    string Extension { get; }

    byte[] Export(Scene3 scene);
}

/// <summary>The 3D formats.</summary>
public static class ModelExporters
{
    public static ImmutableArray<IModelExporter> All { get; } = [new GlbExporter(), new StlExporter(), new ThreeMfExporter(), new StepExporter(), new StepExporter(detailed: true)];

    /// <summary>The exporter for a file name's extension (or an id), or null.</summary>
    public static IModelExporter? ForFile(string path)
    {
        var extension = Path.GetExtension(path);
        if (string.Equals(extension, ".stp", StringComparison.OrdinalIgnoreCase)) extension = ".step";
        return All.FirstOrDefault(e => string.Equals(e.Extension, extension, StringComparison.OrdinalIgnoreCase) || string.Equals(e.Id, path, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Binary glTF 2.0 (<c>.glb</c>): a node per mesh with its own material, in metres with Y up (glTF's convention), so
/// it opens the right way up in Blender, viewers and CheeseCAD.
/// </summary>
public sealed class GlbExporter : IModelExporter
{
    public string Id => "glb";

    public string Name => "3D model (glTF binary)";

    public string Extension => ".glb";

    public byte[] Export(Scene3 scene)
    {
        var meshes = scene.Meshes.Where(m => m.TriangleCount > 0).ToList();
        using var bin = new MemoryStream();
        var views = new List<(int Offset, int Length)>();
        var bounds = new List<(float[] Min, float[] Max)>();
        foreach (var mesh in meshes)
        {
            var start = (int)bin.Position;
            var min = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
            var max = new[] { float.MinValue, float.MinValue, float.MinValue };
            foreach (var c in mesh.Corners)
            {
                var v = ToGltf(c);
                for (var k = 0; k < 3; ++k)
                {
                    min[k] = Math.Min(min[k], v[k]);
                    max[k] = Math.Max(max[k], v[k]);
                    WriteFloat(bin, v[k]);
                }
            }
            views.Add((start, (int)bin.Position - start));
            bounds.Add((min, max));
            start = (int)bin.Position;
            for (var t = 0; t < mesh.TriangleCount; ++t)
            {
                var n = mesh.Normal(t);
                var g = new[] { (float)n.X, (float)n.Z, (float)-n.Y };
                for (var corner = 0; corner < 3; ++corner) foreach (var f in g) WriteFloat(bin, f);
            }
            views.Add((start, (int)bin.Position - start));
        }

        using var jsonStream = new MemoryStream();
        using (var json = new Utf8JsonWriter(jsonStream))
        {
            json.WriteStartObject();
            json.WriteStartObject("asset");
            json.WriteString("version", "2.0");
            json.WriteString("generator", "CheeseBoard");
            json.WriteEndObject();
            json.WriteNumber("scene", 0);
            json.WriteStartArray("scenes");
            json.WriteStartObject();
            json.WriteStartArray("nodes");
            for (var i = 0; i < meshes.Count; ++i) json.WriteNumberValue(i);
            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteEndArray();
            json.WriteStartArray("nodes");
            for (var i = 0; i < meshes.Count; ++i)
            {
                json.WriteStartObject();
                json.WriteString("name", meshes[i].Name);
                json.WriteNumber("mesh", i);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("meshes");
            for (var i = 0; i < meshes.Count; ++i)
            {
                json.WriteStartObject();
                json.WriteString("name", meshes[i].Name);
                json.WriteStartArray("primitives");
                json.WriteStartObject();
                json.WriteStartObject("attributes");
                json.WriteNumber("POSITION", 2 * i);
                json.WriteNumber("NORMAL", 2 * i + 1);
                json.WriteEndObject();
                json.WriteNumber("material", i);
                json.WriteEndObject();
                json.WriteEndArray();
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("materials");
            foreach (var mesh in meshes)
            {
                var c = mesh.Color;
                json.WriteStartObject();
                json.WriteString("name", mesh.Name);
                json.WriteStartObject("pbrMetallicRoughness");
                json.WriteStartArray("baseColorFactor");
                json.WriteNumberValue(Linear(c.R));
                json.WriteNumberValue(Linear(c.G));
                json.WriteNumberValue(Linear(c.B));
                json.WriteNumberValue(c.A / 255.0);
                json.WriteEndArray();
                json.WriteNumber("metallicFactor", 0);
                json.WriteNumber("roughnessFactor", 0.6);
                json.WriteEndObject();
                if (c.A < 255) json.WriteString("alphaMode", "BLEND");
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("accessors");
            for (var i = 0; i < meshes.Count; ++i)
            {
                for (var k = 0; k < 2; ++k)
                {
                    json.WriteStartObject();
                    json.WriteNumber("bufferView", 2 * i + k);
                    json.WriteNumber("componentType", 5126); // float
                    json.WriteNumber("count", meshes[i].Corners.Length);
                    json.WriteString("type", "VEC3");
                    if (k == 0)
                    {
                        json.WriteStartArray("min");
                        foreach (var f in bounds[i].Min) json.WriteNumberValue(f);
                        json.WriteEndArray();
                        json.WriteStartArray("max");
                        foreach (var f in bounds[i].Max) json.WriteNumberValue(f);
                        json.WriteEndArray();
                    }
                    json.WriteEndObject();
                }
            }
            json.WriteEndArray();
            json.WriteStartArray("bufferViews");
            foreach (var (offset, length) in views)
            {
                json.WriteStartObject();
                json.WriteNumber("buffer", 0);
                json.WriteNumber("byteOffset", offset);
                json.WriteNumber("byteLength", length);
                json.WriteNumber("target", 34962); // ARRAY_BUFFER
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("buffers");
            json.WriteStartObject();
            json.WriteNumber("byteLength", bin.Length);
            json.WriteEndObject();
            json.WriteEndArray();
            json.WriteEndObject();
        }

        var jsonBytes = Pad(jsonStream.ToArray(), (byte)' ');
        var binBytes = Pad(bin.ToArray(), 0);
        using var glb = new MemoryStream();
        WriteUInt(glb, 0x46546C67); // "glTF"
        WriteUInt(glb, 2);
        WriteUInt(glb, (uint)(12 + 8 + jsonBytes.Length + 8 + binBytes.Length));
        WriteUInt(glb, (uint)jsonBytes.Length);
        WriteUInt(glb, 0x4E4F534A); // "JSON"
        glb.Write(jsonBytes);
        WriteUInt(glb, (uint)binBytes.Length);
        WriteUInt(glb, 0x004E4942); // "BIN"
        glb.Write(binBytes);
        return glb.ToArray();
    }

    // Millimetres, Z up → metres, Y up.
    private static float[] ToGltf(Vec3 v) => [(float)(v.X / 1000), (float)(v.Z / 1000), (float)(-v.Y / 1000)];

    // glTF colours are linear; ours are sRGB.
    private static double Linear(byte c)
    {
        var s = c / 255.0;
        return Math.Round(s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4), 5);
    }

    private static byte[] Pad(byte[] data, byte with)
    {
        var padded = (data.Length + 3) & ~3;
        if (padded == data.Length) return data;
        var result = new byte[padded];
        data.CopyTo(result, 0);
        Array.Fill(result, with, data.Length, padded - data.Length);
        return result;
    }

    private static void WriteFloat(Stream s, float f)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(b, f);
        s.Write(b);
    }

    private static void WriteUInt(Stream s, uint u)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, u);
        s.Write(b);
    }
}

/// <summary>Binary STL in millimetres: one solid, no colours (for slicers and CAD that want only the shape).</summary>
public sealed class StlExporter : IModelExporter
{
    public string Id => "stl";

    public string Name => "3D model (STL)";

    public string Extension => ".stl";

    public byte[] Export(Scene3 scene)
    {
        var count = scene.TriangleCount;
        var data = new byte[84 + 50 * count];
        Encoding.ASCII.GetBytes("CheeseBoard board model, millimetres").CopyTo(data, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(80), (uint)count);
        var at = 84;
        foreach (var mesh in scene.Meshes)
        {
            for (var t = 0; t < mesh.TriangleCount; ++t)
            {
                Write(mesh.Normal(t));
                for (var k = 0; k < 3; ++k) Write(mesh.Corners[3 * t + k]);
                at += 2; // attribute byte count
            }
        }
        return data;

        void Write(Vec3 v)
        {
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(at), (float)v.X);
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(at + 4), (float)v.Y);
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(at + 8), (float)v.Z);
            at += 12;
        }
    }
}

/// <summary>
/// 3MF (the 3D Manufacturing Format) in millimetres: an object per mesh with its colour as a base material, vertices
/// shared within each object. Opens in slicers and CAD with colours.
/// </summary>
public sealed class ThreeMfExporter : IModelExporter
{
    public string Id => "3mf";

    public string Name => "3D model (3MF)";

    public string Extension => ".3mf";

    public byte[] Export(Scene3 scene)
    {
        var meshes = scene.Meshes.Where(m => m.TriangleCount > 0).ToList();
        var model = new StringBuilder();
        model.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        model.Append("<model unit=\"millimeter\" xml:lang=\"en-US\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\">\n");
        model.Append("<metadata name=\"Application\">CheeseBoard</metadata>\n<resources>\n<basematerials id=\"1\">\n");
        foreach (var mesh in meshes)
        {
            var c = mesh.Color;
            model.Append(CultureInfo.InvariantCulture, $"<base name=\"{SecurityElement.Escape(mesh.Name)}\" displaycolor=\"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}\"/>\n");
        }
        model.Append("</basematerials>\n");
        for (var i = 0; i < meshes.Count; ++i)
        {
            var mesh = meshes[i];
            model.Append(CultureInfo.InvariantCulture, $"<object id=\"{i + 2}\" type=\"model\" name=\"{SecurityElement.Escape(mesh.Name)}\" pid=\"1\" pindex=\"{i}\">\n<mesh>\n<vertices>\n");
            var index = new Dictionary<(float, float, float), int>();
            var triangles = new List<int>(mesh.Corners.Length);
            foreach (var c in mesh.Corners)
            {
                var key = ((float)c.X, (float)c.Y, (float)c.Z);
                if (!index.TryGetValue(key, out var n))
                {
                    n = index.Count;
                    index[key] = n;
                    model.Append(CultureInfo.InvariantCulture, $"<vertex x=\"{key.Item1:0.####}\" y=\"{key.Item2:0.####}\" z=\"{key.Item3:0.####}\"/>\n");
                }
                triangles.Add(n);
            }
            model.Append("</vertices>\n<triangles>\n");
            for (var t = 0; t < triangles.Count; t += 3)
            {
                if (triangles[t] == triangles[t + 1] || triangles[t + 1] == triangles[t + 2] || triangles[t] == triangles[t + 2]) continue;
                model.Append(CultureInfo.InvariantCulture, $"<triangle v1=\"{triangles[t]}\" v2=\"{triangles[t + 1]}\" v3=\"{triangles[t + 2]}\"/>\n");
            }
            model.Append("</triangles>\n</mesh>\n</object>\n");
        }
        model.Append("</resources>\n<build>\n");
        for (var i = 0; i < meshes.Count; ++i) model.Append(CultureInfo.InvariantCulture, $"<item objectid=\"{i + 2}\"/>\n");
        model.Append("</build>\n</model>\n");

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Entry(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            Entry("[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="model" ContentType="application/vnd.ms-package.3dmanufacturing-3dmodel+xml"/></Types>
                """);
            Entry("_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel"/></Relationships>
                """);
            Entry("3D/3dmodel.model", model.ToString());
        }
        return stream.ToArray();
    }
}
