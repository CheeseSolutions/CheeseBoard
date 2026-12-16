using System.Buffers.Binary;
using System.Text;
using CheeseBoard.Core.Documents;

namespace CheeseBoard.Simulation.Tests;

/// <summary>Reading WAV files, and playing them through a circuit.</summary>
public sealed class AudioInputTests
{
    private static byte[] Wav(int format, int channels, int rate, int bits, byte[] data, bool extensible = false, string? before = null)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        void Chunk(string id, byte[] body)
        {
            w.Write(Encoding.ASCII.GetBytes(id));
            w.Write(body.Length);
            w.Write(body);
            if (body.Length % 2 == 1) w.Write((byte)0);
        }
        w.Write("RIFF"u8);
        w.Write(0);
        w.Write("WAVE"u8);
        if (before is not null) Chunk(before, [1, 2, 3]);
        var fmt = new byte[extensible ? 40 : 16];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt, (ushort)(extensible ? 0xFFFE : format));
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2), (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(4), rate);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14), (ushort)bits);
        if (extensible) BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(24), (ushort)format);
        Chunk("fmt ", fmt);
        Chunk("data", data);
        return stream.ToArray();
    }

    [Fact]
    public void Reads_the_usual_forms()
    {
        static void Same(float[] expected, byte[] wav, int rate)
        {
            var clip = AudioClip.ReadWav(wav);
            Assert.Equal(rate, clip.SampleRate);
            Assert.Equal(expected, clip.Samples.ToArray());
        }
        Same([0.5f, -1], Wav(1, 1, 44100, 16, [0, 0x40, 0, 0x80]), 44100);
        Same([0.5f, -1], Wav(1, 1, 8000, 8, [192, 0], before: "LIST"), 8000);
        Same([0.5f, -1], Wav(1, 1, 96000, 24, [0, 0, 0x40, 0, 0, 0x80], extensible: true), 96000);
        Same([0.5f, -0.25f], Wav(3, 1, 48000, 32, [.. BitConverter.GetBytes(0.5f), .. BitConverter.GetBytes(-0.25f)]), 48000);
        // Stereo: the two sides' middle.
        Same([0.25f], Wav(1, 2, 44100, 16, [0, 0x40, 0, 0]), 44100);
    }

    [Fact]
    public void Reads_back_what_it_writes_and_refuses_what_is_not_a_wav()
    {
        using var stream = new MemoryStream();
        TestSounds.GuitarNotes().WriteWav(stream);
        var back = AudioClip.ReadWav(stream.ToArray());
        Assert.Equal(4, back.Seconds, 6);
        Assert.Equal(0.7, back.Peak, 3);
        // Cut off in the middle: what is there.
        Assert.InRange(AudioClip.ReadWav(stream.ToArray().AsSpan(0, 20000)).Seconds, 0.2, 0.21);
        Assert.Throws<InvalidDataException>(() => AudioClip.ReadWav("not a wav at all"u8));
        Assert.Throws<InvalidDataException>(() => AudioClip.ReadWav(Wav(85, 1, 44100, 16, [0, 0])));
        Assert.Throws<InvalidDataException>(() => AudioClip.ReadWav(stream.ToArray().AsSpan(0, 30)));
    }

    [Fact]
    public void The_test_sounds_are_in_tune()
    {
        // The first note is an A at 110 Hz: the sound is most like itself a whole period later.
        var samples = TestSounds.GuitarNotes().Samples.ToArray()[4800..16800];
        double Likeness(int lag) => samples[..^1000].Select((s, i) => (double)s * samples[i + lag]).Sum();
        var best = Enumerable.Range(300, 400).MaxBy(Likeness);
        Assert.InRange(48000.0 / best, 109.5, 110.5);
        Assert.False(TestSounds.GuitarChord().IsSilent);
    }

    [Fact]
    public void A_sound_goes_through_the_circuit_at_the_sources_level()
    {
        var project = Samples.Load("class-a-transistor.cheeseboard");
        var source = Analyses.Sources(project).Single().Id;
        // 440 Hz for a quarter of a second; the source plays 1 kHz by itself.
        var tone = new AudioClip([.. Enumerable.Range(0, 11025).Select(i => 0.3f * (float)Math.Sin(2 * Math.PI * 440 * i / 44100))], 44100);
        var clip = AudioRenderer.Render(project, "OUT", 0.5, input: new(source, tone), cancel: TestContext.Current.CancellationToken).Clip;
        var samples = clip.Samples.ToArray();
        var rising = samples[..12000].Zip(samples[1..12001]).Count(p => p.First < 0 && p.Second >= 0);
        Assert.InRange(rising, 108, 112);
        // At the source's 10 mV however loud the file is, times the gain at 440 Hz; and quiet once the sound is over.
        var expected = 0.01 * Analyses.Response(project, source, "OUT", 440, 441, 1, cancel: TestContext.Current.CancellationToken).Gains[0].Magnitude;
        Assert.InRange(clip.Peak, 0.8 * expected, 1.25 * expected);
        Assert.InRange(samples[^4800..].Max(Math.Abs), 0, 0.02);
        Assert.Throws<SimulationException>(() => AudioRenderer.Render(project, "OUT", 0.1, input: new(ComponentId.New(), tone), cancel: TestContext.Current.CancellationToken));
    }
}
