using System.Collections.Immutable;
using CheeseBoard.Core.Connectivity;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Geometry;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Checks;

/// <summary>
/// The electrical rules check: mistakes in a schematic that stop it working or simulating. Codes are stable:
/// <list type="bullet">
/// <item>ERC001 a pin is not connected (an error for a power pin)</item>
/// <item>ERC002 a net reaches only one pin</item>
/// <item>ERC003 a wire ends in the air</item>
/// <item>ERC004 several outputs drive one net</item>
/// <item>ERC005 different supplies (or a supply and ground) are joined; two labels name one net</item>
/// <item>ERC006 a source is shorted</item>
/// <item>ERC007 a source's voltage differs from the supply it drives</item>
/// <item>ERC008 a power pin has no supply</item>
/// <item>ERC009 a value is missing or not understood</item>
/// <item>ERC010 two components share a designator</item>
/// <item>ERC011 there is no ground</item>
/// <item>ERC012 a supply's name is not a voltage and nothing drives it</item>
/// <item>ERC013 a component is not annotated (R?)</item>
/// <item>ERC014 a label or supply connects to no pin</item>
/// <item>ERC015 all of a part's pins are on one net</item>
/// <item>ERC016 a transistor's leads are in another order than its part number has them</item>
/// </list>
/// Missing simulation models are reported by the SPICE export, which knows the model library.
/// </summary>
public sealed class Erc : ICheck
{
    public static Erc Instance { get; } = new();

    /// <summary>Runs the check on a project, most severe first.</summary>
    public static ImmutableArray<Diagnostic> Check(Project project) =>
        [.. Instance.Run(new CheckContext(project)).OrderByDescending(d => d.Severity).ThenBy(d => d.Code, StringComparer.Ordinal)];

    public IEnumerable<Diagnostic> Run(CheckContext context)
    {
        var c = new Context(context.Project, context.Netlist);
        return [
            .. UnconnectedPins(c), .. SinglePinNets(c), .. DanglingWires(c), .. SeveralOutputs(c), .. JoinedNames(c),
            .. Sources(c), .. UnsuppliedPowerPins(c), .. Values(c), .. Designators(c), .. Ground(c), .. Supplies(c), .. LoneNames(c),
            .. Shorted(c), .. LeadOrders(c),
        ];
    }

    private sealed class Context(Project project, Netlist netlist)
    {
        public Project Project { get; } = project;

        public Netlist Netlist { get; } = netlist;

        public Schematic Schematic => Project.Schematic;

        public (SchematicComponent Component, SymbolPin Pin, Point At)? Pin(PinRef pin)
        {
            var component = Schematic.Find(pin.Component);
            if (component is null || Project.FindPart(component.PartId)?.Symbol.FindPin(pin.Pin) is not { } symbolPin) return null;
            return (component, symbolPin, component.Placement.Apply(symbolPin.Position));
        }

        /// <summary>R1 pin 2, or Q1 pin B when the pin has a name.</summary>
        public string Describe(PinRef pin) =>
            Pin(pin) is { } p ? $"{p.Component.Designator} pin {(p.Pin.Name.Length > 0 ? p.Pin.Name : p.Pin.Number)}" : pin.Pin;

        public SpiceModel? Spice(SchematicComponent component) =>
            Project.SpiceOf(component);

        /// <summary>The net of a component's pin by its name, or null.</summary>
        public Net? NetOf(SchematicComponent component, string pinName) =>
            Project.FindPart(component.PartId)?.Symbol.Pins.FirstOrDefault(p => p.Name == pinName) is { } pin
                ? Netlist.NetOf(new PinRef(component.Id, pin.Number))
                : null;

        public HashSet<string> SupplyNames => field ??= [.. Schematic.Ports.Where(p => p.Style == PowerStyle.Rail).Select(p => p.Net)];

        public static bool IsGround(Net net) => net.Names.Contains("GND");

        /// <summary>Source parts (voltage, signal) with their + and - nets.</summary>
        public IEnumerable<(SchematicComponent Component, Net? Plus, Net? Minus, SpiceKind Kind)> Sources() =>
            from component in Schematic.Components
            let spice = Spice(component)
            where spice?.Kind is SpiceKind.VoltageSource or SpiceKind.SignalSource
            select (component, NetOf(component, spice.Pins[0]), NetOf(component, spice.Pins[1]), spice.Kind);
    }

