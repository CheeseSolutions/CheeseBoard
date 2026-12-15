using System.Buffers.Binary;

namespace CheeseBoard.Simulation;

/// <summary>A net's voltage as sound: mono samples in volts around 0 (the DC is taken out).</summary>
public sealed class AudioClip(float[] samples, int sampleRate)
{
    /// <summary>Below this peak (volts) a net counts as silent: turning it up would only play the solver's noise.</summary>
    public const double SilentPeak = 10e-6;

    /// <summary>How loud the loudest sample is written, of full scale (about −3 dB).</summary>
    private const double Level = 0.7;

    private const double FadeSeconds = 5e-3;

    public ReadOnlyMemory<float> Samples { get; } = samples;

    public int SampleRate { get; } = sampleRate;

    public double Seconds => (double)Samples.Length / SampleRate;

    /// <summary>The largest swing from 0, in volts: the real level, which the normalised WAV does not tell.</summary>
    public double Peak { get; } = samples.Length == 0 ? 0 : samples.Max(s => Math.Abs((double)s));

    public bool IsSilent => Peak < SilentPeak;

    /// <summary>
    /// Writes a 16-bit mono WAV, normalised so the peak is just below full scale (a 10 mV and a 100 V signal both play
    /// at a sane volume), with a few milliseconds of fade at both ends against clicks. A silent clip stays silent.
    /// </summary>
    public void WriteWav(Stream stream)
    {
        var samples = Samples.Span;
        var data = new byte[44 + samples.Length * 2];
        var header = data.AsSpan();
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], data.Length - 8);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1); // mono
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], SampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], samples.Length * 2);
        var gain = IsSilent ? 0 : Level * short.MaxValue / Peak;
        var fade = Math.Max(1, FadeSeconds * SampleRate);
        for (var i = 0; i < samples.Length; ++i)
        {
            var edge = Math.Min(1, Math.Min(i, samples.Length - 1 - i) / fade);
            BinaryPrimitives.WriteInt16LittleEndian(header[(44 + i * 2)..], (short)Math.Round(samples[i] * gain * edge));
        }
        stream.Write(data);
    }

    /// <summary>Writes the WAV to a file, replacing it.</summary>
    public void SaveWav(string path)
    {
        using var file = File.Create(path);
        WriteWav(file);
    }
}
