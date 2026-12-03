namespace PrintFlow.Services;

/// <summary>Immutable snapshot of the configurator state (spec section 6, pattern 13: Memento).</summary>
public sealed record ItemConfigurationMemento(Guid VariantId, int Quantity, int FoldCount, IReadOnlySet<Guid> ServiceIds);

/// <summary>Originator: the mutable configurator state edited on the catalog page.</summary>
public sealed class ItemConfigurationEditor
{
    public Guid VariantId { get; set; }
    public int Quantity { get; set; } = 1;
    public int FoldCount { get; set; } = 1;
    public HashSet<Guid> ServiceIds { get; } = [];

    public ItemConfigurationMemento CreateMemento() =>
        new(VariantId, Quantity, FoldCount, ServiceIds.ToHashSet());

    public void Restore(ItemConfigurationMemento memento)
    {
        VariantId = memento.VariantId;
        Quantity = memento.Quantity;
        FoldCount = memento.FoldCount;
        ServiceIds.Clear();
        ServiceIds.UnionWith(memento.ServiceIds);
    }
}

/// <summary>Caretaker: keeps session-only snapshots (never persisted) so edits can be undone.</summary>
public sealed class ConfigurationHistory
{
    private readonly Stack<ItemConfigurationMemento> _undo = new();
    private ItemConfigurationMemento? _current;

    public bool CanUndo => _undo.Count > 0;

    /// <summary>Records the editor's current state as the new baseline; the previous baseline becomes undoable.</summary>
    public void Commit(ItemConfigurationEditor editor)
    {
        var snapshot = editor.CreateMemento();
        if (_current is not null && !SameState(_current, snapshot))
        {
            _undo.Push(_current);
        }

        _current = snapshot;
    }

    /// <summary>Starts a new editing session from the editor's state without keeping earlier snapshots.</summary>
    public void Reset(ItemConfigurationEditor editor)
    {
        _undo.Clear();
        _current = editor.CreateMemento();
    }

    public bool Undo(ItemConfigurationEditor editor)
    {
        if (_undo.Count == 0)
        {
            return false;
        }

        _current = _undo.Pop();
        editor.Restore(_current);
        return true;
    }

    private static bool SameState(ItemConfigurationMemento a, ItemConfigurationMemento b) =>
        a.VariantId == b.VariantId && a.Quantity == b.Quantity && a.FoldCount == b.FoldCount && a.ServiceIds.SetEquals(b.ServiceIds);
}
