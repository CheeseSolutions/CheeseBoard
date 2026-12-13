using CheeseBoard.Core.Documents;

namespace CheeseBoard.Core.Editing;

/// <summary>
/// The undo and redo stacks of a document: snapshots, which share structure, so they are cheap to keep.
/// </summary>
public sealed class History
{
    private readonly List<(Project Before, Edit Edit)> _undo = [];
    private readonly List<(Project After, Edit Edit)> _redo = [];
    private int _savedAt;
    private bool _savedLost;

    public History(Project initial) => Current = initial;

    /// <summary>The current snapshot.</summary>
    public Project Current { get; private set; }

    /// <summary>True if there is something to undo.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>True if there is something to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The edit an undo would revert, or null.</summary>
    public Edit? NextUndo => _undo.Count > 0 ? _undo[^1].Edit : null;

    /// <summary>The edit a redo would repeat, or null.</summary>
    public Edit? NextRedo => _redo.Count > 0 ? _redo[^1].Edit : null;

    /// <summary>True if the current snapshot differs from the one last marked saved.</summary>
    public bool IsDirty => _savedLost || _savedAt != _undo.Count;

    /// <summary>Raised after every change of <see cref="Current"/>.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Applies an edit. An edit that changes nothing is dropped. An edit with the same <see cref="Edit.MergeKey"/> as the
    /// previous one replaces it in the undo stack (the undo goes back to before the first).
    /// </summary>
    /// <returns>True if the project changed.</returns>
    public bool Do(Edit edit)
    {
        var next = edit.Apply(Current);
        if (ReferenceEquals(next, Current) || next == Current) return false;
        var merge = edit.MergeKey is not null && _redo.Count == 0 && _undo.Count > 0 && _undo[^1].Edit.MergeKey == edit.MergeKey
            && _savedAt != _undo.Count;
        if (merge)
        {
            _undo[^1] = (_undo[^1].Before, edit);
        }
        else
        {
            if (_savedAt > _undo.Count) _savedLost = true;
            _undo.Add((Current, edit));
        }
        _redo.Clear();
        Current = next;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Ends a merge run: the next edit starts a new undo step even if its key matches.</summary>
    public void Seal()
    {
        if (_undo.Count > 0 && _undo[^1].Edit.MergeKey is not null) _undo[^1] = (_undo[^1].Before, _undo[^1].Edit with { MergeKey = null });
    }

    /// <summary>Reverts the last edit, if any.</summary>
    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var (before, edit) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add((Current, edit));
        Current = before;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Repeats the last undone edit, if any.</summary>
    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var (after, edit) = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add((Current, edit with { MergeKey = null }));
        Current = after;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Marks the document as not saved anywhere (a recovered autosave): <see cref="IsDirty"/> stays true until the next save.</summary>
    public void MarkUnsaved() => _savedLost = true;

    /// <summary>Marks the current snapshot as saved (<see cref="IsDirty"/> becomes false).</summary>
    public void MarkSaved()
    {
        _savedAt = _undo.Count;
        _savedLost = false;
    }
}
