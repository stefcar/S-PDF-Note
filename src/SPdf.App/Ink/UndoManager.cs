using System.Windows.Ink;
using System.Windows.Input;

namespace SPdf.App.Ink;

public interface IUndoAction
{
    void Undo();
    void Redo();
}

/// <summary>Annulla/ripeti illimitato per la sessione.</summary>
public sealed class UndoManager
{
    private readonly Stack<IUndoAction> _undo = new();
    private readonly Stack<IUndoAction> _redo = new();

    /// <summary>True mentre si applica un annulla/ripeti: le modifiche non vanno registrate.</summary>
    public bool IsApplying { get; private set; }

    /// <summary>True durante una sospensione esplicita della registrazione.</summary>
    public bool IsSuspended => _suspend > 0;
    private int _suspend;

    public IDisposable Suspend()
    {
        _suspend++;
        return new Resume(this);
    }

    private sealed class Resume : IDisposable
    {
        private UndoManager? _owner;
        public Resume(UndoManager owner) => _owner = owner;
        public void Dispose()
        {
            if (_owner != null) _owner._suspend--;
            _owner = null;
        }
    }

    /// <summary>Sostituisce un tratto nell'ultima azione registrata (tratto convertito dopo la raccolta).</summary>
    public void ReplaceStrokeInLast(Stroke oldStroke, Stroke newStroke)
    {
        if (_undo.Count > 0 && _undo.Peek() is StrokesChangedAction a)
            a.ReplaceAdded(oldStroke, newStroke);
    }

    /// <summary>Toglie l'ultima azione registrata se riguarda l'aggiunta di questo tratto (tratto scartato).</summary>
    public void DiscardStrokeInLast(Stroke stroke)
    {
        if (_undo.Count > 0 && _undo.Peek() is StrokesChangedAction a && a.OnlyAdds(stroke))
        {
            _undo.Pop();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public event EventHandler? Changed;

    public void Push(IUndoAction action)
    {
        if (IsApplying || IsSuspended) return;
        _undo.Push(action);
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var a = _undo.Pop();
        Apply(a.Undo);
        _redo.Push(a);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var a = _redo.Pop();
        Apply(a.Redo);
        _undo.Push(a);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Apply(Action action)
    {
        IsApplying = true;
        try { action(); }
        finally { IsApplying = false; }
    }
}

/// <summary>Tratti aggiunti e/o rimossi (disegno, gomma, eliminazione).</summary>
public sealed class StrokesChangedAction : IUndoAction
{
    private readonly StrokeCollection _target;
    private readonly StrokeCollection _added;
    private readonly StrokeCollection _removed;

    public StrokesChangedAction(StrokeCollection target, StrokeCollection added, StrokeCollection removed)
    {
        _target = target;
        _added = new StrokeCollection(added);
        _removed = new StrokeCollection(removed);
    }

    public bool OnlyAdds(Stroke stroke) => _removed.Count == 0 && _added.Count == 1 && ReferenceEquals(_added[0], stroke);

    public void ReplaceAdded(Stroke oldStroke, Stroke newStroke)
    {
        var i = _added.IndexOf(oldStroke);
        if (i >= 0) _added[i] = newStroke;
    }

    public void Undo()
    {
        foreach (var s in _added) if (_target.Contains(s)) _target.Remove(s);
        foreach (var s in _removed) if (!_target.Contains(s)) _target.Add(s);
    }

    public void Redo()
    {
        foreach (var s in _removed) if (_target.Contains(s)) _target.Remove(s);
        foreach (var s in _added) if (!_target.Contains(s)) _target.Add(s);
    }
}

/// <summary>Tratti spostati o ridimensionati con il lazo.</summary>
public sealed class PointsChangedAction : IUndoAction
{
    private readonly List<(Stroke Stroke, StylusPointCollection Before, StylusPointCollection After)> _items;

    public PointsChangedAction(List<(Stroke, StylusPointCollection, StylusPointCollection)> items) => _items = items;

    public void Undo()
    {
        foreach (var (s, before, _) in _items) s.StylusPoints = before.Clone();
    }

    public void Redo()
    {
        foreach (var (s, _, after) in _items) s.StylusPoints = after.Clone();
    }
}

/// <summary>Colore o spessore cambiato sui tratti selezionati.</summary>
public sealed class AttributesChangedAction : IUndoAction
{
    private readonly List<(Stroke Stroke, DrawingAttributes Before, DrawingAttributes After)> _items;

    public AttributesChangedAction(List<(Stroke, DrawingAttributes, DrawingAttributes)> items) => _items = items;

    public void Undo()
    {
        foreach (var (s, before, _) in _items) s.DrawingAttributes = before.Clone();
    }

    public void Redo()
    {
        foreach (var (s, _, after) in _items) s.DrawingAttributes = after.Clone();
    }
}

/// <summary>Azione generica con funzioni di annulla e ripeti (es. operazioni sulle pagine).</summary>
public sealed class DelegateAction : IUndoAction
{
    private readonly Action _undo;
    private readonly Action _redo;

    public DelegateAction(Action undo, Action redo)
    {
        _undo = undo;
        _redo = redo;
    }

    public void Undo() => _undo();
    public void Redo() => _redo();
}
