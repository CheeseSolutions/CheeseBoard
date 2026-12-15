using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;
using CheeseBoard.Core.Values;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CheeseBoard.App.Schematic;

/// <summary>A pot taper as the properties panel offers it.</summary>
public sealed record TaperChoice(string Label, PotTaper Taper)
{
    public override string ToString() => Label;
}

/// <summary>An input device the user can operate while the simulation runs (the Controls panel, the drawing).</summary>
public sealed partial class ControlItem(ComponentId component, string label, InputDevice device, double position, Action<ControlItem> changed) : ObservableObject
{
    public ComponentId Component { get; } = component;

    /// <summary>"RV1 (A100k)", "SW1".</summary>
    public string Label { get; } = label;

    public InputDevice Device { get; } = device;

    /// <summary>Moves smoothly: a pot, a light, a temperature.</summary>
    public bool IsKnob => Device.Positions == 0;

    /// <summary>Stays in one of two positions.</summary>
    public bool IsSwitch => Device is { Kind: InputKind.Switch, Positions: 2 };

    /// <summary>Stays in one of more positions: a rotary switch.</summary>
    public bool IsSelector => Device is { Kind: InputKind.Switch, Positions: > 2 };

    public bool IsButton => Device.Kind == InputKind.Button;

    /// <summary>The distance between a rotary switch's positions.</summary>
    public double Tick => Device.Positions > 1 ? 1.0 / (Device.Positions - 1) : 0;

    public string OnText => Device.Readout(1);

    public string OffText => Device.Readout(0);

    /// <summary>0 to 1, as <see cref="InputDevice"/> has it.</summary>
    public double Position
    {
        get => field;
        set
        {
            value = Device.Snap(value);
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsOn));
                OnPropertyChanged(nameof(Readout));
                changed(this);
            }
        }
    } = position;

    /// <summary>What it is set to: "62 % · 14 kΩ", "To 3", "10 lx".</summary>
    public string Readout => Device.Readout(Position);

    /// <summary>A switch as a toggle, a button as held.</summary>
    public bool IsOn
    {
        get => Position >= 0.5;
        set => Position = value ? 1 : 0;
    }
}

/// <summary>A signal source whose level, frequency and waveform the user changes while the simulation runs.</summary>
public sealed partial class SignalItem : ObservableObject
{
    private const double Quietest = 1e-3, Lowest = 0.1, Highest = 20e3;

    private readonly double _loudest;
    private readonly Action<SignalItem> _changed;
    private SignalSpec _spec;

    public SignalItem(ComponentId component, string label, SignalSpec spec, Action<SignalItem> changed)
    {
        (Component, Label, _spec, _changed) = (component, label, spec, changed);
        _loudest = Math.Max(10, Math.Abs(spec.Amplitude));
    }

    public ComponentId Component { get; }

    public string Label { get; }

    public SignalSpec Spec
    {
        get => _spec;
        set
        {
            if (value == _spec) return;
            _spec = value;
            OnPropertyChanged(string.Empty);
            _changed(this);
        }
    }

    public IReadOnlyList<Waveform> Waveforms { get; } = Enum.GetValues<Waveform>();

    public Waveform Waveform
    {
        get => _spec.Waveform;
        set => Spec = _spec with { Waveform = value };
    }

    public bool IsPeriodic => _spec.Waveform != Waveform.Dc;

    /// <summary>The amplitude on a log scale, 0 (1 mV) to 1 (10 V).</summary>
    public double Level
    {
        get => Place(Math.Abs(_spec.Amplitude), Quietest, _loudest);
        // A slider echoes the value it was given: only a real move may round it to the scale.
        set
        {
            if (Moved(value, Level)) Spec = _spec with { Amplitude = (_spec.Amplitude < 0 ? -1 : 1) * Round(At(value, Quietest, _loudest)) };
        }
    }

    public string LevelText => ValueText.Format(_spec.Amplitude, Unit.Volt) + (IsPeriodic ? " peak" : "");

    /// <summary>The frequency on a log scale, 0 (0.1 Hz) to 1 (20 kHz).</summary>
    public double Pitch
    {
        get => Place(_spec.Frequency, Lowest, Highest);
        set
        {
            if (Moved(value, Pitch)) Spec = _spec with { Frequency = Round(At(value, Lowest, Highest)) };
        }
    }

    public string PitchText => $"{ValueText.Format(_spec.Frequency, Unit.Hertz)}";

    private static bool Moved(double value, double from) => double.IsFinite(value) && Math.Abs(Math.Clamp(value, 0, 1) - from) > 1e-9;

    private static double Place(double value, double low, double high) => Math.Clamp(Math.Log(Math.Max(value, low) / low) / Math.Log(high / low), 0, 1);

    private static double At(double place, double low, double high) => low * Math.Pow(high / low, Math.Clamp(place, 0, 1));

    // Three digits: what the value text keeps.
    private static double Round(double value)
    {
        var scale = Math.Pow(10, 2 - Math.Floor(Math.Log10(value)));
        return Math.Round(value * scale) / scale;
    }
}
