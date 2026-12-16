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

    /// <summary>Reads a WAV file: PCM of 8 to 32 bits or floating point, any rate, its channels mixed to one.</summary>
    /// <exception cref="InvalidDataException">It is not such a file.</exception>
    public static AudioClip LoadWav(string path) => ReadWav(File.ReadAllBytes(path));

    /// <inheritdoc cref="LoadWav"/>
    public static AudioClip ReadWav(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || !file[..4].SequenceEqual("RIFF"u8) || !file[8..12].SequenceEqual("WAVE"u8)) throw new InvalidDataException("It is not a WAV file.");
        var (format, channels, rate, bits) = (0, 0, 0, 0);
        for (var at = 12; at + 8 <= file.Length;)
        {
            var id = file.Slice(at, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]);
            // A recorder that was cut off leaves a size that is too big (or the most there is): take what is there.
            var body = file.Slice(at + 8, (int)Math.Min(size, file.Length - at - 8));
            if (id.SequenceEqual("fmt "u8) && body.Length >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                // The extensible form keeps the real format further on.
                if (format == 0xFFFE && body.Length >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (channels is < 1 or > 64 || rate is < 1000 or > 1_000_000 || !((format == 1 && bits is 8 or 16 or 24 or 32) || (format == 3 && bits is 32 or 64)))
                {
                    throw new InvalidDataException("Its sound is in a form CheeseBoard cannot read: save it as 16-bit PCM.");
                }
                return new(Mix(body, format == 3, channels, bits / 8), rate);
            }
            // Chunks start at even places.
            var next = at + 8L + size + (size & 1);
            if (next > file.Length) break;
            at = (int)next;
        }
        throw new InvalidDataException("It has no sound in it.");
    }

    private static float[] Mix(ReadOnlySpan<byte> data, bool isFloat, int channels, int bytes)
    {
        var samples = new float[data.Length / (channels * bytes)];
        for (var i = 0; i < samples.Length; ++i)
        {
            var sum = 0.0;
            for (var c = 0; c < channels; ++c)
            {
                var s = data.Slice((i * channels + c) * bytes, bytes);
                var value = (isFloat, bytes) switch
                {
                    (true, 4) => BinaryPrimitives.ReadSingleLittleEndian(s),
                    (true, _) => BinaryPrimitives.ReadDoubleLittleEndian(s),
                    (_, 1) => (s[0] - 128) / 128.0,
                    (_, 2) => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768.0,
                    (_, 3) => (s[0] | s[1] << 8 | (sbyte)s[2] << 16) / 8388608.0,
                    _ => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648.0,
                };
                if (double.IsFinite(value)) sum += value;
            }
            samples[i] = (float)(sum / channels);
        }
        return samples;
    }

    /// <summary>Writes the WAV to a file, replacing it.</summary>
    public void SaveWav(string path)
    {
        using var file = File.Create(path);
        WriteWav(file);
    }
}
