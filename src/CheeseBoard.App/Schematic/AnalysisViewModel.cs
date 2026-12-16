using System.Collections.Immutable;
using System.Diagnostics;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Values;
using CheeseBoard.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CheeseBoard.App.Schematic;

public enum AnalysisKind
{
    Response,
    Sweep,
    Rest,
}

/// <summary>An analysis to choose.</summary>
public sealed record AnalysisChoice(AnalysisKind Kind, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A component to choose (the signal's source, or what to vary); no component is "nothing".</summary>
public sealed record PartChoice(ComponentId? Component, string Label)
{
    public override string ToString() => Label;
}

/// <summary>How far a sweep goes either way of 0 V.</summary>
public sealed record SweepRange(double Volts)
{
    public override string ToString() => $"±{ValueText.Format(Volts, Unit.Volt)}";
}

/// <summary>A curve on the chart; what X and Y are is the chart's business.</summary>
public sealed record ChartCurve(string Label, ImmutableArray<double> X, ImmutableArray<double> Y);

/// <summary>What the chart shows: a frequency response (with the phase of a single curve below it) or a sweep.</summary>
public sealed record ChartData(AnalysisKind Kind, ImmutableArray<ChartCurve> Curves, ChartCurve? Phase)
{
    public static ChartData Empty { get; } = new(AnalysisKind.Response, [], null);
}

/// <summary>A line of the table of the circuit at rest.</summary>
public sealed record RestRow(string Name, string Value, string Volts, string Amps, string Watts);

/// <summary>An entry of the chart's legend; <see cref="Strength"/> is how strong its line is drawn, 0 to 1.</summary>
public sealed record LegendItem(string Label, double Strength);

/// <summary>
/// The Analysis panel: a frequency response, a sweep of a source's voltage, or the circuit at rest. While the panel is
/// open it follows the circuit and the knobs: <see cref="Refresh"/> (the window's timer) notices a change and computes
/// anew on a background thread.
/// </summary>
public sealed partial class AnalysisViewModel : ObservableObject, IDisposable
{
    private sealed record Question(Project Project, AnalysisKind Kind, string? Net, ComponentId? Source, ComponentId? Vary, double Range,
        ImmutableDictionary<ComponentId, double> Positions, ImmutableDictionary<ComponentId, SignalSpec> Signals)
    {
        public bool Same(Question? other) =>
            other is not null && ReferenceEquals(Project, other.Project) && Kind == other.Kind && Net == other.Net && Source == other.Source && Vary == other.Vary && Range == other.Range
            && Positions.Count == other.Positions.Count && !Positions.Except(other.Positions).Any() && Signals.Count == other.Signals.Count && !Signals.Except(other.Signals).Any();
    }

    private sealed record Answer(ChartData Chart, ImmutableArray<RestRow> Rows, string Summary);

    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(150);
    private static readonly PartChoice Nothing = new(null, "nothing");

    private readonly SchematicEditor _editor;
    private readonly Func<ImmutableDictionary<ComponentId, double>> _positions;
    private readonly Func<ImmutableDictionary<ComponentId, SignalSpec>> _signals;
    private Project? _listed;
    private Question? _asked;
    private Question? _pending;
    private long _pendingSince;
    private CancellationTokenSource? _cancel;

    public AnalysisViewModel(SchematicEditor editor, Func<ImmutableDictionary<ComponentId, double>> positions, Func<ImmutableDictionary<ComponentId, SignalSpec>> signals)
    {
        (_editor, _positions, _signals) = (editor, positions, signals);
        Analysis = Choices[0];
        Range = Ranges[1];
        Vary = Nothing;
    }

    public IReadOnlyList<AnalysisChoice> Choices { get; } =
    [
        new(AnalysisKind.Response, "Frequency response"),
        new(AnalysisKind.Sweep, "DC sweep"),
        new(AnalysisKind.Rest, "At rest"),
    ];

    public IReadOnlyList<SweepRange> Ranges { get; } = [new(0.1), new(1), new(5), new(15), new(50)];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRest), nameof(IsChart), nameof(IsSweep))]
    public partial AnalysisChoice? Analysis { get; set; }

    public bool IsRest => Analysis?.Kind == AnalysisKind.Rest;

    public bool IsChart => !IsRest;

    public bool IsSweep => Analysis?.Kind == AnalysisKind.Sweep;

    [ObservableProperty]
    public partial ImmutableArray<string> Nets { get; private set; } = [];

    /// <summary>The net measured.</summary>
    [ObservableProperty]
    public partial string? Net { get; set; }

    [ObservableProperty]
    public partial ImmutableArray<PartChoice> Sources { get; private set; } = [];

    /// <summary>Where the signal comes from.</summary>
    [ObservableProperty]
    public partial PartChoice? Source { get; set; }

    [ObservableProperty]
    public partial ImmutableArray<PartChoice> Variables { get; private set; } = [Nothing];

    /// <summary>The part a family of curves is drawn for.</summary>
    [ObservableProperty]
    public partial PartChoice? Vary { get; set; }

    [ObservableProperty]
    public partial SweepRange? Range { get; set; }

    [ObservableProperty]
    public partial ChartData Chart { get; private set; } = ChartData.Empty;

    [ObservableProperty]
    public partial ImmutableArray<LegendItem> Legend { get; private set; } = [];

    [ObservableProperty]
    public partial ImmutableArray<RestRow> Rows { get; private set; } = [];

    /// <summary>"38.9 dB at 1 kHz, −3 dB at 25 Hz and 95 kHz", or why there is nothing to show.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>How strong a family's line is drawn: one hue, from light to full, in the order of the values.</summary>
    public static double Strength(int index, int count) => count < 2 ? 1 : 0.35 + 0.65 * index / (count - 1);

    /// <summary>Keeps the choices and the result up with the circuit while the panel is open (the window's timer).</summary>
    public void Refresh()
    {
        if (!IsOpen) return;
        if (!ReferenceEquals(_listed, _editor.Project)) List(_editor.Project);
        var question = new Question(_editor.Project, (Analysis ?? Choices[0]).Kind, Net, Source?.Component, Vary?.Component, (Range ?? Ranges[1]).Volts, _positions(), _signals());
        if (question.Same(_asked)) return;
        if (!question.Same(_pending))
        {
            // A knob being turned: wait until it rests a moment.
            (_pending, _pendingSince) = (question, Stopwatch.GetTimestamp());
            if (_asked is not null) return;
        }
        if (_asked is not null && Stopwatch.GetElapsedTime(_pendingSince) < Delay) return;
        _ = AskAsync(question);
    }

    private void List(Project project)
    {
        _listed = project;
        var nets = AudioRenderer.Nets(project);
        var net = Net is { } chosen && nets.Contains(chosen) ? chosen : AudioRenderer.DefaultNet(nets);
        if (!nets.SequenceEqual(Nets)) Nets = nets;
        Net = net;
        static PartChoice Choice(SchematicComponent c) => new(c.Id, c.Value.Length > 0 ? $"{c.Designator} ({c.Value})" : c.Designator);
        ImmutableArray<PartChoice> sources = [.. Analyses.Sources(project).Select(Choice)];
        var source = sources.FirstOrDefault(s => s.Component == Source?.Component) ?? sources.FirstOrDefault();
        if (!sources.SequenceEqual(Sources)) Sources = sources;
        Source = source;
        ImmutableArray<PartChoice> variables = [Nothing, .. Analyses.Variable(project).Select(Choice)];
        var vary = variables.FirstOrDefault(v => v.Component == Vary?.Component) ?? Nothing;
        if (!variables.SequenceEqual(Variables)) Variables = variables;
        Vary = vary;
    }

    private async Task AskAsync(Question question)
    {
        _cancel?.Cancel();
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        _asked = question;
        IsBusy = true;
        try
        {
            var answer = await Task.Run(() => Compute(question, cancel.Token), cancel.Token);
            if (_cancel != cancel) return;
            Show(answer);
        }
        catch (OperationCanceledException)
        {
            // Another question came.
        }
        catch (Exception e) when (e is SimulationException or ArgumentException)
        {
            if (_cancel == cancel) Show(new(ChartData.Empty with { Kind = question.Kind }, [], e.Message));
        }
        finally
        {
            if (_cancel == cancel) (_cancel, IsBusy) = (null, false);
        }
    }

    private void Show(Answer answer)
    {
        Chart = answer.Chart;
        Rows = answer.Rows;
        Summary = answer.Summary;
        var curves = answer.Chart.Curves;
        Legend = curves.Length < 2 ? [] : [.. curves.Select((c, i) => new LegendItem(c.Label, Strength(i, curves.Length)))];
    }

    private static Answer Compute(Question q, CancellationToken cancel)
    {
        var project = Analyses.Operated(q.Project, q.Positions, q.Signals);
        if (q.Kind == AnalysisKind.Rest)
        {
            var rest = Analyses.AtRest(project);
            ImmutableArray<RestRow> rows =
            [
                .. rest.Nets.Select(n => new RestRow(n.Net, "net", ValueText.Format(n.Volts, Unit.Volt), "", "")),
                .. rest.Parts.Select(p => new RestRow(p.Designator, p.Value, ValueText.Format(p.Volts, Unit.Volt), ValueText.Format(p.Amps, Unit.Ampere), ValueText.Format(p.Watts, Unit.Watt))),
            ];
            var hottest = rest.Parts.Where(p => p.Watts > 0).MaxBy(p => p.Watts);
            return new(ChartData.Empty with { Kind = q.Kind }, rows, hottest is null ? "Without a signal" : $"Without a signal · {hottest.Designator} gets the hottest: {ValueText.Format(hottest.Watts, Unit.Watt)}" + (rest.Untold.IsEmpty ? "" : $" (not counting {string.Join(", ", rest.Untold)})"));
        }
        if (q.Source is not { } source) throw new SimulationException("Place a signal source at the input to measure from");
        if (q.Net is not { } net) throw new SimulationException("There is no net to measure yet");
        var family = q.Vary is { } vary ? Analyses.Vary(project, vary) : [new Variation("", project)];
        if (q.Kind == AnalysisKind.Sweep)
        {
            var sweeps = family.Select(v => Analyses.Transfer(v.Project, source, net, -q.Range, q.Range, 81, v.Label, cancel)).ToList();
            var (low, high) = (sweeps.Min(s => s.Outputs.Min()), sweeps.Max(s => s.Outputs.Max()));
            return new(new(q.Kind, [.. sweeps.Select(s => new ChartCurve(s.Label, s.Inputs, s.Outputs))], null), [],
                high - low < 1e-6 ? $"{net} stays at {ValueText.Format(high, Unit.Volt)}: a capacitor in the way blocks steady voltages" : $"{net} goes from {ValueText.Format(low, Unit.Volt)} to {ValueText.Format(high, Unit.Volt)}");
        }
        var responses = family.Select(v => Analyses.Response(v.Project, source, net, label: v.Label, cancel: cancel)).ToList();
        ImmutableArray<ChartCurve> curves = [.. responses.Select(r => new ChartCurve(r.Label, r.Frequencies, [.. Enumerable.Range(0, r.Gains.Length).Select(r.Decibels)]))];
        if (responses is not [var single]) return new(new(q.Kind, curves, null), [], "");
        return new(new(q.Kind, curves, new("", single.Frequencies, single.Phases())), [], Describe(single));
    }

    private static string Describe(FrequencyCurve curve)
    {
        static string Hertz(double f) => ValueText.Format(double.Parse(f.ToString("G2", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture), Unit.Hertz);
        var peak = curve.Peak;
        if (curve.Decibels(peak) < -190) return "No signal gets there";
        var text = FormattableString.Invariant($"{curve.Decibels(peak):0.0} dB (×{curve.Gains[peak].Magnitude:G3}) at {Hertz(curve.Frequencies[peak])}");
        return curve.Corners() switch
        {
            ({ } low, { } high) => $"{text} · −3 dB at {Hertz(low)} and {Hertz(high)}",
            ({ } low, null) => $"{text} · −3 dB at {Hertz(low)}",
            (null, { } high) => $"{text} · −3 dB at {Hertz(high)}",
            _ => text,
        };
    }

    public void Dispose() => _cancel?.Cancel();
}
