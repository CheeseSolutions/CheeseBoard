using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Persistence;

namespace CheeseBoard.Simulation.Tests;

/// <summary>The repo's sample circuits (<c>samples/</c>).</summary>
internal static class Samples
{
    public static Project Load(string file) => ProjectFile.Load(Path.Combine(Folder(), file));

    public static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var samples = Path.Combine(dir.FullName, "samples");
            if (Directory.Exists(samples) && Directory.Exists(Path.Combine(dir.FullName, "src"))) return samples;
        }
        throw new DirectoryNotFoundException("samples/ not found above the test folder");
    }
}
