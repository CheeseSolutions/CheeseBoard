using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CheeseBoard.App.Audio;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Values;
using CheeseBoard.Simulation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CheeseBoard.App.Schematic;

/// <summary>What the circuit's signal source plays while listening: its own waveform (no clip), or a sound.</summary>
public sealed record ListenInput(string Label, Func<AudioClip>? Load)
{
    private AudioClip? _clip;

    /// <summary>The sound, made or read once.</summary>
    public AudioClip? Clip => _clip ??= Load?.Invoke();

    public override string ToString() => Label;
}

/// <summary>How much to listen to, in simulated (and heard) seconds; 0 is as long as the input sound.</summary>
public sealed record ListenLength(string Label, double Seconds)
{
    public override string ToString() => Label;
}

/// <summary>
/// Listening to a net: renders it offline (<see cref="AudioRenderer"/>, on a background thread, with the knobs where the
/// live simulation has them) and plays it or saves it as a WAV. Independent of the live run, which may go on. The last
/// render is kept, so playing it again or saving it is immediate until the circuit or a knob changes.
/// </summary>
public sealed partial class ListenViewModel : ObservableObject, IDisposable
{
    private sealed record Rendered(Project Project, string Net, double Seconds, ImmutableDictionary<ComponentId, double> Positions, ImmutableDictionary<ComponentId, SignalSpec> Signals, ListenInput Input, AudioRender Audio);

    private readonly SchematicEditor _editor;
    private readonly Func<ImmutableDictionary<ComponentId, double>> _positions;
    private readonly Func<ImmutableDictionary<ComponentId, SignalSpec>> _signals;
    private Project? _listed;
    private Rendered? _last;
    private CancellationTokenSource? _cancel;

