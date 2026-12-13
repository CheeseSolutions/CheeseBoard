namespace CheeseBoard.Core.Values;

/// <summary>The waveform of a signal source.</summary>
public enum Waveform
{
    Sine,
    Square,
    Triangle,
    Dc,
}

/// <summary>
/// A signal source's value as people write it: <c>sine 100mV 1kHz</c>, <c>square 1V 50Hz</c>, <c>dc 1.5V</c>, optionally
/// with <c>offset 4.5V</c>. Words may come in any order; the amplitude is the peak, the default a 100 mV, 1 kHz sine.
/// </summary>
public sealed record SignalSpec(Waveform Waveform, double Amplitude, double Frequency, double Offset = 0)
{
    public static SignalSpec Default { get; } = new(Waveform.Sine, 0.1, 1000);

    /// <summary>The value text that <see cref="TryParse"/> reads back: <c>sine 100mV 1kHz offset 4.5V</c>.</summary>
    public string ToText()
    {
        static string Compact(double value, Unit unit) => ValueText.Format(value, unit).Replace(" ", "", StringComparison.Ordinal);
        var text = Waveform == Waveform.Dc
            ? $"dc {Compact(Amplitude, Unit.Volt)}"
            : $"{Waveform.ToString().ToLowerInvariant()} {Compact(Amplitude, Unit.Volt)} {Compact(Frequency, Unit.None)}Hz";
        return Offset == 0 ? text : $"{text} offset {Compact(Offset, Unit.Volt)}";
    }

    /// <summary>Parses a signal description; false (and <see cref="Default"/>) if a word is not understood.</summary>
    public static bool TryParse(string? text, out SignalSpec spec)
    {
        spec = Default;
        var (waveform, amplitude, frequency, offset) = (Default.Waveform, Default.Amplitude, Default.Frequency, Default.Offset);
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < words.Length; ++i)
        {
            var word = words[i];
            switch (word.ToLowerInvariant())
            {
                case "sine" or "sin":
                    waveform = Waveform.Sine;
                    continue;
                case "square":
                    waveform = Waveform.Square;
                    continue;
                case "triangle":
                    waveform = Waveform.Triangle;
                    continue;
                case "dc":
                    waveform = Waveform.Dc;
                    continue;
                case "offset" when i + 1 < words.Length && ValueText.TryParse(words[i + 1], Unit.Volt, out var o):
                    offset = o;
                    ++i;
                    continue;
            }
            if (word.EndsWith("Hz", StringComparison.OrdinalIgnoreCase) && ValueText.TryParse(word[..^2], Unit.None, out var f) && f > 0)
            {
                frequency = f;
            }
            else if (word.EndsWith('V') && ValueText.TryParse(word, Unit.Volt, out var a))
            {
                amplitude = a;
            }
            else
            {
                return false;
            }
        }
        spec = new(waveform, amplitude, frequency, offset);
        return true;
    }
}
