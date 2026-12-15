using System.Collections.Immutable;

namespace CheeseBoard.Scripting;

/// <summary>
/// Which scripts may run: those that come with the app, those written here, and those the user looked at and allowed.
/// Kept as a list of their texts' hashes, so a script changed by someone else is a new one. Safe from any thread.
/// </summary>
public sealed class ScriptTrust
{
    public const string FileName = "trusted-scripts.txt";

    private readonly Lock _writing = new();
    private readonly string? _path;
    private volatile ImmutableHashSet<string> _trusted;

    /// <param name="path">The file it is kept in; null to keep it in memory.</param>
    public ScriptTrust(string? path = null)
    {
        _path = path;
        _trusted = [.. ScriptExample.All.Select(e => ScriptHost.Hash(e.Code))];
        _trusted = _trusted.Union(Kept());
    }

    /// <summary>Whether a script may run.</summary>
    public bool IsTrusted(string code) => _trusted.Contains(ScriptHost.Hash(code));

    /// <summary>Lets a script run from now on.</summary>
    /// <exception cref="IOException">It holds for this session, but could not be kept.</exception>
    public void Trust(string code)
    {
        var hash = ScriptHost.Hash(code);
        lock (_writing)
        {
            if (_trusted.Contains(hash)) return;
            _trusted = _trusted.Add(hash);
            if (_path is null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            // Added at the end: another window's entries stay.
            File.AppendAllText(_path, hash + "\n");
        }
    }

    private string[] Kept()
    {
        try
        {
            return _path is not null && File.Exists(_path) ? [.. File.ReadAllLines(_path).Select(l => l.Trim()).Where(l => l.Length == 64)] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not readable: the scripts are asked about again.
            return [];
        }
    }
}
