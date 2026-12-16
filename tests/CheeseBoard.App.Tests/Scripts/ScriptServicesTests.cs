using CheeseBoard.App.Scripts;

namespace CheeseBoard.App.Tests.Scripts;

public sealed class ScriptServicesTests
{
    [Theory]
    [InlineData(true, "Find(\"R1\").", "Value", "value as written")]
    [InlineData(true, "Conn", "Connect", "Connects pins")]
    [InlineData(false, "Pi", "Pin", "box symbol")]
    [InlineData(false, "Step(p => { p.", "Delta", "since the last step")]
    public async Task Completion_offers_what_scripts_have_with_its_documentation(bool macro, string code, string expected, string documentation)
    {
        var services = ScriptServices.For(macro);
        var (items, _) = await services.CompleteAsync(code, code.Length, null);
        var item = items.First(i => i.DisplayText == expected);
        Assert.Contains(documentation, await services.DescribeAsync(code, item), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Diagnostics_know_which_kind_of_script_it_is()
    {
        Assert.Empty(await ScriptServices.For(macro: true).DiagnoseAsync("Print(Parts.Count);"));
        Assert.NotEmpty(await ScriptServices.For(macro: false).DiagnoseAsync("Print(Parts.Count);"));
        var d = Assert.Single(await ScriptServices.For(macro: false).DiagnoseAsync("Part(\"A\");\nPin(1);"));
        Assert.Equal((2, true), (d.Line, d.IsError));
    }
}
