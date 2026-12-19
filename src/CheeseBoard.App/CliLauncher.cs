using System.Diagnostics;

namespace CheeseBoard.App;

/// <summary>
/// The packages start the app, and an AppImage has no other way in: <c>CheeseBoard.AppImage cli check my.cheeseboard</c>
/// runs the <c>cheeseboard-cli</c> command that ships next to the app.
/// </summary>
internal static class CliLauncher
{
    /// <summary>The first argument that hands the rest over to the command.</summary>
    public const string Verb = "cli";

    public static bool IsCall(string[] args) => args is [Verb, ..];

    /// <summary>Runs the command in <paramref name="folder"/> with the arguments after the verb; returns its exit code.</summary>
    public static int Run(string[] args, string folder)
    {
        var program = Path.Combine(folder, OperatingSystem.IsWindows() ? "cheeseboard-cli.exe" : "cheeseboard-cli");
        if (!File.Exists(program))
        {
            Console.Error.WriteLine($"error: the cheeseboard-cli command is not installed next to the app ({program}).");
            return 1;
        }
        using var process = Process.Start(new ProcessStartInfo(program, args[1..]) { UseShellExecute = false })!;
        process.WaitForExit();
        return process.ExitCode;
    }
}
