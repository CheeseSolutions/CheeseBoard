namespace CheeseBoard.Simulation;

/// <summary>
/// Sounds to play through a circuit when no recording is at hand: plucked strings (Karplus and Strong's algorithm, a
/// delay line that loses its highs each time round). The same samples every time.
/// </summary>
public static class TestSounds
{
    private const int Rate = 48000;

    /// <summary>An open E major chord, strummed, ringing for 3 s.</summary>
    public static AudioClip GuitarChord()
    {
        var samples = new float[3 * Rate];
        double[] strings = [82.41, 123.47, 164.81, 207.65, 246.94, 329.63];
        for (var i = 0; i < strings.Length; ++i) Pluck(samples, i * 0.018, strings[i], 2.9, 0.8, i);
        return new(samples, Rate);
    }

    /// <summary>A run up the minor pentatonic scale on single notes, 4 s.</summary>
    public static AudioClip GuitarNotes()
    {
        var samples = new float[4 * Rate];
        double[] notes = [110, 130.81, 146.83, 164.81, 196, 220, 196, 220];
        for (var i = 0; i < notes.Length; ++i) Pluck(samples, i * 0.4, notes[i], i == notes.Length - 1 ? 1.2 : 0.42, 1, i);
        return new(samples, Rate);
    }

    private static void Pluck(float[] samples, double at, double frequency, double seconds, double level, int seed)
    {
        // The loop is a whole delay, a half for the averaging, and an all-pass for the fraction left, so it is in tune.
        var period = Rate / frequency;
        var length = (int)(period - 0.5 - 0.1);
        var fraction = period - 0.5 - length;
        var allPass = (1 - fraction) / (1 + fraction);
        var line = new double[length];
        var noise = (uint)(seed * 7919 + 12345);
        var smooth = 0.0;
        for (var i = 0; i < length; ++i)
        {
            noise = noise * 1664525 + 1013904223;
            // A pick is softer than white noise.
            smooth += 0.45 * (noise / (double)uint.MaxValue * 2 - 1 - smooth);
            line[i] = smooth;
        }
        var mean = line.Average();
        var start = (int)(at * Rate);
        var count = Math.Min((int)(seconds * Rate), samples.Length - start);
        var (last, passIn, passOut) = (0.0, 0.0, 0.0);
        for (var i = 0; i < count; ++i)
        {
            var now = line[i % length] - (i < length ? mean : 0);
            var averaged = 0.998 * (now + last) / 2;
            last = now;
            passOut = allPass * (averaged - passOut) + passIn;
            passIn = averaged;
            line[i % length] = passOut;
            var fade = Math.Min(1, (count - i) / (0.01 * Rate));
            samples[start + i] += (float)(level * now * fade);
        }
    }
}
