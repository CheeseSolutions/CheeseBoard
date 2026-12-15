using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Persistence;

namespace CheeseBoard.App.Schematic;

/// <summary>A sample circuit shipped with the app (the repo's <c>samples/</c> folder, embedded in the app).</summary>
public sealed record Example(string File, string Title, string Description)
{
    /// <summary>The examples, simplest first.</summary>
    public static IReadOnlyList<Example> All { get; } =
    [
        new("starter.cheeseboard", "Starter: divider and LED", "A 9 V source, a resistor divider and an LED with its series resistor"),
        new("class-a-transistor.cheeseboard", "Class-A transistor stage", "A 2N3904 common-emitter stage: divider bias, bypassed emitter, about 30 dB of gain"),
        new("class-a-tube.cheeseboard", "Class-A tube stage", "Half a 12AX7 as a common-cathode stage at 250 V, cathode bypassed, about 35 dB"),
        new("vibrato.cheeseboard", "JFET/BJT vibrato", "A BJT phase-shift LFO sweeping two JFET-tuned phase-shift stages; rate, depth and bias pots"),
        new("tremolo.cheeseboard", "EA tremolo", "A JFET buffer and a BJT gain stage whose gain an LFO varies through a second JFET; speed, depth and volume pots"),
    ];

    /// <summary>Reads the example's project from the app's resources.</summary>
    public Project Load()
    {
        using var stream = typeof(Example).Assembly.GetManifestResourceStream("Samples/" + File)
            ?? throw new FileNotFoundException($"The example {File} is not in the app's resources.", File);
        return ProjectFile.Load(stream);
    }
}
