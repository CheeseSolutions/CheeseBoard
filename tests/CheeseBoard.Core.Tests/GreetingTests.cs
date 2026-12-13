using CheeseBoard.Core;

namespace CheeseBoard.Core.Tests;

public sealed class GreetingTests
{
    [Theory]
    [InlineData("", "Hello from CheeseBoard.")]
    [InlineData("  Ada ", "Hello, Ada, from CheeseBoard.")]
    public void Greets(string name, string expected) => Assert.Equal(expected, Greeting.For(name));
}
