using CheeseBoard.Core.Documents;

namespace CheeseBoard.Core.Editing;

/// <summary>
/// A change to a project: a pure function from one snapshot to the next, with a name for the undo menu.
/// </summary>
/// <param name="Description">What the edit does, for "Undo …" (like "Move R1").</param>
/// <param name="Apply">Makes the new snapshot. It must not change its argument (snapshots are immutable anyway).</param>
/// <param name="MergeKey">Successive edits with the same non-null key collapse into one undo step (a drag).</param>
public sealed record Edit(string Description, Func<Project, Project> Apply, string? MergeKey = null);