    private static Diagnostic At(Severity severity, string code, string message, Point? at, params ComponentId[] components) =>
        new(severity, code, message, at) { Components = [.. components] };

    private static IEnumerable<Diagnostic> UnconnectedPins(Context c)
    {
        foreach (var pin in c.Netlist.Unconnected)
        {
            // A two-way pin (a 555's control, a microcontroller's port) is fine left open.
            if (c.Pin(pin) is not { } p || p.Pin.Type is PinType.NotConnected or PinType.Bidirectional) continue;
            yield return p.Pin.Type == PinType.PowerIn
                ? At(Severity.Error, "ERC001", $"{c.Describe(pin)} is a power pin and is not connected", p.At, pin.Component)
                : At(Severity.Warning, "ERC001", $"{c.Describe(pin)} is not connected", p.At, pin.Component);
        }
    }

    private static IEnumerable<Diagnostic> SinglePinNets(Context c)
    {
        foreach (var net in c.Netlist.Nets.Where(n => n.Pins.Length == 1))
        {
            var pin = net.Pins[0];
            if (c.Pin(pin) is not { } p || p.Pin.Type == PinType.NotConnected) continue;
            // A named net on one pin is a deliberate tap (an OUT label), unless a supply should be feeding it.
            if (net.IsNamed && !Context.IsGround(net) && !c.SupplyNames.Overlaps(net.Names))
            {
                yield return At(Severity.Info, "ERC002", $"{net.Name} reaches only {c.Describe(pin)}", p.At, pin.Component);
            }
            else if (!net.IsNamed)
            {
                yield return At(Severity.Warning, "ERC002", $"{c.Describe(pin)} is wired to nothing else", p.At, pin.Component);
            }
        }
    }

    private static IEnumerable<Diagnostic> DanglingWires(Context c)
    {
        var s = c.Schematic;
        var anchors = new HashSet<Point>();
        foreach (var component in s.Components)
        {
            foreach (var pin in c.Project.FindPart(component.PartId)?.Symbol.Pins ?? [])
            {
                anchors.Add(component.Placement.Apply(pin.Position));
            }
        }
        foreach (var label in s.Labels) anchors.Add(label.Position);
        foreach (var port in s.Ports) anchors.Add(port.Position);
        foreach (var wire in s.Wires)
        {
            foreach (var end in new[] { wire.A, wire.B })
            {
                if (anchors.Contains(end)) continue;
                var joined = s.Wires.Any(o => o.Id != wire.Id && (o.A == end || o.B == end || SchematicNetlist.OnSegment(end, o.A, o.B)));
                if (!joined)
                {
                    yield return new(Severity.Warning, "ERC003", "A wire ends without connecting to anything", end) { Elements = [wire.Id] };
                }
            }
        }
    }

    private static IEnumerable<Diagnostic> SeveralOutputs(Context c)
    {
        foreach (var net in c.Netlist.Nets)
        {
            var outputs = net.Pins.Where(p => c.Pin(p)?.Pin.Type is PinType.Output or PinType.PowerOut).ToList();
            if (outputs.Count < 2) continue;
            yield return At(Severity.Error, "ERC004", $"Several outputs drive {net.Name}: {string.Join(", ", outputs.Select(c.Describe))}",
                c.Pin(outputs[0])?.At, [.. outputs.Select(o => o.Component)]);
        }
    }

    private static IEnumerable<Diagnostic> JoinedNames(Context c)
    {
        foreach (var net in c.Netlist.Nets.Where(n => n.Names.Length > 1))
        {
            var supplies = net.Names.Where(c.SupplyNames.Contains).ToList();
            var at = c.Pin(net.Pins[0])?.At;
            if (Context.IsGround(net) && supplies.Count > 0)
            {
                yield return At(Severity.Error, "ERC005", $"{supplies[0]} is shorted to ground", at);
            }
            else if (supplies.Count > 1)
            {
                yield return At(Severity.Error, "ERC005", $"The supplies {string.Join(" and ", supplies)} are joined", at);
            }
            else if (supplies.Count == 0 && !Context.IsGround(net))
            {
                yield return At(Severity.Warning, "ERC005", $"The labels {string.Join(" and ", net.Names)} name the same net", at);
            }
        }
    }

