namespace CheeseBoard.Scripting;

/// <summary>A script that comes with the app, to run or to start from.</summary>
public sealed record ScriptExample(string Name, bool IsMacro, string Code)
{
    public static IReadOnlyList<ScriptExample> All { get; } = Load();

    private static List<ScriptExample> Load()
    {
        var assembly = typeof(ScriptExample).Assembly;
        var examples = new List<ScriptExample>();
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Examples/", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            // Built on Windows, the folder in it ends in a backslash.
            var path = resource.Replace('\\', '/').Split('/');
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            examples.Add(new(path[^1], path[^2] == "Macros", reader.ReadToEnd().ReplaceLineEndings("\n")));
        }
        return examples;
    }
}
