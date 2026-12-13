using CheeseBoard.Core.Values;

namespace CheeseBoard.Core.Tests.Values;

public sealed class SignalSpecTests
{
    [Theory]
    [InlineData("sine 100mV 1kHz", Waveform.Sine, 0.1, 1000, 0)]
    [InlineData("1kHz sine 10mV", Waveform.Sine, 0.01, 1000, 0)]
    [InlineData("square 1V 50Hz offset 4.5V", Waveform.Square, 1, 50, 4.5)]
    [InlineData("dc 1.5V", Waveform.Dc, 1.5, 1000, 0)]
    [InlineData("", Waveform.Sine, 0.1, 1000, 0)]
    public void Parses(string text, Waveform waveform, double amplitude, double frequency, double offset)
    {
        Assert.True(SignalSpec.TryParse(text, out var spec));
        Assert.Equal(new SignalSpec(waveform, amplitude, frequency, offset), spec);
    }

    [Theory]
    [InlineData("sine loud")]
    [InlineData("sine 1kOhm")]
    public void Rejects_words_it_does_not_know(string text) => Assert.False(SignalSpec.TryParse(text, out _));

    [Theory]
    [InlineData("sine 100mV 1kHz")]
    [InlineData("square 1V 50Hz offset 4.5V")]
    [InlineData("triangle 2.5V 440Hz")]
    [InlineData("dc 1.5V")]
    public void Writes_text_it_reads_back(string text)
    {
        Assert.True(SignalSpec.TryParse(text, out var spec));
        Assert.Equal(text, spec.ToText());
    }
}