    private static IEnumerable<Diagnostic> Sources(Context c)
    {
        foreach (var (component, plus, minus, kind) in c.Sources())
        {
            var at = component.Placement.Offset;
            if (plus is not null && plus == minus)
            {
                yield return At(Severity.Error, "ERC006", $"{component.Designator} is shorted: both its pins are on {plus.Name}", at, component.Id);
                continue;
            }
            if (kind != SpiceKind.VoltageSource || plus is null || minus is null || !Context.IsGround(minus)) continue;
            var rail = plus.Names.FirstOrDefault(c.SupplyNames.Contains);
            if (rail is not null && ValueText.TryParse(rail, Unit.Volt, out var railVolts) && ValueText.TryParse(component.Value, Unit.Volt, out var volts)
                && Math.Abs(railVolts - volts) > 1e-6 * Math.Max(1, Math.Abs(volts)))
            {
                yield return At(Severity.Warning, "ERC007", $"{component.Designator} is {component.Value} but drives {rail}", at, component.Id);
            }
        }
    }

    // A wire drawn over a part joins its leads, and the part then does nothing. Sources have ERC006.
    private static IEnumerable<Diagnostic> Shorted(Context c)
    {
        foreach (var component in c.Schematic.Components)
        {
            if (c.Project.FindPart(component.PartId) is not { Symbol.Pins.Length: > 1 } part) continue;
            if (c.Spice(component)?.Kind is null or SpiceKind.None or SpiceKind.VoltageSource or SpiceKind.SignalSource) continue;
            var first = c.Netlist.NetOf(new PinRef(component.Id, part.Symbol.Pins[0].Number));
            if (first is null || part.Symbol.Pins.Any(p => c.Netlist.NetOf(new PinRef(component.Id, p.Number)) != first)) continue;
            yield return At(Severity.Warning, "ERC015", $"{component.Designator} is shorted: all its pins are on {first.Name}", component.Placement.Offset, component.Id);
        }
    }

    private static IEnumerable<Diagnostic> LeadOrders(Context c)
    {
        foreach (var component in c.Schematic.Components)
        {
            if (c.Project.FindPart(component.PartId) is not { Spice: { } spice } part || Pinouts.PinoutOf(part) is not { } leads) continue;
            if (Pinouts.Find(spice.Kind, component.Value) is not { } real || real == leads) continue;
            yield return At(Severity.Warning, "ERC016", $"{component.Designator}'s leads are {leads}, but a {component.Value}'s are {real}", component.Placement.Offset, component.Id);
        }
    }

    private static IEnumerable<Diagnostic> UnsuppliedPowerPins(Context c)
    {
        var sourced = new HashSet<Net>();
        foreach (var (_, plus, minus, _) in c.Sources())
        {
            if (plus is not null) sourced.Add(plus);
            if (minus is not null) sourced.Add(minus);
        }
        // A regulator's output is a supply too.
        sourced.UnionWith(c.Netlist.Nets.Where(n => n.Pins.Any(p => c.Pin(p)?.Pin.Type == PinType.PowerOut)));
        foreach (var net in c.Netlist.Nets)
        {
            if (Context.IsGround(net) || c.SupplyNames.Overlaps(net.Names) || sourced.Contains(net)) continue;
            foreach (var pin in net.Pins)
            {
                if (c.Pin(pin) is { Pin.Type: PinType.PowerIn } p)
                {
                    yield return At(Severity.Warning, "ERC008", $"{c.Describe(pin)} is a power pin with no supply on its net", p.At, pin.Component);
                }
            }
        }
    }

