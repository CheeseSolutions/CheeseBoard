using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Formats;

/// <summary>
/// Writes a schematic as a SPICE netlist (ngspice dialect, also read by LTspice and SpiceSharp): one element per part
/// from its <see cref="SpiceModel"/>, a DC source for every supply port named by a voltage (<c>+9V</c>), the models
/// the parts use, and <c>.op</c>. GND is node 0; other nets keep their names, reduced to letters, digits and _.
/// </summary>
public sealed class SpiceNetlistExporter : IExporter
{
    public string Id => "spice";

    public string Name => "SPICE netlist";

    public string Extension => ".cir";

    public ExportResult Export(Project project)
    {
        var netlist = Write(project);
        return new(netlist.Text, netlist.Warnings);
    }

    /// <summary>
    /// The netlist with another analysis than <c>.op</c> (the simulator uses <c>.tran</c>), and the SPICE node each net
    /// became.
    /// </summary>
    /// <param name="project">The schematic.</param>
    /// <param name="analysis">The analysis line.</param>
    /// <param name="supplyRise">
    /// For a run from power-on: the seconds the DC supplies take to come up from 0. A supply that is there at once, with
    /// every capacitor empty, is a step some circuits (direct-coupled stages) have no solution for. 0 leaves them plain DC.
    /// </param>
    public static SpiceNetlist Write(Project project, string analysis = ".op", double supplyRise = 0) => new Writer(project, analysis, supplyRise).Write();

    private sealed class Writer(Project project, string analysis, double supplyRise)
    {
        private readonly StringBuilder _elements = new();
        private readonly List<string> _models = [];
        private readonly HashSet<string> _modelNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly ImmutableArray<string>.Builder _warnings = ImmutableArray.CreateBuilder<string>();
        private readonly Dictionary<PinRef, string> _nodes = [];
        private readonly Netlist _netlist = SchematicNetlist.Compute(project);
        private readonly ImmutableDictionary<string, ElementPins>.Builder _elementPins = ImmutableDictionary.CreateBuilder<string, ElementPins>(StringComparer.OrdinalIgnoreCase);
        private readonly ImmutableHashSet<PinRef>.Builder _opaque = ImmutableHashSet.CreateBuilder<PinRef>();

        public SpiceNetlist Write()
        {
            var netNodes = NameNodes();
            foreach (var c in project.Schematic.Components.OrderBy(c => c.Designator, DesignatorComparer.Instance))
            {
                Element(c);
            }
            var rails = Rails(netNodes);

            var sb = new StringBuilder();
            sb.Append("* ").Append(project.Name).Append(" (exported by CheeseBoard)\n");
            sb.Append(_elements);
            if (rails.Length > 0) sb.Append("* Supplies\n").Append(rails);
            if (_models.Count > 0) sb.Append("* Models\n").Append(string.Join('\n', _models)).Append('\n');
            sb.Append(analysis == ".op" ? "* Analysis: the operating point; for a time run use e.g. .tran 10u 50m\n" : "* Analysis\n");
            sb.Append(analysis).Append("\n.end\n");
            return new(sb.ToString(), _warnings.ToImmutable(), netNodes.ToImmutableDictionary())
            {
                Elements = _elementPins.ToImmutable(),
                OpaquePins = _opaque.ToImmutable(),
            };
        }

