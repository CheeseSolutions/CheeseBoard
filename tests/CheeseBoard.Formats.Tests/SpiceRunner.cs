using SpiceSharp.Simulations;
using SpiceSharpParser;
using SpiceSharpParser.Common;

namespace CheeseBoard.Formats.Tests;

/// <summary>Runs a SPICE netlist's operating point in SpiceSharp and reads node voltages.</summary>
internal static class SpiceRunner
{
    public static Dictionary<string, double> OperatingPoint(string netlist, params string[] nodes)
    {
        var parser = new SpiceNetlistParser();
        parser.Settings.Lexing.HasTitle = true;
        var parsed = parser.ParseNetlist(netlist);
        Assert.False(parsed.ValidationResult.HasError, string.Join("\n", parsed.ValidationResult.Select(v => v.Message)));
        var model = new SpiceSharpReader().Read(parsed.FinalModel);
        Assert.False(model.ValidationResult.HasError, string.Join("\n", model.ValidationResult.Select(v => v.Message)));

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
}
