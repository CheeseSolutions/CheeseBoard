# Scripting

CheeseBoard runs C# scripts (`.csx`) for two things: **macros**, which work on the open circuit, and **parts** described
by code. The SCRIPTS tab has both, with examples to start from. In the editor Ctrl+Space lists what a script can use,
with its documentation; this page is the overview. `System`, `System.Linq`, `System.Collections.Generic` and the members
of `Math` (`Max`, `Sin`, …) need no `using`.

## Macros
```csharp
foreach (var part in Parts.Where(p => p.Name.StartsWith("R")))
    Print($"{part.Name} = {part.Value}, from {part.Net("1")} to {part.Net("2")}");
Find("R1").Value = "4k7";
Print(Gain("OUT", 1000));
```
All a macro changes is one undo step; if it fails or is stopped, nothing changes. Places are in the dots of the
schematic, y going down.

| | |
|---|---|
| Parts | `Parts`, `Selected`, `Find("R1")`; of one: `Name`, `Value`, `Number`, `Part`, `X`, `Y`, `Pins`, `Net(pin)`, `["footprint"]`, `Move`, `Rotate`, `Delete` |
| Drawing | `Add("Resistor", "10k")`, `Wire`, `Label`, `Ground`, `Supply`, `Connect("OUT", "R1.2", "Q1.C")`, `Redraw()`; `Library` lists what can be added |
| Circuit | `Nets`, `Check()`, `AtRest()`, `Gain(net, hertz)`, `Record(net, seconds)` (`PeakToPeak`, `Min`, `Max`, `Volts`) |
| Boards | `Boards`, `AddBoard`, `AddStripboard`, `AddBreadboard`, `AddPcb`, `Place(board, part, column, row)`, `Autoroute(board)` |
| Out | `Print`, `Text(4700, "Ohm")`, `Export("spice")`, `"kicad"`, `"bom"` |
| The rest | `Project` and `Apply(edit)`: the document and the edits of `CheeseBoard.Core` (these may change between versions) |

`Connect` and `Redraw` together make a circuit without any places: see the example "Write a circuit". Macros are files in
the `scripts` folder of the data folder (SCRIPTS > Folder). On the command line:
`cheeseboard-cli script macro.csx circuit.cheeseboard -o changed.cheeseboard`.

## Parts
```csharp
Part("Follower", prefix: "U", value: "x1");
Pin("1", "IN", Left, Input);
Pin("2", "OUT", Right, Output);
Pin("3", "GND", Bottom);
Footprint("dip-8-w3");
Step(p => p["OUT"] = p["IN"]);
```
- **Symbol**: a box with pins on its sides (`Left`, `Right`, `Top`, `Bottom`), or drawn with `Pin(number, name, x, y, side)`,
  `Line`, `Rect`, `Circle`, `Arc`, `Polygon`, `Polyline`, `Text` and `Body`.
- **Footprint**: one there is, by its id, or a new one with `Pad(pin, column, row)` and `FootprintBody`.
- **Simulation**: a SPICE subcircuit with `Spice(".subckt …")`, or code with `Step`. `Step` runs after every step of the
  simulator (10 µs or less): `p["IN"]` is a pin's voltage to ground, `p["OUT"] = 5` drives a pin of type `Output` through
  `OutputOhms` (100 Ω), `p.Time` and `p.Delta` are in seconds. Variables outside `Step` keep their values from step to step;
  every component has its own. `Value` is the component's value as text, `Number(2)` as a number, or 2 if it is none.

What `Step` sets is reached one step later, so it suits oscillators, delays, logic and slow control, not a fast feedback
loop round the part. It only reads its inputs: they draw no current. In the analyses (frequency response, DC sweep, at rest) the
outputs stay at 0 V. An exported SPICE netlist has the outputs at 0 V, with a warning.

Build puts the part into your parts and, if the open project uses it, changes it there. A project carries the part and its
script, so it opens anywhere.

## Whose scripts run
A script is a program with all the rights of its user. Opening a project never runs code: a part is stored as drawn, and its script
is only needed to change or simulate it. Scripts you build here may run. A project from elsewhere with programmed parts
shows a bar: look at the code, then allow it or leave the parts idle. The permission is for that exact text
(`trusted-scripts.txt` in the data folder). `cheeseboard-cli` needs `--allow-scripts`.
