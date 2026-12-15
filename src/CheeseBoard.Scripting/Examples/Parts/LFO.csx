// An oscillator for slow modulation: a triangle and a square, between ground and the supply.
// The value is the speed (2Hz); a voltage on RATE makes it up to 5 times faster.
Part("LFO", prefix: "U", value: "2Hz", description: "Triangle and square, speed by value and voltage");

Pin("1", "V+", Top, PowerIn);
Pin("2", "RATE", Left, Input);
Pin("3", "TRI", Right, Output);
Pin("4", "SQR", Right, Output);
Pin("5", "GND", Bottom, PowerIn);
Footprint("dip-8-w3");

var phase = 0.0;
Step(p =>
{
    var supply = Max(0, p["V+"] - p["GND"]);
    var speed = Number(2) * (1 + 4 * Clamp(p["RATE"] / Max(supply, 0.1), 0, 1));
    phase = (phase + p.Delta * speed) % 1;
    var triangle = phase < 0.5 ? 2 * phase : 2 - 2 * phase;
    p["TRI"] = p["GND"] + supply * triangle;
    p["SQR"] = p["GND"] + (phase < 0.5 ? supply : 0);
});
