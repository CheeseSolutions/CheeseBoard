namespace CheeseBoard.Scripting.Tests;

public sealed class ScriptFilesTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("cheeseboard-scripts-").FullName;

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public void Trust_is_by_the_text_and_kept()
    {
        var path = Path.Combine(_home, "data", ScriptTrust.FileName);
        var trust = new ScriptTrust(path);
        Assert.All(ScriptExample.All, e => Assert.True(trust.IsTrusted(e.Code)));
        Assert.False(trust.IsTrusted("a"));
        trust.Trust("a\nb");
        trust.Trust("a\nb");
        Assert.Single(File.ReadAllLines(path));
        var later = new ScriptTrust(path);
        // Line ends change on the way through git and Windows; the code does not.
        Assert.True(later.IsTrusted("a\r\nb"));
        Assert.False(later.IsTrusted("a\nb "));
    }

    [Fact]
    public void Macros_are_files()
    {
        var folder = new MacroFolder(Path.Combine(_home, "scripts"));
        Assert.Empty(folder.Files());
        var file = folder.Save("What: if?", "Print(1);");
        Assert.Equal("What- if-.csx", Path.GetFileName(file));
        folder.Save("What: if?", "Print(2);");
        Assert.Equal("Print(2);", File.ReadAllText(Assert.Single(folder.Files())));
    }
}
