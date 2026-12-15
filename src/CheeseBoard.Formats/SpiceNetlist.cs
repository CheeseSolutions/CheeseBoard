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
    /// <param name="tieIslands">
    /// Whether a part of the circuit that nothing connects to ground (a switch's unused pole, a transformer's open
    /// secondary) gets a path there of 1 TΩ: without one a simulator refuses the whole circuit.
    /// </param>
    public static SpiceNetlist Write(Project project, string analysis = ".op", double supplyRise = 0, bool tieIslands = false) =>
        new Writer(project, analysis, supplyRise, tieIslands).Write();

    private sealed class Writer(Project project, string analysis, double supplyRise, bool tieIslands)
    {
        // Nodes joined by something that carries a direct current.
        private readonly List<(string A, string B)> _joined = [];
        private readonly StringBuilder _elements = new();
        private readonly List<string> _models = [];
        private readonly HashSet<string> _modelNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _embedded = new(StringComparer.OrdinalIgnoreCase);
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
            if (tieIslands && netNodes.ContainsKey("GND")) TieIslands();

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
            var spice = project.SpiceOf(c);
            if (part is null || spice is null || spice.Kind == SpiceKind.None)
            {
                _elements.Append($"* {c.Designator} ({part?.Name ?? c.PartId}) is not simulated\n");
                return;
            }
            string[] Nodes(IEnumerable<string> pinNames) => [.. pinNames.Select(name => Node(c, part, name))];
            PinRef[] Pins(IEnumerable<string> pinNames) => [.. pinNames.Select(name => PinOf(c, part, name))];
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
                    Two('D', spice.Model is { } own ? Embedded(c, own) : DiodeModel(c, part));
                    break;
                case SpiceKind.Bjt:
                    Line(Prefixed('Q', name), n, DeviceModel(c, spice.Polarity, spice.Model));
                    Pinned(Prefixed('Q', name), CurrentKind.Bjt, pins);
                    break;
                case SpiceKind.Jfet:
                    Line(Prefixed('J', name), n, DeviceModel(c, spice.Polarity, spice.Model));
                    Pinned(Prefixed('J', name), CurrentKind.Jfet, pins);
                    break;
                case SpiceKind.Mosfet:
                    Line(Prefixed('M', name), [.. n, n[2]], DeviceModel(c, spice.Polarity, spice.Model));
                    Pinned(Prefixed('M', name), CurrentKind.Mosfet, pins);
                    break;
                case SpiceKind.VoltageSource:
                    Two('V', Supply(Number(c, part, Unit.Volt)));
                    break;
                case SpiceKind.SignalSource:
                    Two('V', Signal(c));
                    break;
                case SpiceKind.Potentiometer or SpiceKind.Switch or SpiceKind.LightResistor or SpiceKind.Thermistor:
                    Input(c, part, spice);
                    break;
                case SpiceKind.Transformer:
                    Transformer(c, n);
                    Pinned(Prefixed('L', name) + "_P", CurrentKind.TwoTerminal, [pins[0], pins[1]]);
                    Pinned(Prefixed('L', name) + "_S", CurrentKind.TwoTerminal, [pins[2], pins[3]]);
                    break;
                case SpiceKind.Behaviour:
                    Behaviour(c, part, spice);
                    break;
                case SpiceKind.Subcircuit:
                    // The simulator cannot tell the currents inside a subcircuit (a tube): its pins take what is left.
                    foreach (var pin in Pins(spice.Pins.Concat(spice.MoreUnits.SelectMany(u => u)))) _opaque.Add(pin);
                    var model = spice.Model is { } body ? Embedded(c, body) : Subcircuit(c, spice.Pins.Length);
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

        /// <summary>The element that drives an output of a programmed part, by the pin's number.</summary>
        private void Behaviour(SchematicComponent c, Part part, SpiceModel spice)
        {
            foreach (var pin in part.Symbol.Pins)
            {
                _opaque.Add(new(c.Id, pin.Number));
                var node = Node(c, part, pin.Number);
                var name = BehaviourSource(c.Designator, pin.Number)[1..];
                if (pin.Type == PinType.Output)
                {
                    Line("V" + name, [$"{name}_D", "0"], "DC 0");
                    Line("R" + name, [$"{name}_D", node], ValueText.FormatSpice(Math.Max(spice.OutputOhms, 1e-3)));
                }
                else if (node != "0")
                {
                    Line("R" + name, [node, "0"], "1G");
                }
            }
            // The text goes to other simulators only for this analysis; our own puts the behaviour in.
            if (analysis == ".op") _warnings.Add($"{c.Designator} is programmed: only CheeseBoard's simulator runs it; here its outputs stay at 0 V");
        }

        private static PinRef PinOf(SchematicComponent c, Part part, string pinName) =>
            new(c.Id, part.Symbol.Pins.FirstOrDefault(p => p.Name == pinName)?.Number ?? pinName);

        private string Node(SchematicComponent c, Part part, string pinName)
        {
            var number = part.Symbol.Pins.FirstOrDefault(p => p.Name == pinName)?.Number ?? pinName;
            return _nodes.TryGetValue(new PinRef(c.Id, number), out var node) ? node : $"NC_{Sanitize(c.Designator)}_{Sanitize(pinName)}";
        }

        private void Pinned(string element, CurrentKind kind, PinRef[] pins) => _elementPins[element] = new(kind, [.. pins]);

        private void Line(string name, string[] nodes, string value)
        {
            _elements.Append(name).Append(' ').Append(string.Join(' ', nodes)).Append(' ').Append(value).Append('\n');
            // A capacitor and a MOSFET's gate pass none; a subcircuit does not say, so its nodes count as apart.
            (int, int)[] joins = name[0] switch
            {
                'C' or 'X' => [],
                'M' => [(0, 2)],
                'Q' or 'J' => [(0, 1), (1, 2)],
                _ => [(0, 1)],
            };
            foreach (var (a, b) in joins) _joined.Add((nodes[a], nodes[b]));
            foreach (var node in nodes) _joined.Add((node, node));
        }

        private void TieIslands()
        {
            var islands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string Root(string node)
            {
                while (islands.TryGetValue(node, out var up) && up != node) node = up;
                return node;
            }
            foreach (var (a, b) in _joined)
            {
                var (from, to) = (Root(a), Root(b));
                // Ground is always the root of its own.
                if (to == "0") (from, to) = (to, from);
                islands[to] = islands[from] = from;
            }
            var count = 0;
            foreach (var node in islands.Keys.Where(n => n != "0" && Root(n) == n).Order(StringComparer.Ordinal))
            {
                _elements.Append($"R_ISLAND{++count} {node} 0 1T\n");
            }
        }

        /// <summary>The component's value as a SPICE number, or the part's default (with a warning) if it is not one.</summary>
        private string Number(SchematicComponent c, Part part, Unit unit)
        {
            if (ValueText.TryParse(c.Value, unit, out var v)) return ValueText.FormatSpice(v);
            var fallback = ValueText.Parse(part.DefaultValue, unit) ?? 1;
            _warnings.Add($"{c.Designator}: \"{c.Value}\" is not a value in {unit.Symbol()}; used {part.DefaultValue}");
            return ValueText.FormatSpice(fallback);
        }

        // A model the part brings along. Two parts may bring different ones of the same name: the first one wins.
        private string Embedded(SchematicComponent c, EmbeddedModel model)
        {
            var text = tieIslands ? SpiceLibrary.ForSimulator(model.Text) : model.Text;
            text = SpiceLibrary.WithLetters(text, out var names);
            foreach (var (name, definition) in SpiceLibrary.Split(text))
            {
                if (_modelNames.Add(name))
                {
                    _models.Add(definition);
                    _embedded[name] = definition;
                }
                else if (_embedded.GetValueOrDefault(name) != definition)
                {
                    _warnings.Add($"{c.Designator}: there is already a different model called {name}; that one is used");
                }
            }
            return names.GetValueOrDefault(model.Name, model.Name);
        }

        private string DeviceModel(SchematicComponent c, string type, EmbeddedModel? own = null)
        {
            if (own is not null) return Embedded(c, own);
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
            // A name of only digits (7805) would be read as a number.
            if (name.All(char.IsAsciiDigit)) name = "U" + name;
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

        /// <summary>What a person operates: the resistors it is in the position it starts in.</summary>
        private void Input(SchematicComponent c, Part part, SpiceModel spice)
        {
            var device = InputDevice.Of(part, spice, c)!;
            if (device.Problem is { } problem) _warnings.Add($"{c.Designator}: {problem}");
            var readable = spice.Kind switch
            {
                SpiceKind.Potentiometer => PotValue.TryParse(c.Value, out _),
                SpiceKind.LightResistor or SpiceKind.Thermistor => ValueText.TryParse(c.Value, Unit.Ohm, out _),
                _ => true,
            };
            if (!readable) _warnings.Add($"{c.Designator}: \"{c.Value}\" is not a value in Ω; used {part.DefaultValue}");
            foreach (var r in device.At(device.Start))
            {
                var name = Prefixed('R', c.Designator) + r.Suffix;
                Line(name, [Node(c, part, r.PinA), Node(c, part, r.PinB)], ValueText.FormatSpice(r.Ohms));
                Pinned(name, CurrentKind.TwoTerminal, [PinOf(c, part, r.PinA), PinOf(c, part, r.PinB)]);
            }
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
                _joined.Add((node, "0"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Nets a source part feeds: connected to ground by it, or behind a protection diode or a choke from there, so
        /// that such a diode does its work in the simulation.
        /// </summary>
        private HashSet<string> DrivenNets()
        {
            var driven = new HashSet<string>(StringComparer.Ordinal);
            var fed = new Queue<(string Net, bool Positive)>();
            var passes = new List<(SpiceKind Kind, string? A, string? B)>();
            foreach (var c in project.Schematic.Components)
            {
                var part = project.FindPart(c.PartId);
                var spice = project.SpiceOf(c);
                // A regulator makes the supply its output is named: no ideal source beside it.
                foreach (var pin in (part?.Symbol.Pins ?? []).Where(p => p.Type == PinType.PowerOut && spice is not null))
                {
                    if (_netlist.NetOf(new PinRef(c.Id, pin.Number)) is { } net) driven.UnionWith(net.Names);
                }
                if (part is null || spice?.Kind is not (SpiceKind.VoltageSource or SpiceKind.SignalSource or SpiceKind.Diode or SpiceKind.Inductor)) continue;
                string? NetOf(string pinName) =>
                    part.Symbol.Pins.FirstOrDefault(p => p.Name == pinName || p.Number == pinName) is { } pin ? _netlist.NetOf(new PinRef(c.Id, pin.Number))?.Name : null;
                var (a, b) = (NetOf(spice.Pins[0]), NetOf(spice.Pins[1]));
                if (spice.Kind is SpiceKind.Diode or SpiceKind.Inductor)
                {
                    passes.Add((spice.Kind, a, b));
                    continue;
                }
                if (b == "GND" && a is not null) Feed(a, true, spice.Kind);
                if (a == "GND" && b is not null) Feed(b, false, spice.Kind);
            }
            void Feed(string net, bool positive, SpiceKind by)
            {
                if (driven.Add(net) && by != SpiceKind.SignalSource) fed.Enqueue((net, positive));
            }
            while (fed.TryDequeue(out var from))
            {
                foreach (var (kind, a, b) in passes)
                {
                    // Forward through a diode: out at the cathode of a positive supply, at the anode of a negative one.
                    if (a == from.Net && b is not (null or "GND") && (kind == SpiceKind.Inductor || from.Positive)) Feed(b, from.Positive, kind);
                    if (b == from.Net && a is not (null or "GND") && (kind == SpiceKind.Inductor || !from.Positive)) Feed(a, from.Positive, kind);
                }
            }
            return driven;
        }
    }

    /// <summary>The name of the source that drives an output pin of a programmed part.</summary>
    public static string BehaviourSource(string designator, string pin) => $"VB_{Sanitize(designator)}_{Sanitize(pin)}";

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
