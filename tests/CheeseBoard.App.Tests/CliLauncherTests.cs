using System.Runtime.Versioning;

namespace CheeseBoard.App.Tests;

public class CliLauncherTests
{
    [Theory]
    [InlineData(true, "cli")]
    [InlineData(true, "cli", "check", "amp.cheeseboard")]
    [InlineData(false)]
    [InlineData(false, "amp.cheeseboard")]
    [InlineData(false, "amp.cheeseboard", "cli")]
    public void OnlyTheFirstArgumentCallsTheCommand(bool expected, params string[] args) =>
        Assert.Equal(expected, CliLauncher.IsCall(args));

    [Fact]
    public void AMissingCommandIsAnError()
    {
        var folder = Directory.CreateTempSubdirectory("cheeseboard-cli-");
        try
        {
            Assert.Equal(1, CliLauncher.Run(["cli", "--version"], folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void PassesTheArgumentsAndTheExitCodeOn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The stand-in command is a shell script.");
        var folder = Directory.CreateTempSubdirectory("cheeseboard-cli-");
        try
        {
            var program = Path.Combine(folder.FullName, "cheeseboard-cli");
            File.WriteAllText(program, "#!/bin/sh\n[ \"$#\" = 2 ] && [ \"$1\" = check ] && [ \"$2\" = \"my amp.cheeseboard\" ] && exit 7\nexit 3\n");
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Assert.Equal(7, CliLauncher.Run(["cli", "check", "my amp.cheeseboard"], folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
