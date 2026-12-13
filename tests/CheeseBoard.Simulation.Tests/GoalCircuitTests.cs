using System.Globalization;
using System.Text;

namespace CheeseBoard.Simulation.Tests;

/// <summary>
/// The three goal circuits against stored waveforms (<c>References/*.csv</c>). The references were made by this
/// simulator (SpiceSharp) and checked by hand against the expected bias and gain, not by ngspice, which was not at hand:
/// they guard against regressions. <c>CHEESEBOARD_WRITE_REFERENCES=1 dotnet test</c> rewrites them after a deliberate
/// change.
/// </summary>
public sealed class GoalCircuitTests
{
    public static TheoryData<string, string[], bool, double, double> Circuits => new()
    {
        { "class-a-transistor.cheeseboard", ["OUT", "Net-(C1-2)", "Net-(C2-1)"], false, 0, 5e-3 },
        { "class-a-tube.cheeseboard", ["OUT", "Net-(C2-1)", "Net-(C3-1)"], false, 0, 5e-3 },
        { "vibrato.cheeseboard", ["SWEEP", "LFO", "OUT", "DRAIN1"], true, 0.5, 0.75 },
    };

    [Theory]
    [MemberData(nameof(Circuits))]
    public void Matches_its_reference_waveform(string file, string[] nets, bool powerOn, double from, double to)
    {
        const double interval = 50e-6;
        using var sim = CircuitSimulation.Start(Samples.Load(file), new SimulationSettings(10e-6, powerOn));
        var rows = new List<double[]>();
        for (var t = from; t <= to + 1e-12; t += interval)
        {
            sim.AdvanceTo(t);
            rows.Add([t, .. nets.Select(sim.Voltage)]);
        }
        var path = Path.Combine(ReferenceFolder(), Path.GetFileNameWithoutExtension(file) + ".csv");
        if (Environment.GetEnvironmentVariable("CHEESEBOARD_WRITE_REFERENCES") == "1")
        {
            var sb = new StringBuilder("time," + string.Join(',', nets) + "\n");
            foreach (var row in rows) sb.Append(string.Join(',', row.Select(v => v.ToString("G8", CultureInfo.InvariantCulture)))).Append('\n');
            File.WriteAllText(path, sb.ToString());
        }
        var reference = File.ReadAllLines(path).Skip(1).Select(l => l.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray()).ToList();
        Assert.Equal(reference.Count, rows.Count);
        for (var n = 0; n < nets.Length; ++n)
        {
            var range = reference.Max(r => r[n + 1]) - reference.Min(r => r[n + 1]);
            // 2 % of the signal's range (and at least 1 mV): small numeric differences between machines pass, a changed
            // model or circuit does not.
            var tolerance = Math.Max(0.02 * range, 1e-3);
            var worst = rows.Zip(reference, (a, b) => Math.Abs(a[n + 1] - b[n + 1])).Max();
            Assert.True(worst <= tolerance, $"{file} {nets[n]}: off by {worst:G3} V (tolerance {tolerance:G3} V)");
        }
    }

    [Fact]
    public void The_vibrato_sweeps_the_phase_of_its_output()
    {
        using var sim = CircuitSimulation.Start(Samples.Load("vibrato.cheeseboard"), new SimulationSettings(10e-6, PowerOn: true));
        var (times, input, lfo, output) = (new List<double>(), new List<double>(), new List<double>(), new List<double>());
        for (var t = 0.5; t < 1.0; t += 10e-6)
        {
            sim.AdvanceTo(t);
            times.Add(t);
            input.Add(sim.Voltage("Net-(C5-1)"));
            lfo.Add(sim.Voltage("LFO"));
            output.Add(sim.Voltage("OUT"));
        }
        List<(double Time, int Index)> Rising(List<double> v)
        {
            var mean = v.Average();
            return [.. Enumerable.Range(1, v.Count - 1).Where(i => v[i - 1] < mean && v[i] >= mean).Select(i => (times[i], i))];
        }
        var ins = Rising(input).Select(x => x.Time).ToList();
        // Each output crossing's delay after the input crossing before it, against the LFO at that moment.
        var delays = Rising(output).Select(o => (Lfo: lfo[o.Index], Delay: o.Time - ins.LastOrDefault(t => t <= o.Time))).Where(d => d.Delay > 0).OrderBy(d => d.Lfo).ToList();
        var fifth = delays.Count / 5;
        var low = delays.Take(fifth).Average(d => d.Delay);
        var high = delays.TakeLast(fifth).Average(d => d.Delay);
        // At 440 Hz (2.27 ms) a vibrato moves the output by a good fraction of a period: here about 240 µs.
        Assert.True(high - low > 100e-6, $"the delay moves only {(high - low) * 1e6:0} µs with the LFO");
    }

    private static string ReferenceFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var folder = Path.Combine(dir.FullName, "tests", "CheeseBoard.Simulation.Tests", "References");
            if (Directory.Exists(folder)) return folder;
        }
        throw new DirectoryNotFoundException("tests/CheeseBoard.Simulation.Tests/References not found");
    }
}
