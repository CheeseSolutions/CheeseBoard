using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Formats;

/// <summary>Where to look for the symbols and models an LTspice schematic names: beside it, and where LTspice keeps its own.</summary>
internal sealed class LtspiceFiles(string? folder)
{
    private static IEnumerable<string> Installed()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(local, "LTspice", "lib");
        yield return Path.Combine(home, "Documents", "LTspiceXVII", "lib");
        yield return Path.Combine(home, "Documents", "LTspice", "lib");
        yield return Path.Combine(home, "Library", "Application Support", "LTspice", "lib");
        yield return Path.Combine(home, ".wine", "drive_c", "Program Files", "LTC", "LTspiceXVII", "lib");
        yield return Path.Combine(home, ".wine", "drive_c", "users", Environment.UserName, "AppData", "Local", "LTspice", "lib");
    }

    /// <summary>A symbol's text (OpAmps\LT1001), or null.</summary>
    public string? Symbol(string name) => Find(name.Replace('\\', '/') + ".asy", "sym");

    /// <summary>A model library's text, or null.</summary>
    public string? Library(string name) => Find(name.Trim().Trim('"').Replace('\\', '/'), "sub", "cmp");

    private string? Find(string relative, params string[] folders)
    {
        if (folder is null) return null;
        var candidates = new[] { Path.Combine(folder, relative), Path.Combine(folder, Path.GetFileName(relative)) }
            .Concat(Installed().SelectMany(i => folders.Select(f => Path.Combine(i, f, relative))));
        foreach (var path in candidates)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length < 20_000_000) return LtspiceSchematic.Decode(File.ReadAllBytes(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // As if it were not there.
            }
        }
        return null;
    }
}

/// <summary>
/// Reads LTspice schematics (<c>.asc</c>) as they are drawn: wires, labels and parts stay in their places. Values with
/// parameters are worked out, and <c>.model</c>, <c>.subckt</c> and included libraries go with the parts that use them.
/// </summary>
internal static partial class LtspiceSchematic
{
    private sealed class Symbol(string name, long x, long y, string orientation)
    {
        public string Name { get; } = name;

        public long X { get; } = x;

        public long Y { get; } = y;

        public string Orientation { get; } = orientation;

        public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string Designator => Attributes.GetValueOrDefault("InstName", "?");

        public string Value => Attributes.GetValueOrDefault("Value", "").Trim();
    }