    private static IEnumerable<Diagnostic> Values(Context c)
    {
        foreach (var component in c.Schematic.Components)
        {
            var part = c.Project.FindPart(component.PartId);
            var spice = c.Spice(component);
            if (part is null) continue;
            var at = component.Placement.Offset;
            var value = component.Value.Trim();
            if (spice?.Kind == SpiceKind.SignalSource)
            {
                if (!SignalSpec.TryParse(value, out _))
                {
                    yield return At(Severity.Warning, "ERC009", $"{component.Designator}'s signal \"{value}\" is not understood (try: sine 100mV 1kHz)", at, component.Id);
                }
                continue;
            }
            if (part.ValueUnit != Unit.None)
            {
                if (value.Length == 0)
                {
                    yield return At(Severity.Warning, "ERC009", $"{component.Designator} has no value", at, component.Id);
                }
                else if (spice?.Kind == SpiceKind.Potentiometer)
                {
                    if (!PotValue.TryParse(value, out _))
                    {
                        yield return At(Severity.Warning, "ERC009", $"{component.Designator}'s value \"{value}\" is not a pot's (like A100k: log, B100k: linear, C100k: reverse log)", at, component.Id);
                    }
                }
                else if (!ValueText.TryParse(value, part.ValueUnit, out _))
                {
                    yield return At(Severity.Warning, "ERC009", $"{component.Designator}'s value \"{value}\" is not in {part.ValueUnit.Symbol()} (like {part.DefaultValue})", at, component.Id);
                }
            }
            else if (value.Length == 0 && spice?.Kind is SpiceKind.Bjt or SpiceKind.Jfet or SpiceKind.Mosfet or SpiceKind.Diode or SpiceKind.Subcircuit)
            {
                yield return At(Severity.Warning, "ERC009", $"{component.Designator} has no part number (like {part.DefaultValue})", at, component.Id);
            }
        }
    }

    private static IEnumerable<Diagnostic> Designators(Context c)
    {
        foreach (var group in c.Schematic.Components.GroupBy(x => x.Designator).Where(g => g.Count() > 1))
        {
            yield return At(Severity.Error, "ERC010", $"{group.Count()} components are called {group.Key}", group.First().Placement.Offset, [.. group.Select(x => x.Id)]);
        }
        foreach (var component in c.Schematic.Components.Where(x => x.Designator.EndsWith('?')))
        {
            yield return At(Severity.Warning, "ERC013", $"{component.Designator} is not numbered yet", component.Placement.Offset, component.Id);
        }
    }

    private static IEnumerable<Diagnostic> Ground(Context c)
    {
        if (c.Schematic.Components.Any(x => c.Spice(x)?.Kind is not (null or SpiceKind.None)) && !c.Netlist.Nets.Any(Context.IsGround))
        {
            yield return new(Severity.Warning, "ERC011", "There is no ground (GND): a circuit needs one to simulate", null);
        }
    }

    private static IEnumerable<Diagnostic> LoneNames(Context c)
    {
        var reached = c.Netlist.Nets.SelectMany(n => n.Names).ToHashSet();
        foreach (var label in c.Schematic.Labels.Where(l => !reached.Contains(l.Name)).DistinctBy(l => l.Name))
        {
            yield return new(Severity.Warning, "ERC014", $"The label {label.Name} connects to nothing", label.Position) { Elements = [label.Id] };
        }
        foreach (var port in c.Schematic.Ports.Where(p => !reached.Contains(p.Net)).DistinctBy(p => p.Net))
        {
            var what = port.Style == PowerStyle.Ground ? "Ground" : $"The supply {port.Net}";
            yield return new(Severity.Warning, "ERC014", $"{what} connects to nothing", port.Position) { Elements = [port.Id] };
        }
    }

    private static IEnumerable<Diagnostic> Supplies(Context c)
    {
        var driven = new HashSet<string>();
        foreach (var (_, plus, minus, _) in c.Sources())
        {
            foreach (var name in (plus?.Names ?? []).Concat(minus?.Names ?? [])) driven.Add(name);
        }
        foreach (var net in c.Netlist.Nets.Where(n => n.Pins.Any(p => c.Pin(p)?.Pin.Type == PinType.PowerOut))) driven.UnionWith(net.Names);
        foreach (var port in c.Schematic.Ports.Where(p => p.Style == PowerStyle.Rail).DistinctBy(p => p.Net))
        {
            if (driven.Contains(port.Net) || ValueText.TryParse(port.Net, Unit.Volt, out _)) continue;
            yield return new(Severity.Warning, "ERC012", $"The supply {port.Net} is not a voltage: name it like +5V, or connect a voltage source", port.Position)
            {
                Elements = [port.Id],
            };
        }
    }
}