    /// <param name="editor">The open document.</param>
    /// <param name="positions">Where the controls were left in the live simulation.</param>
    /// <param name="signals">What the signal sources were set to there, where it is not what the file says.</param>
    public ListenViewModel(SchematicEditor editor, Func<ImmutableDictionary<ComponentId, double>> positions, Func<ImmutableDictionary<ComponentId, SignalSpec>>? signals = null)
    {
        _editor = editor;
        _positions = positions;
        _signals = signals ?? (() => ImmutableDictionary<ComponentId, SignalSpec>.Empty);
        Length = Lengths[1];
        Input = Inputs[0];
        _editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SchematicEditor.History)) return;
            // A new document: what played belongs to the old one.
            _cancel?.Cancel();
            _last = null;
            Net = null;
        };
    }

    /// <summary>Plays the sound; the app sets the system's player.</summary>
    public IAudioPlayer? Player { get; set; }

    /// <summary>Asks where to save a WAV, given a suggested name without extension; null if cancelled.</summary>
    public Func<string, Task<string?>>? PickWavPath { get; set; }

    public IReadOnlyList<ListenLength> Lengths { get; } = [new("1 s", 1), new("3 s", 3), new("10 s", 10), new("30 s", 30), new("All", 0)];

    /// <summary>What can be played through the circuit: the source's own signal, test sounds, and the WAV files opened.</summary>
    public ObservableCollection<ListenInput> Inputs { get; } =
    [
        new("Its signal", null),
        new("Guitar chord", TestSounds.GuitarChord),
        new("Guitar notes", TestSounds.GuitarNotes),
    ];

    /// <summary>What plays through the circuit's (first) signal source.</summary>
    [ObservableProperty]
    public partial ListenInput? Input { get; set; }

    /// <summary>Asks for a WAV file to open; null if cancelled.</summary>
    public Func<Task<string?>>? PickInputPath { get; set; }

    /// <summary>Opens a WAV file to play through the circuit.</summary>
    [RelayCommand]
    public async Task OpenInputAsync()
    {
        if (PickInputPath is null || await PickInputPath() is not { } path) return;
        try
        {
            var clip = await Task.Run(() => AudioClip.LoadWav(path));
            var name = Path.GetFileNameWithoutExtension(path);
            if (clip.IsSilent)
            {
                Message = $"{Path.GetFileName(path)} is silent";
                return;
            }
            var input = new ListenInput(name, () => clip);
            if (Inputs.Skip(3).FirstOrDefault(i => i.Label == name) is { } old) Inputs.Remove(old);
            Inputs.Add(input);
            Input = input;
            Length = Lengths[^1];
            Message = FormattableString.Invariant($"{Path.GetFileName(path)}: {clip.Seconds:0.#} s, plays through the signal source at its level");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Message = $"Could not open {Path.GetFileName(path)}: {e.Message}";
        }
    }

    [ObservableProperty]
    public partial ListenLength Length { get; set; }

    /// <summary>The nets to choose from, the likely ones first.</summary>
    [ObservableProperty]
    public partial ImmutableArray<string> Nets { get; private set; } = [];

    /// <summary>The net to listen to, or null for <see cref="AudioRenderer.DefaultNet"/>.</summary>
    [ObservableProperty]
    public partial string? Net { get; set; }

    /// <summary>Rendering or playing: the button stops it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph), nameof(Label), nameof(IsIdle))]
    public partial bool IsActive { get; private set; }

    public bool IsIdle => !IsActive;

    public string Glyph => IsActive ? "stop" : "listen";

    public string Label => IsActive ? "Stop" : "Listen";

    /// <summary>"Rendering 40%", "Playing", the peak level.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    /// <summary>What went wrong or was guessed, or where the file went: for the status bar.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Keeps <see cref="Nets"/> up with the schematic (the window's timer), and the choice while its net exists.</summary>
    public void Refresh()
    {
        if (ReferenceEquals(_listed, _editor.Project)) return;
        _listed = _editor.Project;
        var nets = AudioRenderer.Nets(_listed);
        var net = Net is { } chosen && nets.Contains(chosen) ? chosen : AudioRenderer.DefaultNet(nets);
        if (!nets.SequenceEqual(Nets)) Nets = nets;
        Net = net;
    }

    /// <summary>Renders the net and plays it; while that goes on, stops it.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task ListenAsync()
    {
        if (IsActive)
        {
            _cancel?.Cancel();
            return;
        }
        await RunAsync(async (net, clip, cancel) =>
        {
            if (clip.IsSilent)
            {
                Message = $"{net} is silent: is there a signal source, and is this the right net?";
                return;
            }
            if (Player is null) return;
            Status = $"Playing · {Level(clip)}";
            await Player.PlayAsync(clip, cancel);
        });
    }

    /// <summary>Renders the net and saves it as a WAV.</summary>
    [RelayCommand]
    public async Task SaveWavAsync()
    {
        if (IsActive || PickWavPath is null) return;
        Refresh();
        if (await PickWavPath(Net ?? "sound") is not { } path) return;
        await RunAsync((net, clip, _) =>
        {
            clip.SaveWav(path);
            Message = $"Saved {net} as {Path.GetFileName(path)} ({Level(clip)})";
            return Task.CompletedTask;
        });
    }

    private async Task RunAsync(Func<string, AudioClip, CancellationToken, Task> use)
    {
        if (IsActive) return;
        Refresh();
        Message = null;
        if (Net is not { } net)
        {
            Message = "There is no net to listen to yet";
            return;
        }
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        IsActive = true;
        var end = "";
        try
        {
            var audio = await RenderAsync(net, cancel.Token);
            if (audio.Warnings is [var first, ..]) Message = $"Simulated with a guess: {first}";
            end = Level(audio.Clip);
            await use(net, audio.Clip, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (Exception e) when (e is SimulationException or AudioPlayerException or IOException or UnauthorizedAccessException)
        {
            Message = $"Could not listen to {net}: {e.Message}";
        }
        finally
        {
            _cancel = null;
            IsActive = false;
            Status = end;
        }
    }

    private async Task<AudioRender> RenderAsync(string net, CancellationToken cancel)
    {
        var (project, positions, signals, input) = (_editor.Project, _positions(), _signals(), Input ?? Inputs[0]);
        var clip = input.Clip;
        // A little past the end of a sound: what the circuit does with it may ring on.
        var seconds = Length.Seconds > 0 ? Length.Seconds : clip is null ? 3 : clip.Seconds + 0.3;
        AudioInput? through = null;
        if (clip is not null)
        {
            if (Analyses.Sources(project) is not [var source, ..]) throw new SimulationException("there is no signal source for the sound to come from; place one at the input");
            through = new(source.Id, clip);
        }
        if (_last is { } last && ReferenceEquals(last.Project, project) && last.Net == net && last.Seconds == seconds && last.Input == input
            && last.Positions.Count == positions.Count && !last.Positions.Except(positions).Any()
            && last.Signals.Count == signals.Count && !last.Signals.Except(signals).Any())
        {
            return last.Audio;
        }
        Status = "Rendering";
        var rendering = true;
        var progress = new Progress<double>(done =>
        {
            // Reports are posted: one may arrive after the render.
            if (rendering) Status = FormattableString.Invariant($"Rendering {done * 100:0}%");
        });
        try
        {
            var audio = await Task.Run(() => AudioRenderer.Render(project, net, seconds, positions, ((IProgress<double>)progress).Report, signals, through, cancel), cancel);
            _last = new(project, net, seconds, positions, signals, input, audio);
            return audio;
        }
        finally
        {
            rendering = false;
        }
    }

    // The sound is normalised: the level says how strong the signal really is.
    private static string Level(AudioClip clip) => $"peak {ValueText.Format(clip.Peak, Unit.Volt)}";

    /// <summary>Stops rendering or playing.</summary>
    public void Dispose() => _cancel?.Cancel();
}