        /// <summary>A SPICE node per net (GND is 0), and one per unconnected pin.</summary>
        private Dictionary<string, string> NameNodes()
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "0" };
            var byNet = new Dictionary<string, string>();
            foreach (var net in _netlist.Nets)
            {
                var node = net.Name is "GND" or "0" ? "0" : Unique(Sanitize(net.Name), used);
                byNet[net.Name] = node;
                foreach (var pin in net.Pins) _nodes[pin] = node;
            }
            if (!byNet.ContainsKey("GND")) _warnings.Add("there is no ground (GND): SPICE needs one as its reference");
            foreach (var pin in _netlist.Unconnected)
            {
                _nodes[pin] = Unique($"NC_{Sanitize(project.Schematic.Find(pin.Component)?.Designator ?? "X")}_{Sanitize(pin.Pin)}", used);
            }
            return byNet;
        }

        private void Element(SchematicComponent c)
        {
            var part = project.FindPart(c.PartId);
            // Files from before parts knew their SPICE mapping: take it from the built-in part of the same id.
            var spice = part?.Spice ?? BuiltInParts.Find(c.PartId)?.Spice;
            if (part is null || spice is null || spice.Kind == SpiceKind.None)
            {
                _elements.Append($"* {c.Designator} ({part?.Name ?? c.PartId}) is not simulated\n");
                return;
            }
            string[] Nodes(IEnumerable<string> pinNames) => [.. pinNames.Select(name => Node(c, part, name))];
            PinRef[] Pins(IEnumerable<string> pinNames) =>
                [.. pinNames.Select(name => new PinRef(c.Id, part.Symbol.Pins.FirstOrDefault(p => p.Name == name)?.Number ?? name))];
            var n = Nodes(spice.Pins);
            var pins = Pins(spice.Pins);
            var name = c.Designator;
            void Two(char letter, string value)
            {
                Line(Prefixed(letter, name), n, value);
                Pinned(Prefixed(letter, name), CurrentKind.TwoTerminal, pins);
            }
            switch (spice.Kind)
            {
                case SpiceKind.Resistor:
                    Two('R', Number(c, part, Unit.Ohm));
                    break;
                case SpiceKind.Capacitor:
                    Two('C', Number(c, part, Unit.Farad));
                    break;
                case SpiceKind.Inductor:
                    Two('L', Number(c, part, Unit.Henry));
                    break;
                case SpiceKind.Diode:
                    Two('D', DiodeModel(c, part));
                    break;
                case SpiceKind.Bjt:
                    Line(Prefixed('Q', name), n, DeviceModel(c, spice.Polarity));
                    Pinned(Prefixed('Q', name), CurrentKind.Bjt, pins);
                    break;
                case SpiceKind.Jfet:
                    Line(Prefixed('J', name), n, DeviceModel(c, spice.Polarity));
                    Pinned(Prefixed('J', name), CurrentKind.Jfet, pins);
                    break;
                case SpiceKind.Mosfet:
                    Line(Prefixed('M', name), [.. n, n[2]], DeviceModel(c, spice.Polarity));
                    Pinned(Prefixed('M', name), CurrentKind.Mosfet, pins);
                    break;
                case SpiceKind.VoltageSource:
                    Two('V', Supply(Number(c, part, Unit.Volt)));
                    break;
                case SpiceKind.SignalSource:
                    Two('V', Signal(c));
                    break;
                case SpiceKind.Potentiometer:
                    Potentiometer(c, part, n);
                    Pinned(Prefixed('R', name) + "_A", CurrentKind.TwoTerminal, [pins[0], pins[1]]);
                    Pinned(Prefixed('R', name) + "_B", CurrentKind.TwoTerminal, [pins[1], pins[2]]);
                    break;
                case SpiceKind.Switch:
                    Switch(c, n);
                    if (n.Length == 2)
                    {
                        Pinned(Prefixed('R', name), CurrentKind.TwoTerminal, pins);
                    }
                    else
                    {
                        Pinned(Prefixed('R', name) + "_1", CurrentKind.TwoTerminal, [pins[0], pins[1]]);
                        Pinned(Prefixed('R', name) + "_3", CurrentKind.TwoTerminal, [pins[0], pins[2]]);
                    }
                    break;
                case SpiceKind.Transformer:
                    Transformer(c, n);
                    Pinned(Prefixed('L', name) + "_P", CurrentKind.TwoTerminal, [pins[0], pins[1]]);
                    Pinned(Prefixed('L', name) + "_S", CurrentKind.TwoTerminal, [pins[2], pins[3]]);
                    break;
                case SpiceKind.Subcircuit:
                    // The simulator cannot tell the currents inside a subcircuit (a tube): its pins take what is left.
                    foreach (var pin in Pins(spice.Pins.Concat(spice.MoreUnits.SelectMany(u => u)))) _opaque.Add(pin);
                    var model = Subcircuit(c, spice.Pins.Length);
                    if (spice.MoreUnits.IsEmpty)
                    {
                        Line(Prefixed('X', name), n, model);
                        break;
                    }
                    Line(Prefixed('X', name) + "A", n, model);
                    for (var i = 0; i < spice.MoreUnits.Length; ++i)
                    {
                        Line(Prefixed('X', name) + (char)('B' + i), Nodes(spice.MoreUnits[i]), model);
                    }
                    break;
            }
        }

        private string Node(SchematicComponent c, Part part, string pinName)
        {
            var number = part.Symbol.Pins.FirstOrDefault(p => p.Name == pinName)?.Number ?? pinName;
            return _nodes.TryGetValue(new PinRef(c.Id, number), out var node) ? node : $"NC_{Sanitize(c.Designator)}_{Sanitize(pinName)}";
        }

        private void Pinned(string element, CurrentKind kind, PinRef[] pins) => _elementPins[element] = new(kind, [.. pins]);

        private void Line(string name, IEnumerable<string> nodes, string value) =>
            _elements.Append(name).Append(' ').Append(string.Join(' ', nodes)).Append(' ').Append(value).Append('\n');

        /// <summary>The component's value as a SPICE number, or the part's default (with a warning) if it is not one.</summary>
        private string Number(SchematicComponent c, Part part, Unit unit)
        {
            if (ValueText.TryParse(c.Value, unit, out var v)) return ValueText.FormatSpice(v);
            var fallback = ValueText.Parse(part.DefaultValue, unit) ?? 1;
            _warnings.Add($"{c.Designator}: \"{c.Value}\" is not a value in {unit.Symbol()}; used {part.DefaultValue}");
            return ValueText.FormatSpice(fallback);
        }

        private string DeviceModel(SchematicComponent c, string type)
        {
            var part = ModelName(c.Value, type);
            // A model name may not start with a digit everywhere (2N3904 reads as 2 nano): Q2N3904, D1N4148, as
            // vendor libraries write them.
            var name = char.IsAsciiDigit(part[0]) ? TypeLetter(type) + part : part;
            if (_modelNames.Add(name))
            {
                if (SpiceModels.Device(part) is { } known)
                {
                    _models.Add(known.Replace($".model {part} ", $".model {name} ", StringComparison.Ordinal));
                }
                else
                {
                    _models.Add(SpiceModels.Generic(name, type));
                    _warnings.Add($"{c.Designator}: no model for {c.Value}; a generic {type} stands in");
                }
            }
            return name;
        }

        private string DiodeModel(SchematicComponent c, Part part)
        {
            // A zener's value is its voltage (5V1); an LED's its colour; otherwise a part number.
            if (ValueText.TryParse(c.Value, Unit.Volt, out var bv) && bv > 0)
            {
                var zener = "DZ" + Sanitize(ValueText.FormatSpice(bv)).ToUpperInvariant();
                if (_modelNames.Add(zener)) _models.Add(SpiceModels.Zener(zener, bv));
                return zener;
            }
            if (part.Id == BuiltInParts.Diode(BuiltInParts.DiodeKind.Led).Id)
            {
                var led = SpiceModels.LedModelName(c.Value);
                if (_modelNames.Add(led)) _models.Add(SpiceModels.Device(led)!);
                return led;
            }
            return DeviceModel(c, "D");
        }

        private string Subcircuit(SchematicComponent c, int pins)
        {
            var name = ModelName(c.Value, "SUBCKT");
            if (_modelNames.Add(name))
            {
                if (SpiceModels.Subcircuit(name, pins) is { } body)
                {
                    _models.Add(body);
                }
                else
                {
                    _warnings.Add($"{c.Designator}: CheeseBoard has no model for {c.Value}; add a .subckt {name}");
                }
            }
            return name;
        }

        private static char TypeLetter(string type) => type switch
        {
            "NPN" or "PNP" => 'Q',
            "NJF" or "PJF" => 'J',
            "NMOS" or "PMOS" => 'M',
            _ => 'D',
        };

        private static string ModelName(string value, string type)
        {
            var name = Sanitize(value).ToUpperInvariant();
            return name.Length > 0 ? name : "DEFAULT_" + type;
        }

        // PULSE from 0 to the voltage, staying there for good (the simulator ends at 1e9 s).
        private string Supply(string volts) =>
            supplyRise > 0 ? $"DC {volts} PULSE(0 {volts} 0 {F(supplyRise)} {F(supplyRise)} 1e10 2e10)" : $"DC {volts}";

        private string Signal(SchematicComponent c)
        {
            if (!SignalSpec.TryParse(c.Value, out var s)) _warnings.Add($"{c.Designator}: \"{c.Value}\" is not a signal (like sine 100mV 1kHz); used {SignalSpec.Default.Amplitude * 1000} mV at 1 kHz");
            var (o, a, period) = (F(s.Offset), F(s.Amplitude), 1 / s.Frequency);
            return s.Waveform switch
            {
                Waveform.Dc => Supply(F(s.Offset + s.Amplitude)),
                Waveform.Square => $"DC {o} PULSE({F(s.Offset - s.Amplitude)} {F(s.Offset + s.Amplitude)} 0 1n 1n {F(period / 2)} {F(period)})",
                Waveform.Triangle => $"DC {o} PULSE({F(s.Offset - s.Amplitude)} {F(s.Offset + s.Amplitude)} 0 {F(period / 2)} {F(period / 2)} 1p {F(period)})",
                _ => $"DC {o} SIN({o} {a} {F(s.Frequency)})",
            };
        }

        private void Potentiometer(SchematicComponent c, Part part, string[] n)
        {
            var total = ValueText.Parse(c.Value, Unit.Ohm) ?? ValueText.Parse(part.DefaultValue, Unit.Ohm) ?? 10e3;
            var (a, b) = PotHalves(total, Position(c, 0.5));
            Line(Prefixed('R', c.Designator) + "_A", [n[0], n[1]], ValueText.FormatSpice(a));
            Line(Prefixed('R', c.Designator) + "_B", [n[1], n[2]], ValueText.FormatSpice(b));
        }

        private double Position(SchematicComponent c, double fallback)
        {
            if (!c.Properties.TryGetValue("position", out var text)) return fallback;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) && p is >= 0 and <= 1) return p;
            _warnings.Add($"{c.Designator}: position \"{text}\" is not between 0 and 1; used {F(fallback)}");
            return fallback;
        }

        private void Switch(SchematicComponent c, string[] n)
        {
            // Closed is 1 mΩ, open 1 GΩ (an open switch must not leave a node floating).
            var position = c.Properties.TryGetValue("position", out var p) ? p.Trim() : "";
            if (n.Length == 2)
            {
                var closed = position is not ("off" or "open" or "0");
                Line(Prefixed('R', c.Designator), n, closed ? "1m" : "1G");
                return;
            }
            var toThird = position == "3";
            Line(Prefixed('R', c.Designator) + "_1", [n[0], n[1]], toThird ? "1G" : "1m");
            Line(Prefixed('R', c.Designator) + "_3", [n[0], n[2]], toThird ? "1m" : "1G");
        }

        private void Transformer(SchematicComponent c, string[] n)
        {
            // The value is the turns ratio primary:secondary (10:1); 10 H of primary inductance.
            var ratio = 1.0;
            var parts = c.Value.Split(':');
            if (parts.Length == 2
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var np)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ns) && np > 0 && ns > 0)
            {
                ratio = np / ns;
            }
            else if (c.Value.Trim().Length > 0)
            {
                _warnings.Add($"{c.Designator}: \"{c.Value}\" is not a turns ratio (like 10:1); used 1:1");
            }
            var name = Prefixed('L', c.Designator);
            Line(name + "_P", [n[0], n[1]], "10");
            Line(name + "_S", [n[2], n[3]], ValueText.FormatSpice(10 / (ratio * ratio)));
            _elements.Append($"K{Sanitize(c.Designator)} {name}_P {name}_S 0.999\n");
        }

        /// <summary>A DC source to ground for each supply net named by a voltage, unless a source already drives it.</summary>
        private string Rails(Dictionary<string, string> netNodes)
        {
            var sb = new StringBuilder();
            var drivenNets = DrivenNets();
            foreach (var net in project.Schematic.Ports.Where(p => p.Style == PowerStyle.Rail).Select(p => p.Net).Distinct().Order(StringComparer.Ordinal))
            {
                if (!netNodes.TryGetValue(net, out var node) || drivenNets.Contains(net)) continue;
                if (!ValueText.TryParse(net, Unit.Volt, out var volts))
                {
                    _warnings.Add($"supply {net} does not name a voltage (like +9V): connect a voltage source to it");
                    continue;
                }
                sb.Append($"V_{node} {node} 0 {Supply(ValueText.FormatSpice(volts))}\n");
            }
            return sb.ToString();
        }

        /// <summary>Nets a voltage source part connects to ground.</summary>
        private HashSet<string> DrivenNets()
        {
            var driven = new HashSet<string>();
            foreach (var c in project.Schematic.Components)
            {
                var part = project.FindPart(c.PartId);
                var spice = part?.Spice ?? BuiltInParts.Find(c.PartId)?.Spice;
                if (part is null || spice?.Kind is not (SpiceKind.VoltageSource or SpiceKind.SignalSource)) continue;
                Net? NetOf(string pinName) =>
                    part.Symbol.Pins.FirstOrDefault(p => p.Name == pinName) is { } pin ? _netlist.NetOf(new PinRef(c.Id, pin.Number)) : null;
                if (NetOf(spice.Pins[1])?.Name == "GND" && NetOf(spice.Pins[0]) is { } plus) driven.Add(plus.Name);
                if (NetOf(spice.Pins[0])?.Name == "GND" && NetOf(spice.Pins[1]) is { } minus) driven.Add(minus.Name);
            }
            return driven;
        }
    }

    /// <summary>
    /// The two halves of a pot (pin 1 to the wiper, the wiper to pin 3) at a position from 0 to 1. The ends of the track
    /// keep a little resistance so neither half is a short.
    /// </summary>
    public static (double A, double B) PotHalves(double total, double position)
    {
        var min = Math.Max(total * 1e-4, 1e-3);
        return (Math.Max(total * position, min), Math.Max(total * (1 - position), min));
    }

    /// <summary>A closed switch's resistance; an open one is <see cref="SwitchOpen"/> (never infinite: no floating nodes).</summary>
    public const double SwitchClosed = 1e-3;

    public const double SwitchOpen = 1e9;

    /// <summary>A SPICE element name: the designator, with the element letter in front unless it already starts with it.</summary>
    public static string Prefixed(char letter, string designator)
    {
        var name = Sanitize(designator);
        return name.Length > 0 && char.ToUpperInvariant(name[0]) == letter ? name : letter + name;
    }

    /// <summary>A name with only letters, digits and _ (+ becomes P and - N at the start: +9V is P9V).</summary>
    public static string Sanitize(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; ++i)
        {
            var ch = name[i];
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (i == 0 && ch == '+') sb.Append('P');
            else if (i == 0 && ch == '-') sb.Append('N');
            else if (ch == '.') sb.Append('p');
            else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        }
        return sb.ToString().TrimEnd('_');
    }

    private static string Unique(string name, HashSet<string> used)
    {
        if (name.Length == 0) name = "N";
        var unique = name;
        for (var i = 2; !used.Add(unique); ++i) unique = $"{name}_{i}";
        return unique;
    }

    private static string F(double v) => v.ToString("0.#########", CultureInfo.InvariantCulture);
}

