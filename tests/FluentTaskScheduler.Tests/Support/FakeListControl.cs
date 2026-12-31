using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FluentTaskScheduler.ViewModels;

namespace FluentTaskScheduler.Tests.Support;

/// <summary>
/// The list control of WinUI without a window, as far as it goes by what happens to its rows (see Selector_Partial.cpp
/// and ModernCollectionBasePanel*.cpp in the source of the Windows App SDK 2.7). A row that is put in or taken out leaves the
/// others as they are. One that is moved arrives as a new list: of what was selected only that stays so which is where it was,
/// the keyboard stays with its row, and the first row on screen stays the first, wherever it is now. A row that is selected
/// while no other is gets the keyboard and is scrolled to, if the list has the keyboard.
/// </summary>
public sealed class FakeListControl : IListControl
{
    private readonly IList _rows;
    private readonly int _onScreen;
    private readonly List<(int Index, object Row)> _selected = [];

    // The rows before the change that is being told of.
    private object[] _before;
    private int _focused = -1;
    private int _first;

    /// <param name="rows">An observable collection.</param>
    public FakeListControl(IList rows, int onScreen = 5)
    {
        _rows = rows;
        _onScreen = onScreen;
        _before = [.. rows.Cast<object>()];
        ((INotifyCollectionChanged)rows).CollectionChanged += OnRowsChanged;
    }

    public event Action<IList<object>>? SelectionChanged;

    /// <summary>How often the control was given a whole new list.</summary>
    public int NewLists { get; private set; }

    public IList<object> SelectedItems => new Selection(this, [.. _selected.Select(entry => entry.Row)]);

    public object? FocusedItem
    {
        get => _focused < 0 ? null : _rows[_focused];
        set => _focused = value is null ? -1 : _rows.IndexOf(value);
    }

    public object? FirstVisibleItem => _first < _rows.Count ? _rows[_first] : null;

    public IEnumerable<object> RowsOnScreen => _rows.Cast<object>().Skip(_first).Take(_onScreen);

    public void ScrollToTop(object row) => ScrollTo(_rows.IndexOf(row));

    private void ScrollTo(int first) => _first = Math.Clamp(first, 0, Math.Max(0, _rows.Count - _onScreen));

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        int before = _selected.Count;
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                int added = e.NewStartingIndex;
                Renumber(index => index >= added ? index + 1 : index);
                if (_focused >= added) _focused++;
                // At the very top it stays there.
                if (_first > 0 && _first >= added) _first++;
                break;

            case NotifyCollectionChangedAction.Remove:
                int removed = e.OldStartingIndex;
                _selected.RemoveAll(entry => entry.Index == removed);
                Renumber(index => index > removed ? index - 1 : index);
                if (_focused == removed) _focused = Math.Min(removed, _rows.Count - 1);
                else if (_focused > removed) _focused--;
                if (_first > removed) _first--;
                ScrollTo(_first);
                break;

            default:
                NewLists++;
                _selected.RemoveAll(entry => entry.Index >= _rows.Count || !entry.Row.Equals(_rows[entry.Index]));
                if (_focused >= 0) _focused = _rows.IndexOf(_before[_focused]);
                if (_first < _before.Length) ScrollTo(_rows.IndexOf(_before[_first]));
                break;
        }
        _before = [.. _rows.Cast<object>()];
        if (_selected.Count != before) TellSelection();
    }

    private void Renumber(Func<int, int> change)
    {
        for (int i = 0; i < _selected.Count; i++) _selected[i] = (change(_selected[i].Index), _selected[i].Row);
    }

    private void Select(object row)
    {
        int index = _rows.IndexOf(row);
        _selected.Add((index, row));
        if (_selected.Count == 1 && _focused >= 0)
        {
            _focused = index;
            if (index < _first) ScrollTo(index);
            else if (index >= _first + _onScreen) ScrollTo(index - _onScreen + 1);
        }
        TellSelection();
    }

    private void Unselect(object row)
    {
        _selected.RemoveAll(entry => entry.Row == row);
        TellSelection();
    }

    private void TellSelection() => SelectionChanged?.Invoke(SelectedItems);

    private sealed class Selection(FakeListControl control, IList<object> rows) : Collection<object>(rows)
    {
        protected override void InsertItem(int index, object row)
        {
            base.InsertItem(index, row);
            control.Select(row);
        }

        protected override void RemoveItem(int index)
        {
            object row = this[index];
            base.RemoveItem(index);
            control.Unselect(row);
        }
    }
}
