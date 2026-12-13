namespace CheeseBoard.Core;

/// <summary>A placeholder for the domain: replace it with CheeseBoard's first real type.</summary>
public static class Greeting
{
    public static string For(string name) =>
        string.IsNullOrWhiteSpace(name) ? "Hello from CheeseBoard." : $"Hello, {name.Trim()}, from CheeseBoard.";
}
