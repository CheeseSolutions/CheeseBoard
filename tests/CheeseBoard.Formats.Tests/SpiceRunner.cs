using System.Numerics;
using SpiceSharp.Simulations;
using SpiceSharpParser;
using SpiceSharpParser.Common;
using SpiceSharpParser.ModelReaders.Netlist.Spice;

namespace CheeseBoard.Formats.Tests;

/// <summary>Runs a SPICE netlist in SpiceSharp and reads node voltages.</summary>
internal static class SpiceRunner
{
    public static Dictionary<string, double> OperatingPoint(string netlist, params string[] nodes)
    {
        var model = Read(netlist);
        // The reader binds models to the simulations it creates: run the netlist's own .op, with its events.
        var op = model.Simulations.OfType<OP>().Single();
        var result = new Dictionary<string, double>();
        foreach (var code in ((ISimulationWithEvents)op).InvokeEvents(op.Run(model.Circuit, -1)))
        {
            if (code != OP.ExportOperatingPoint) continue;
            var state = op.GetState<IBiasingSimulationState>();
            foreach (var node in nodes)
            {
                var variable = state.GetSharedVariable(node.ToLowerInvariant());
                result[node] = state.Solution[state.Map[variable]];
            }
        }
        Assert.Equal(nodes.Length, result.Count);
        return result;
    }

    /// <summary>The node's small-signal voltage at the single frequency of the netlist's <c>.ac</c>.</summary>
    public static Complex SmallSignal(string netlist, string node)
    {
        var model = Read(netlist);
        var ac = model.Simulations.OfType<AC>().Single();
        var export = new ComplexVoltageExport(ac, node.ToLowerInvariant());
        var result = new List<Complex>();
        foreach (var code in ((ISimulationWithEvents)ac).InvokeEvents(ac.Run(model.Circuit, -1)))
            if (code == AC.ExportSmallSignal) result.Add(export.Value);
        return Assert.Single(result);
    }

    /// <summary>The node's voltage over the netlist's <c>.tran</c>.</summary>
    public static List<(double Time, double Voltage)> Transient(string netlist, string node)
    {
        var model = Read(netlist);
        var tran = model.Simulations.OfType<Transient>().Single();
        var export = new RealVoltageExport(tran, node.ToLowerInvariant());
        var result = new List<(double, double)>();
        foreach (var code in ((ISimulationWithEvents)tran).InvokeEvents(tran.Run(model.Circuit, -1)))
            if (code == SpiceSharp.Simulations.Transient.ExportTransient) result.Add((tran.Time, export.Value));
        return result;
    }

    private static SpiceSharpModel Read(string netlist)
    {
        var parser = new SpiceNetlistParser();
        parser.Settings.Lexing.HasTitle = true;
        var parsed = parser.ParseNetlist(netlist);
        Assert.False(parsed.ValidationResult.HasError, string.Join("\n", parsed.ValidationResult.Select(v => v.Message)));
        var model = new SpiceSharpReader().Read(parsed.FinalModel);
        Assert.False(model.ValidationResult.HasError, string.Join("\n", model.ValidationResult.Select(v => v.Message)));
        return model;
    }
}
