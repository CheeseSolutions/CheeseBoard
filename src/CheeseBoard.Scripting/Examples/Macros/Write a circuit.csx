// A circuit written as a list of parts and connections: Redraw makes the drawing.
var q = Add("NPN transistor", "2N3904");
var (r1, r2, rc, re) = (Add("Resistor", "100k"), Add("Resistor", "22k"), Add("Resistor", "4k7"), Add("Resistor", "1k"));
var (cin, cout) = (Add("Capacitor", "100n"), Add("Capacitor", "100n"));

Connect("IN", $"{cin.Name}.1");
Connect("BASE", $"{cin.Name}.2", $"{r1.Name}.2", $"{r2.Name}.1", $"{q.Name}.B");
Connect("COLLECTOR", $"{rc.Name}.2", $"{q.Name}.C", $"{cout.Name}.1");
Connect("EMITTER", $"{re.Name}.1", $"{q.Name}.E");
Connect("OUT", $"{cout.Name}.2");
Connect("+9V", $"{r1.Name}.1", $"{rc.Name}.1");
Connect("GND", $"{r2.Name}.2", $"{re.Name}.2");
Redraw();
Print($"{Parts.Count} parts, {Nets.Count} nets");
