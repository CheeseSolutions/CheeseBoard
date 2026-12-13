namespace CheeseBoard.Core.Persistence;

/// <summary>A project file that cannot be read: damaged, not a CheeseBoard project, or from a newer version.</summary>
public sealed class ProjectFileException(string message, Exception? inner = null) : Exception(message, inner);
