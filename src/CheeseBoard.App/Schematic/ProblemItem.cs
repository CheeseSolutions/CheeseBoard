using CheeseBoard.Core.Checks;

namespace CheeseBoard.App.Schematic;

/// <summary>A row of the Problems panel.</summary>
public sealed record ProblemItem(Diagnostic Diagnostic)
{
    public string Message => Diagnostic.Message;

    public string Code => Diagnostic.Code;

    public bool IsError => Diagnostic.Severity == Severity.Error;

    public bool IsWarning => Diagnostic.Severity == Severity.Warning;

    public string Tip => $"{Diagnostic.Severity} {Code}" + (Diagnostic.At is null ? "" : ": click to show it");
}
