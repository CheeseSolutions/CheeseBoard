// A flip-flop that divides by two: OUT changes at every rise of CLK. Two of them make an octave down the pedal way.
Part("Divide by 2", prefix: "U", value: "÷2", description: "Toggles at every rising edge of CLK");

Pin("1", "CLK", Left, Input);
Pin("2", "OUT", Right, Output);
Pin("3", "V+", Top, PowerIn);
Pin("4", "GND", Bottom, PowerIn);
Footprint("dip-8-w3");

var (high, on) = (false, false);
Step(p =>
{
    var (supply, clock) = (p["V+"] - p["GND"], p["CLK"] - p["GND"]);
    // Two thresholds, so a slow or noisy edge counts once.
    if (!high && clock > supply * 0.6)
    {
        high = true;
        on = !on;
    }
    else if (clock < supply * 0.4)
    {
        high = false;
    }
    p["OUT"] = p["GND"] + (on ? supply : 0);
});
