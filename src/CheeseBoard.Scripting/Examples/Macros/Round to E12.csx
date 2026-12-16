// Rounds the selected resistors and capacitors (or all, if nothing is selected) to the nearest E12 value.
double[] e12 = [1, 1.2, 1.5, 1.8, 2.2, 2.7, 3.3, 3.9, 4.7, 5.6, 6.8, 8.2, 10];

var changed = 0;
foreach (var part in Selected.Count > 0 ? Selected : Parts)
{
    if (!part.Name.StartsWith("R") && !part.Name.StartsWith("C")) continue;
    if (!(part.Number > 0)) continue;
    var decade = Pow(10, Floor(Log10(part.Number)));
    var nearest = e12.MinBy(v => Abs(Log(v * decade / part.Number))) * decade;
    if (Abs(nearest / part.Number - 1) < 0.001) continue;
    var before = part.Value;
    part.Number = nearest;
    Print($"{part.Name}: {before} -> {part.Value}");
    ++changed;
}
Print($"{changed} values changed");
