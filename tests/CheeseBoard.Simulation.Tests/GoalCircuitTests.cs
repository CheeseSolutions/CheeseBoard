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
    public void The_vibrato_moves_the_pitch_of_its_output_once_settled()
    {
        // As it sounds, and well after power-on: while the output still drifts towards its bias, anything timed on it
        // seems to move, even with JFETs that do nothing.
        var clip = AudioRenderer.Render(Samples.Load("vibrato.cheeseboard"), "OUT", 3, cancel: TestContext.Current.CancellationToken).Clip;
        var samples = clip.Samples.Span[(2 * clip.SampleRate)..];
        // The phase against a steady 440 Hz over five-period windows, unwrapped; its slope is the pitch.
        const double signal = 440;
        var window = (int)Math.Round(5 * clip.SampleRate / signal);
        var (phases, amplitudes) = (new List<double>(), new List<double>());
        for (var start = 0; start + window <= samples.Length; start += window)
        {
            var (re, im) = (0.0, 0.0);
            for (var i = start; i < start + window; ++i)
            {
                var (sin, cos) = Math.SinCos(2 * Math.PI * signal * i / clip.SampleRate);
                (re, im) = (re + samples[i] * cos, im - samples[i] * sin);
            }
            var phase = Math.Atan2(im, re);
            if (phases.Count > 0) phase += 2 * Math.PI * Math.Round((phases[^1] - phase) / (2 * Math.PI));
            phases.Add(phase);
            amplitudes.Add(Math.Sqrt(re * re + im * im));
        }
        var cents = phases.Zip(phases.Skip(1)).Select(p => 1200 * Math.Log2(1 + (p.Second - p.First) / (2 * Math.PI) / ((double)window / clip.SampleRate) / signal)).ToList();
        // A clear vibrato, not a siren: up and down by a fifth of a semitone to a semitone, with the level fairly steady.
        Assert.InRange(cents.Max(), 20, 100);
        Assert.InRange(cents.Min(), -100, -20);
        Assert.True(amplitudes.Min() > 0.6 * amplitudes.Max(), $"the level swings {amplitudes.Min() / amplitudes.Max():0.00}");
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