/// <summary>A SPICE netlist and how the schematic maps onto it.</summary>
/// <param name="Text">The netlist.</param>
/// <param name="Warnings">What was guessed or left out.</param>
/// <param name="Nodes">The SPICE node of each net, by net name (GND is 0).</param>
public sealed record SpiceNetlist(string Text, ImmutableArray<string> Warnings, ImmutableDictionary<string, string> Nodes)
{
    /// <summary>The schematic pins of each element whose currents the simulator can tell, by element name.</summary>
    public ImmutableDictionary<string, ElementPins> Elements { get; init; } = ImmutableDictionary<string, ElementPins>.Empty;

    /// <summary>Pins of subcircuits (tubes): the simulator cannot tell their currents.</summary>
    public ImmutableHashSet<PinRef> OpaquePins { get; init; } = [];
}

/// <summary>How to read an element's pin currents.</summary>
public enum CurrentKind
{
    /// <summary>A resistor, capacitor, inductor, diode or source: <c>i</c> into the first pin, out of the second.</summary>
    TwoTerminal,

    /// <summary>Collector, base, emitter: <c>ic</c>, <c>ib</c> and the rest out of the emitter.</summary>
    Bjt,

    /// <summary>Drain, gate, source: <c>id</c>, <c>ig</c> and the rest out of the source.</summary>
    Jfet,

    /// <summary>Drain, gate, source: <c>id</c> in at the drain and out at the source.</summary>
    Mosfet,
}

/// <summary>An element's schematic pins, in its node order, and how to read their currents.</summary>
public sealed record ElementPins(CurrentKind Kind, ImmutableArray<PinRef> Pins);
