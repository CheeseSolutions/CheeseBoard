// Lists every part with the nets its pins are on.
foreach (var part in Parts)
{
    var pins = part.Pins.Select(pin => $"{pin}: {part.Net(pin) ?? "not connected"}");
    Print($"{part.Name,-5} {part.Value,-10} {part.Part,-24} {string.Join(", ", pins)}");
}
