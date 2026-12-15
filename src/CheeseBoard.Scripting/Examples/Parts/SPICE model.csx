// A part simulated by a SPICE subcircuit: its nodes are the pins in the order they are added here.
Part("Tone control", prefix: "U", value: "treble cut", description: "A one-knob filter as one part");

Pin("1", "IN", Left);
Pin("2", "OUT", Right);
Pin("3", "GND", Bottom);
Pad("IN", 0, 0);
Pad("OUT", 2, 0);
Pad("GND", 4, 0);
FootprintBody(-0.5, -0.6, 4.5, 0.6, heightMm: 8);

Spice("""
    .subckt TONE IN OUT GND
    R1 IN OUT 10k
    C1 OUT GND 10n
    .ends TONE
    """);
