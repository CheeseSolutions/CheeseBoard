// A digital delay as in echo pedals (like a PT2399): what goes in comes out later.
// The value is the delay (300ms). OUT is the echo alone; mix it with the input outside.
Part("Delay line", prefix: "U", value: "300ms", description: "The input again, after a while");

Pin("1", "V+", Top, PowerIn);
Pin("2", "IN", Left, Input);
Pin("3", "OUT", Right, Output);
Pin("4", "REF", Left, Output);
Pin("5", "GND", Bottom, PowerIn);
Footprint("dip-8-w3");

// 20 000 samples a second, as much as the delay needs.
const double Rate = 20000;
var memory = new double[Max(2, (int)(Clamp(Number(0.3), 0.001, 5) * Rate))];
var written = 0L;

Step(p =>
{
    var (supply, middle) = (p["V+"] - p["GND"], (p["V+"] + p["GND"]) / 2);
    var signal = Clamp(p["IN"] - middle, -supply / 2, supply / 2);
    while (written < (long)(p.Time * Rate)) memory[written++ % memory.Length] = signal;
    // The oldest sample is the next to be written over.
    p["OUT"] = middle + memory[written % memory.Length];
    p["REF"] = middle;
});
