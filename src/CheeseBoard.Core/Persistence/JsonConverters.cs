using System.Text.Json;
using System.Text.Json.Serialization;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;

namespace CheeseBoard.Core.Persistence;

/// <summary>A point as a compact <c>[x, y]</c> array of nanometres.</summary>
internal sealed class PointConverter : JsonConverter<Point>
{
    public override Point Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        Expect(ref reader, JsonTokenType.StartArray);
        reader.Read();
        var x = reader.GetInt64();
        reader.Read();
        var y = reader.GetInt64();
        reader.Read();
        Expect(ref reader, JsonTokenType.EndArray);
        return new(x, y);
    }

    // Raw, so that an indented file still keeps a point on one line.
    public override void Write(Utf8JsonWriter writer, Point value, JsonSerializerOptions options) =>
        writer.WriteRawValue(FormattableString.Invariant($"[{value.X}, {value.Y}]"), skipInputValidation: true);

    internal static void Expect(ref Utf8JsonReader reader, JsonTokenType token)
    {
        if (reader.TokenType != token) throw new JsonException($"expected {token}, found {reader.TokenType}");
    }
}

/// <summary>A rectangle as a compact <c>[minX, minY, maxX, maxY]</c> array of nanometres.</summary>
internal sealed class RectConverter : JsonConverter<Rect>
{
    public override Rect Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        PointConverter.Expect(ref reader, JsonTokenType.StartArray);
        Span<long> v = stackalloc long[4];
        for (var i = 0; i < 4; ++i)
        {
            reader.Read();
            v[i] = reader.GetInt64();
        }
        reader.Read();
        PointConverter.Expect(ref reader, JsonTokenType.EndArray);
        return Rect.FromCorners(new(v[0], v[1]), new(v[2], v[3]));
    }

    public override void Write(Utf8JsonWriter writer, Rect value, JsonSerializerOptions options) =>
        writer.WriteRawValue(FormattableString.Invariant($"[{value.Min.X}, {value.Min.Y}, {value.Max.X}, {value.Max.Y}]"), skipInputValidation: true);
}

/// <summary>A component id as its GUID in 32 hex digits.</summary>
internal sealed class ComponentIdConverter : JsonConverter<ComponentId>
{
    public override ComponentId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(Guid.ParseExact(reader.GetString() ?? throw new JsonException("missing id"), "N"));

    public override void Write(Utf8JsonWriter writer, ComponentId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value.ToString("N"));
}

/// <summary>An element id as its GUID in 32 hex digits.</summary>
internal sealed class ElementIdConverter : JsonConverter<ElementId>
{
    public override ElementId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(Guid.ParseExact(reader.GetString() ?? throw new JsonException("missing id"), "N"));

    public override void Write(Utf8JsonWriter writer, ElementId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value.ToString("N"));
}
