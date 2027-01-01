namespace Falcam.Core.Editing;

/// <summary>One thing the user did, and how to take it back and do it again.</summary>
internal sealed record Step(string Sentence, Action Undo, Action Redo)
{
    /// <summary>Whether taking it back is the end of it, with nothing to do again.</summary>
    internal bool Once { get; init; }
}

/// <summary>What the user did, in order.</summary>
internal sealed class UndoStack
{
    private readonly Stack<Step> _done = new();
    private readonly Stack<Step> _undone = new();

    internal bool CanUndo => _done.Count > 0;
    internal bool CanRedo => _undone.Count > 0;

    internal void Add(Step step)
    {
        _done.Push(step);
        _undone.Clear();
    }

    internal Step? Undo()
    {
        if (!_done.TryPop(out Step? step)) return null;
        step.Undo();
        if (!step.Once) _undone.Push(step);
        return step;
    }

    internal Step? Redo()
    {
        if (!_undone.TryPop(out Step? step)) return null;
        step.Redo();
        _done.Push(step);
        return step;
    }
}