    /// <summary>LTspice writes Latin-1, UTF-8 or UTF-16 without saying which.</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length > 3 && bytes[1] == 0 && bytes[3] == 0) return Encoding.Unicode.GetString(bytes);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <exception cref="FormatException">It is not an LTspice schematic.</exception>
    public static SchematicImport Read(string text, string name, LtspiceFiles files)
    {
        if (!text.TrimStart().StartsWith("Version", StringComparison.OrdinalIgnoreCase) || !text.Contains("SHEET", StringComparison.Ordinal)) throw new FormatException("it is not an LTspice schematic");
        var wires = new List<(long X1, long Y1, long X2, long Y2)>();
        var flags = new List<(long X, long Y, string Name)>();
        var symbols = new List<Symbol>();
        var directives = new StringBuilder();
        static long N(string s) => long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) && Math.Abs(v) < 10_000_000 ? v : throw new FormatException($"\"{s}\" is not a coordinate");
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var w = line.Split(' ');
            switch (w)
            {
                case ["WIRE", var x1, var y1, var x2, var y2, ..]:
                    wires.Add((N(x1), N(y1), N(x2), N(y2)));
                    break;
                case ["FLAG", var x, var y, .. var rest]:
                    flags.Add((N(x), N(y), string.Join(' ', rest).Trim()));
                    break;
                case ["SYMBOL", .. var path, var x, var y, var orientation]:
                    symbols.Add(new(string.Join(' ', path), N(x), N(y), orientation.Trim()));
                    break;
                case ["SYMATTR", var attribute, .. var rest] when symbols.Count > 0:
                    symbols[^1].Attributes[attribute] = string.Join(' ', rest);
                    break;
                case ["TEXT", _, _, _, _, ..]:
                    if (line.IndexOf('!', StringComparison.Ordinal) is > 0 and var at) directives.Append(line[(at + 1)..].Replace("\\n", "\n", StringComparison.Ordinal)).Append('\n');
                    break;
            }
        }
        if (symbols.Count == 0 && wires.Count == 0) throw new FormatException("the schematic is empty");
        return new Reader(wires, flags, symbols, directives.ToString(), files).Read(name);
    }

    private sealed class Reader
    {
        private readonly List<(long X1, long Y1, long X2, long Y2)> _wires;
        private readonly List<(long X, long Y, string Name)> _flags;
        private readonly List<Symbol> _symbols;
        private readonly LtspiceFiles _files;
        private readonly LtspiceExpressions _parameters;
        private readonly ImmutableArray<Part> _models;
        private readonly ImmutableArray<string>.Builder _warnings = ImmutableArray.CreateBuilder<string>();
        private readonly int _scale = 1;
        private readonly double _unit;

        public Reader(List<(long, long, long, long)> wires, List<(long, long, string)> flags, List<Symbol> symbols, string directives, LtspiceFiles files)
        {
            (_wires, _flags, _symbols, _files) = (wires, flags, symbols, files);
            // 16 units are a grid step; a drawing on half of that (or less) is enlarged, so that everything is on our grid.
            long[] all = [.. _wires.SelectMany(w => new[] { w.X1, w.Y1, w.X2, w.Y2 }), .. _flags.SelectMany(f => new[] { f.X, f.Y }), .. symbols.SelectMany(s => new[] { s.X, s.Y })];
            while (_scale < 16 && all.Any(v => v % (16 / _scale) != 0)) _scale *= 2;
            _unit = Units.SchematicGrid * _scale / 16.0;
            _parameters = new(directives);
            var libraries = new StringBuilder(directives);
            foreach (Match m in IncludeLine().Matches(directives))
            {
                if (files.Library(m.Groups[1].Value) is { } library) libraries.Append('\n').Append(library);
                // LTspice's own stand-ins for op-amps are not needed: ours stand in.
                else if (!m.Groups[1].Value.Contains("opamp.sub", StringComparison.OrdinalIgnoreCase)) _warnings.Add($"the library {m.Groups[1].Value.Trim()} was not found beside the schematic");
            }
            try
            {
                _models = SpiceLibrary.ReadParts(libraries.ToString(), []);
            }
            catch (FormatException)
            {
                _models = [];
            }
            if (CouplingLine().IsMatch(directives)) _warnings.Add("coupled inductors (K lines) come over as single ones: a transformer has to be put in by hand");
        }

        public SchematicImport Read(string name)
        {
            var project = Project.Empty with { Name = name };
            var components = ImmutableArray.CreateBuilder<SchematicComponent>();
            var missing = new List<string>();
            var designators = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in _symbols)
            {
                if (PartFor(s) is not { } found)
                {
                    missing.Add($"{s.Designator} ({s.Name})");
                    continue;
                }
                var part = LtspiceParts.Scaled(LtspiceParts.WithLeads(found.Part, found.Value), _scale);
                // Models make parts of one symbol different.
                for (var n = 2; project.FindPart(part.Id) is { } other && !Equals(other.Spice?.Model, part.Spice?.Model); ++n) part = part with { Id = $"{part.Id.Split('~')[0]}~{n}" };
                project = project.WithPart(project.FindPart(part.Id) ?? part);
                components.Add(new(ComponentId.New(), part.Id, Designator(s.Designator, part.ReferencePrefix, designators), found.Value, PlacementOf(s)));
            }
            if (missing.Count > 0) _warnings.Add($"left out, as their symbols are not known: {string.Join(", ", missing)}. With their .asy files beside the schematic they come over");
            var wires = _wires.Where(w => (w.X1, w.Y1) != (w.X2, w.Y2)).Select(w => new Wire(ElementId.New(), At(w.X1, w.Y1), At(w.X2, w.Y2))).ToImmutableArray();
            var labels = ImmutableArray.CreateBuilder<NetLabel>();
            var ports = ImmutableArray.CreateBuilder<PowerPort>();
            foreach (var (x, y, net) in _flags)
            {
                var at = At(x, y);
                if (net is "0") ports.Add(new(ElementId.New(), "GND", at, PowerStyle.Ground));
                else if (net.Length > 0) labels.Add(new(ElementId.New(), net, at, AwayFrom(at, wires)));
            }
            return new(project with { Schematic = new(components.ToImmutable(), wires, labels.ToImmutable(), ports.ToImmutable()) }, _warnings.ToImmutable());
        }

        // LTspice takes any name ("+Vcc"); ours are letters, digits and _, each once.
        private static string Designator(string name, string prefix, HashSet<string> taken)
        {
            var clean = string.Concat(name.Select(c => c switch { '+' => "P", '-' => "N", _ when char.IsAsciiLetterOrDigit(c) => c.ToString(), _ => "_" })).Trim('_');
            if (clean.Length == 0) clean = prefix;
            var unique = clean;
            for (var n = 2; !taken.Add(unique); ++n) unique = $"{clean}_{n}";
            return unique;
        }

        private Point At(long x, long y) => new((long)(x * _unit), (long)(y * _unit));

        // LTspice turns first and mirrors then; ours mirrors first, so a mirrored quarter turn goes the other way.
        private Transform PlacementOf(Symbol s)
        {
            var mirrored = s.Orientation.StartsWith('M');
            var turn = s.Orientation.Length > 1 ? s.Orientation[1..] switch { "90" => Rotation.R90, "180" => Rotation.R180, "270" => Rotation.R270, _ => Rotation.R0 } : Rotation.R0;
            return new(At(s.X, s.Y), mirrored ? turn.Inverse() : turn, mirrored);
        }

        // A label reads away from its wire.
        private static Rotation AwayFrom(Point at, ImmutableArray<Wire> wires)
        {
            foreach (var w in wires)
            {
                if (w.A != at && w.B != at) continue;
                var d = at - (w.A == at ? w.B : w.A);
                if (d.X != 0) return d.X > 0 ? Rotation.R0 : Rotation.R180;
                return d.Y > 0 ? Rotation.R90 : Rotation.R270;
            }
            return Rotation.R0;
        }

        private (Part Part, string Value)? PartFor(Symbol s)
        {
            var name = s.Name.Split('\\', '/')[^1];
            var upper = name.ToUpperInvariant();
            // A symbol beside the schematic may go by a standard name; what LTspice installs has ours.
            var standard = LtspiceParts.Standard(name);
            var value = s.Value;
            switch (upper)
            {
                case "VOLTAGE" or "SIGNAL" or "BATTERY" or "CELL":
                    return Source(s);
                case "CURRENT":
                    return CurrentSource(s, standard!);
                case "E" or "E2" or "G" or "G2":
                    var gain = Number(value, out var g) ? g : 1;
                    if (!Number(value, out _)) Warn(s, $"\"{value}\" is not a gain; used 1");
                    return (standard! with { Spice = standard.Spice! with { Model = Model($"{(upper[0] == 'E' ? "VCVS" : "VCCS")}_{Word(gain)}", "OP OM CP CM", $"{upper[0]}1 OP OM CP CM {F(gain)}") } }, F(gain));
                case "OPAMP":
                    return (standard!, "ideal");
            }
            if (standard is { ValueUnit: var unit } && unit != Unit.None)
            {
                if (value.Length == 0 || value is "R" or "C" or "L")
                {
                    Warn(s, $"it has no value; {standard.DefaultValue} is put in");
                    return (standard, standard.DefaultValue);
                }
                if (Number(value, out var v)) return (standard, Text(value, v, unit));
                Warn(s, $"its value \"{value}\" cannot be worked out; {standard.DefaultValue} is put in");
                return (standard, standard.DefaultValue);
            }
            if (value.Length == 0) value = name;
            // The model's name may be the value or an attribute of its own.
            var wanted = new[] { value, s.Attributes.GetValueOrDefault("SpiceModel", ""), name }.Select(v => v.Split(' ')[0]).Where(v => v.Length > 0);
            var model = wanted.Select(w => _models.FirstOrDefault(m => string.Equals(m.Name, w, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(m => m is not null);
            if (standard is not null)
            {
                // "NPN", "D": LTspice's ideal one, whose name is the symbol's.
                var shown = value.Split(' ')[0];
                return model?.Spice is { } own && own.Kind == standard.Spice!.Kind ? (standard with { Spice = WithNodes(standard.Spice, own) }, model.Name) : (standard, shown);
            }
            var part = _files.Symbol(s.Name) is { } text ? LtspiceParts.Parse(text, name) : null;
            var folder = s.Name.Split('\\', '/')[0].ToUpperInvariant();
            if (part is null && (folder is "OPAMPS" || upper is "OPAMP2" or "UNIVERSALOPAMPS2"))
            {
                // Which of the two drawings it is shows in which one meets the wires; neither: it is something else.
                part = new[] { LtspiceParts.OpAmp(supplies: true), LtspiceParts.OpAmp(supplies: true, centred: true) }.MaxBy(p => Meets(p, s))!;
                if (upper is not "OPAMP2" && Meets(part, s) < 3) part = null;
            }
            if (part is null) return null;
            if (part.Spice is null && model?.Spice is { Kind: SpiceKind.Subcircuit } sub && sub.Model is not null && _models.Contains(model))
            {
                part = part with { Spice = new(SpiceKind.Subcircuit, [.. part.Symbol.Pins.Select(p => p.Name)]) { Model = sub.Model } };
            }
            else if (part.Spice is not null && model?.Spice?.Model is { } amp)
            {
                part = part with { Spice = new(SpiceKind.Subcircuit, ["+", "-", "V+", "V-", "OUT"]) { Model = amp } };
            }
            if (part.Spice is null) Warn(s, $"there is no model for {name}, so it is not simulated");
            return (part, value.Split(' ')[0]);
        }

        // How many of a part's pins are on a wire or label.
        private int Meets(Part part, Symbol s)
        {
            var (scaled, placement) = (LtspiceParts.Scaled(part, _scale), PlacementOf(s));
            return scaled.Symbol.Pins.Select(p => placement.Apply(p.Position)).Count(at =>
                _flags.Any(f => At(f.X, f.Y) == at) || _wires.Any(w => Rect.FromCorners(At(w.X1, w.Y1), At(w.X2, w.Y2)).Contains(at)));
        }

        // The subcircuit's nodes are in LTspice's pin order, which is not ours for an op-amp.
        private static SpiceModel WithNodes(SpiceModel ours, SpiceModel own) => ours with
        {
            Pins = ours.Pins.Length == 5 ? ["+", "-", "V+", "V-", "OUT"] : ours.Pins,
            Polarity = own.Polarity,
            Model = own.Model,
        };

        private (Part, string)? Source(Symbol s)
        {
            var name = s.Name.Split('\\', '/')[^1];
            var value = s.Value;
            Part signal = LtspiceParts.Standard("signal")!, dc = LtspiceParts.Standard(name.Equals("signal", StringComparison.OrdinalIgnoreCase) ? "voltage" : name)!;
            if (name.Equals("cell", StringComparison.OrdinalIgnoreCase)) signal = dc;
            (Part, string) Signal(Waveform waveform, double amplitude, double frequency, double offset) =>
                (signal, new SignalSpec(waveform, Math.Abs(amplitude), frequency, offset).ToText());
            if (FunctionText().Match(value) is { Success: true } m)
            {
                var a = Arguments(m.Groups[2].Value);
                double Arg(int i, double fallback) => i < a.Count ? a[i] : fallback;
                switch (m.Groups[1].Value.ToUpperInvariant())
                {
                    case "SINE" or "SIN" when Arg(2, 1000) > 0:
                        return Signal(Waveform.Sine, Arg(1, 0), Arg(2, 1000), Arg(0, 0));
                    case "PULSE" when Arg(6, 0) > 0:
                        // Long edges make it a triangle.
                        var waveform = Arg(3, 0) + Arg(4, 0) > Arg(6, 0) * 0.5 ? Waveform.Triangle : Waveform.Square;
                        if (Math.Abs(Arg(5, 0) - (Arg(6, 0) / 2)) > Arg(6, 0) * 0.1 && waveform == Waveform.Square) Warn(s, "its pulses come over as an even square wave");
                        return Signal(waveform, (Arg(1, 0) - Arg(0, 0)) / 2, 1 / Arg(6, 0), (Arg(0, 0) + Arg(1, 0)) / 2);
                }
                Warn(s, $"{m.Groups[1].Value} is not a signal CheeseBoard has; it holds {F(a.Count > 1 ? a[1] : 0)} V");
                return (dc, F(a.Count > 1 ? a[1] : 0) + "V");
            }
            var first = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (first.Length > 0 && first[0].Equals("DC", StringComparison.OrdinalIgnoreCase)) first = first[1..];
            if (first.Length == 0 || first[0].Equals("AC", StringComparison.OrdinalIgnoreCase) || value.StartsWith("wavefile", StringComparison.OrdinalIgnoreCase))
            {
                // Only there for an AC analysis, or a recording: a signal to start with.
                if (value.StartsWith("wavefile", StringComparison.OrdinalIgnoreCase)) Warn(s, "the sound file is not taken over; Listen can play one through it");
                return (signal, SignalSpec.Default.ToText());
            }
            if (Number(first[0].StartsWith('{') ? value : first[0], out var v)) return (dc, Text(first[0], v, Unit.Volt));
            Warn(s, $"its value \"{value}\" cannot be worked out; it is 0 V");
            return (dc, "0V");
        }

        private (Part, string)? CurrentSource(Symbol s, Part part)
        {
            var value = s.Value.StartsWith("DC ", StringComparison.OrdinalIgnoreCase) ? s.Value[3..] : s.Value;
            if (!Number(value, out var amps))
            {
                if (FunctionText().Match(value) is { Success: true } m && Arguments(m.Groups[2].Value) is [var offset, ..]) amps = offset;
                Warn(s, $"CheeseBoard has only steady current sources; it gives {F(amps)} A");
            }
            return (part with { Spice = part.Spice! with { Model = Model($"ISRC_{Word(amps)}", "P N", $"I1 P N DC {F(amps)}") } }, ValueText.FormatSpice(amps));
        }

        private static EmbeddedModel Model(string name, string nodes, string line) => new(name, $".subckt {name} {nodes}\n{line}\n.ends {name}");

        private static string Word(double v) => string.Concat(F(v).Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_'));

        private static string F(double v) => v.ToString("G9", CultureInfo.InvariantCulture);

        private void Warn(Symbol s, string what) => _warnings.Add($"{s.Designator}: {what}");

        private bool Number(string text, out double value) => _parameters.TryEvaluate(text, out value);

        private List<double> Arguments(string text) => [.. ArgumentText().Matches(text).Select(a => Number(a.Value, out var v) ? v : 0)];

        // As written where we read the same in it ("4k7"), else the number ("10M" is 10 milli in LTspice).
        private static string Text(string written, double value, Unit unit)
        {
            written = written.Split(' ')[0];
            return ValueText.TryParse(written, unit, out var ours) && Math.Abs(ours - value) <= Math.Abs(value) * 1e-9 ? written : ValueText.FormatSpice(value).Replace("meg", "M", StringComparison.Ordinal);
        }
    }

    [GeneratedRegex(@"^\s*\.(?:inc|include|lib)\s+(.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex IncludeLine();

    [GeneratedRegex(@"^\s*K\S*\s+L\S+\s+L\S+", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex CouplingLine();

    [GeneratedRegex(@"^\s*([A-Za-z]+)\s*\(([^)]*)\)?")]
    private static partial Regex FunctionText();

    [GeneratedRegex(@"\{[^}]*\}|[^\s,]+")]
    private static partial Regex ArgumentText();
}
