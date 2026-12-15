using System.Buffers.Binary;

namespace CheeseBoard.Simulation.Tests;

public sealed class AudioRendererTests
{
    [Fact]
    public void Renders_the_class_a_amp_as_a_clean_tone_around_zero()
    {
        var fractions = new List<double>();
        var clip = AudioRenderer.Render(Samples.Load("class-a-transistor.cheeseboard"), "OUT", 0.5, progress: fractions.Add, cancel: TestContext.Current.CancellationToken).Clip;
        Assert.Equal(0.5, clip.Seconds, 6);
        Assert.InRange(clip.Peak, 0.7, 1.2);
        var samples = clip.Samples.ToArray();
        Assert.InRange(samples.Average(), -0.05, 0.05);
        Assert.InRange(samples.Zip(samples.Skip(1)).Count(p => p.First < 0 && p.Second >= 0), 498, 502);
        Assert.Equal(fractions.Order(), fractions);
        Assert.InRange(fractions[^1], 0.98, 1);

        // Samples land at even times: what is left beside 1 kHz and its harmonics is small (jitter would spread out).
        var tail = samples[^(AudioRenderer.SampleRate / 5)..];
        var rest = tail.Select(s => (double)s).ToArray();
        for (var h = 0; h <= 10; ++h)
        {
            var w = 2 * Math.PI * 1000 * h / AudioRenderer.SampleRate;
            var a = tail.Select((s, i) => s * Math.Cos(w * i)).Sum() * (h == 0 ? 1 : 2) / tail.Length;
            var b = tail.Select((s, i) => s * Math.Sin(w * i)).Sum() * 2 / tail.Length;
            for (var i = 0; i < rest.Length; ++i) rest[i] -= a * Math.Cos(w * i) + b * Math.Sin(w * i);
        }
        Assert.InRange(Math.Sqrt(rest.Average(r => r * r)), 0, 0.005);
    }

    [Fact]
    public void A_supply_is_silent_and_an_unknown_net_or_no_ground_is_refused()
    {
        var cancel = TestContext.Current.CancellationToken;
        var project = Samples.Load("class-a-transistor.cheeseboard");
        Assert.True(AudioRenderer.Render(project, "+9V", 0.01, cancel: cancel).Clip.IsSilent);
        Assert.Throws<SimulationException>(() => AudioRenderer.Render(project, "nope", 0.01, cancel: cancel));
        Assert.Throws<SimulationException>(() => AudioRenderer.Render(CheeseBoard.Core.Documents.Project.Empty, "OUT", 0.01, cancel: cancel));
        Assert.Throws<OperationCanceledException>(() => AudioRenderer.Render(project, "OUT", 1, cancel: new CancellationToken(true)));
    }

    [Fact]
    public void Offers_the_output_first_and_the_supplies_last()
    {
        var nets = AudioRenderer.Nets(Samples.Load("vibrato.cheeseboard"));
        Assert.Equal("OUT", AudioRenderer.DefaultNet(nets));
        Assert.DoesNotContain("GND", nets);
        Assert.Equal("+9V", nets[^1]);
        Assert.Null(AudioRenderer.DefaultNet([]));
    }

    [Fact]
    public void Writes_a_normalised_16_bit_wav()
    {
        var clip = new AudioClip([.. Enumerable.Range(0, 4800).Select(i => (float)(0.01 * Math.Sin(i * 0.1)))], 48000);
        using var stream = new MemoryStream();
        clip.WriteWav(stream);
        var wav = stream.ToArray();
        Assert.Equal(44 + 9600, wav.Length);
        Assert.Equal("RIFF"u8, wav.AsSpan(0, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal(48000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(9600, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)));
        var values = Enumerable.Range(0, 4800).Select(i => (int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + i * 2))).ToArray();
        Assert.InRange(values.Max(), 22800, 22940);
        Assert.Equal(0, values[0]);
        Assert.Equal(0, values[^1]);
    }
}
