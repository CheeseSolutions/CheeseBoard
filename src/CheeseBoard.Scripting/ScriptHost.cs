using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CheeseBoard.Core.Documents;
using CheeseBoard.Core.Library;
using CheeseBoard.Simulation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;

namespace CheeseBoard.Scripting;

/// <summary>A script that does not compile, or failed.</summary>
/// <param name="message">What went wrong.</param>
/// <param name="line">The line, from 1; 0 if it is not known.</param>
/// <param name="inner">The exception of the script.</param>
public sealed class ScriptException(string message, int line = 0, Exception? inner = null) : Exception(line > 0 ? $"line {line}: {message}" : message, inner)
{
    public int Line { get; } = line;
}

/// <summary>
/// Compiles and runs scripts. Each distinct text is compiled once. A part's script makes a <see cref="Part"/>
/// (<see cref="MakePart"/>) or drives one in the simulation (<see cref="Install"/>); a macro changes a document
/// (<see cref="RunMacro"/>).
/// </summary>
public static class ScriptHost
{
    private const string FileName = "script.csx";

    /// <summary>How long a script may take to draw its part, or for one step of a simulation.</summary>
    private static readonly TimeSpan PartLimit = TimeSpan.FromSeconds(10), StepLimit = TimeSpan.FromSeconds(2);

    private static readonly ConcurrentDictionary<(Type Globals, string Code), Lazy<ScriptRunner<object>>> Compiled = new();

    /// <summary>Namespaces every script has without <c>using</c> lines; a type's static members come with its name.</summary>
    public static ImmutableArray<string> Imports { get; } =
        ["System", "System.Linq", "System.Collections.Generic", "System.Math", "CheeseBoard.Scripting", "CheeseBoard.Scripting.Side", "CheeseBoard.Core.Library.PinType"];

    /// <summary>Assemblies scripts compile against.</summary>
    public static ImmutableArray<Assembly> Assemblies { get; } =
        [typeof(object).Assembly, typeof(Enumerable).Assembly, typeof(ImmutableArray).Assembly, typeof(Part).Assembly, typeof(CircuitSimulation).Assembly, typeof(ScriptHost).Assembly];

    internal static ScriptOptions Options { get; } = ScriptOptions.Default
        .WithReferences(Assemblies).WithImports(Imports).WithEmitDebugInformation(true).WithFilePath(FileName).WithFileEncoding(Encoding.UTF8);

    /// <summary>What tells one script text from another.</summary>
    public static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code.ReplaceLineEndings("\n"))));

    /// <summary>Draws the part a script describes.</summary>
    /// <exception cref="ScriptException">The script does not compile, fails, or describes no part.</exception>
    public static Part MakePart(string code)
    {
        var script = new PartScript(null);
        Run(code, script, PartLimit, CancellationToken.None);
        return script.Build(code);
    }

    /// <summary>
    /// Lets the simulator run the scripts of programmed parts, each component with variables of its own.
    /// </summary>
    /// <param name="isTrusted">Whether a script text may run. Asked on the simulation's thread.</param>
    public static void Install(Func<string, bool> isTrusted) => PartBehaviours.Provider = (part, component) =>
    {
        if (part.Script is not { } code) return (null, "it has no script");
        if (!isTrusted(code)) return (null, "its script is not trusted to run");
        try
        {
            var script = new PartScript(component.Value);
            Run(code, script, PartLimit, CancellationToken.None);
            return script.OnStep is { } step ? (new Behaviour(part, step), null) : (null, "its script has no Step");
        }
        catch (ScriptException e)
        {
            return (null, e.Message);
        }
    };

    /// <summary>The scripts a project would run when it is simulated, each once.</summary>
    public static ImmutableArray<Part> Programmed(Project project) =>
        [.. project.Schematic.Components.Where(c => project.SpiceOf(c)?.Kind == SpiceKind.Behaviour).Select(project.PartOf).Where(p => p.Script is not null).DistinctBy(p => p.Script)];

    /// <summary>Runs a macro on a project and returns the changed one.</summary>
    /// <param name="code">The script.</param>
    /// <param name="project">The project it starts from.</param>
    /// <param name="selection">What is selected in it.</param>
    /// <param name="print">Takes each line it prints.</param>
    /// <param name="cancel">Stops it.</param>
    /// <exception cref="ScriptException">The script does not compile or fails; the project stays as it was.</exception>
    /// <exception cref="OperationCanceledException">Stopped.</exception>
    public static Project RunMacro(string code, Project project, Core.Editing.Selection? selection = null, Action<string>? print = null, CancellationToken cancel = default)
    {
        var script = new MacroScript(project, selection ?? Core.Editing.Selection.Empty, print ?? (_ => { }), cancel);
        Run(code, script, Timeout.InfiniteTimeSpan, cancel);
        return script.Project;
    }

    /// <summary>The compiler's errors and warnings for a part's script or a macro.</summary>
    public static ImmutableArray<Diagnostic> Check(string code, bool macro) =>
        [.. CSharpScript.Create(code, Options, macro ? typeof(MacroScript) : typeof(PartScript)).Compile().Where(d => d.Severity >= DiagnosticSeverity.Warning)];

    private static void Run(string code, object globals, TimeSpan limit, CancellationToken cancel)
    {
        code = code.ReplaceLineEndings("\n");
        var runner = Compiled.GetOrAdd((globals.GetType(), code), key => new(() => Compile(key.Code, key.Globals))).Value;
        Guarded(() => runner(globals, cancel).GetAwaiter().GetResult(), limit, cancel);
    }

    private static void Guarded(Action action, TimeSpan limit, CancellationToken cancel)
    {
        try
        {
            ScriptGuard.Run(action, limit, cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is not ScriptException and not OutOfMemoryException)
        {
            var line = new StackTrace(e, fNeedFileInfo: true).GetFrames().FirstOrDefault(f => f.GetFileName()?.EndsWith(FileName, StringComparison.Ordinal) == true)?.GetFileLineNumber() ?? 0;
            var message = e is InsufficientExecutionStackException ? "a function calls itself without end" : e.Message;
            throw new ScriptException(message, line, e);
        }
    }

    private static ScriptRunner<object> Compile(string code, Type globals)
    {
        // The user's own text first: its messages have the right places.
        var errors = CSharpScript.Create(code, Options, globals).Compile().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            var more = errors.Count > 1 ? $" (and {errors.Count - 1} more)" : "";
            throw new ScriptException(errors[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture) + more, errors[0].Location.GetLineSpan().StartLinePosition.Line + 1);
        }
        var tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest, kind: SourceCodeKind.Script));
        return CSharpScript.Create(ScriptGuard.Instrument(tree), Options, globals).CreateDelegate();
    }

    private sealed class Behaviour(Part part, Action<Pins> step) : IPartBehaviour
    {
        private readonly Pins _pins = new(part);

        public void Advance(double time, ReadOnlySpan<double> inputs, Span<double> outputs)
        {
            _pins.Begin(time, inputs);
            Guarded(() => step(_pins), StepLimit, CancellationToken.None);
            _pins.Outputs.CopyTo(outputs);
        }
    }
}
