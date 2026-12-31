using System.Collections.ObjectModel;
using FluentTaskScheduler.Scheduling;
using FluentTaskScheduler.Tests.Support;
using FluentTaskScheduler.ViewModels;

namespace FluentTaskScheduler.Tests.ViewModels;

public sealed class CollectionSyncTests
{
    private sealed record Line(string Name, int Runs);

    /// <summary>Each change the collection reports, e.g. "Move d".</summary>
    private static List<string> Changes<T>(ObservableCollection<T> shown)
    {
        var changes = new List<string>();
        shown.CollectionChanged += (_, e) => changes.Add($"{e.Action} {(e.NewItems ?? e.OldItems)![0]}");
        return changes;
    }

    [Fact]
    public void OnlyWhatDiffers_IsRemovedOrInserted()
    {
        var shown = new ObservableCollection<string>(["a", "b", "c", "d"]);
        List<string> changes = Changes(shown);

        shown.SyncWith(["d", "b", "e"]);

        Assert.Equal(["d", "b", "e"], shown);
        Assert.Equal(["Remove c", "Remove b", "Remove a", "Add b", "Add e"], changes);
    }

    /// <summary>To the list control a move is a new list, in which it lets go of what is selected.</summary>
    [Fact]
    public void OneEntryThatChangesPlace_IsTheOnlyOneTouched_AndIsNotMoved()
    {
        var shown = new ObservableCollection<string>(["a", "b", "c", "d", "e"]);
        List<string> changes = Changes(shown);

        shown.SyncWith(["b", "c", "d", "a", "e"]);
        shown.SyncWith(["e", "b", "c", "d", "a"]);

        Assert.Equal(["e", "b", "c", "d", "a"], shown);
        Assert.Equal(["Remove a", "Add a", "Remove e", "Add e"], changes);
    }

    [Fact]
    public void AnEntryThatReadsTheSame_StaysTheInstanceThatIsShown_AndOneThatChangedIsReplaced()
    {
        var first = new Line("a", 1);
        var shown = new ObservableCollection<Line>([first, new Line("b", 2)]);
        List<string> changes = Changes(shown);

        shown.SyncWith([new Line("a", 1), new Line("b", 3)]);

        Assert.Same(first, shown[0]);
        Assert.Equal(new Line("b", 3), shown[1]);
        Assert.Equal(["Remove Line { Name = b, Runs = 2 }", "Add Line { Name = b, Runs = 3 }"], changes);

        shown.SyncWith([new Line("b", 3), new Line("c", 4), new Line("a", 1)]);

        Assert.Same(first, shown[2]);
    }

    [Fact]
    public void EqualEntries_AreMatchedInOrder_AndOnesWantedFewerTimesThanShownAreRemoved()
    {
        var shown = new ObservableCollection<string>(["x", "x", "y", "x"]);
        List<string> changes = Changes(shown);

        shown.SyncWith(["y", "x", "x"]);

        Assert.Equal(["y", "x", "x"], shown);
        Assert.Equal(["Remove x", "Remove y", "Add y"], changes);
    }

    [Fact]
    public void RowsThatAreSelected_StaySelected_WhenAnotherOneGoesPastThem()
    {
        ObservableCollection<string> shown = Rows(20);
        FakeListControl control = ShownFrom(shown, first: "08", keyboard: "10", selected: ["09", "10", "12"]);

        shown.SyncWith(With(shown, "15", at: 2), control);

        AssertIsAsItWas(control, first: "08", keyboard: "10", selected: ["09", "10", "12"]);
        Assert.Equal(0, control.NewLists);
    }

    /// <summary>Only the row with the keyboard is moved, for it would lose the keyboard otherwise.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(11)]
    [InlineData(19)]
    public void ARowThatChangesPlaceItself_StaysSelected_AndKeepsTheKeyboard_AndTheListDoesNotScrollAfterIt(int to)
    {
        ObservableCollection<string> shown = Rows(20);
        FakeListControl control = ShownFrom(shown, first: "08", keyboard: "10", selected: ["10"]);
        List<string> wanted = With(shown, "10", at: to);

        shown.SyncWith(wanted, control);

        Assert.Equal(wanted, shown);
        AssertIsAsItWas(control, first: "08", keyboard: "10", selected: ["10"]);
    }

    /// <summary>A list control keeps its first row on screen where it is, and so would scroll along with this one.</summary>
    [Theory]
    [InlineData("08", 0, "09")]
    [InlineData("08", 19, "09")]
    [InlineData("00", 19, "01")]
    public void TheFirstRowOnScreen_CanChangePlaceToo(string row, int to, string firstAfterwards)
    {
        ObservableCollection<string> shown = Rows(20);
        FakeListControl control = ShownFrom(shown, first: row, keyboard: row, selected: [row]);

        shown.SyncWith(With(shown, row, at: to), control);

        AssertIsAsItWas(control, firstAfterwards, keyboard: row, selected: [row]);
    }

    /// <summary>Then there is no other row to be selected in the meantime.</summary>
    [Theory]
    [InlineData("00", 19)]
    [InlineData("19", 0)]
    [InlineData("10", 0)]
    public void WithAllRowsSelected_AllStaySelected(string row, int to)
    {
        ObservableCollection<string> shown = Rows(20);
        string[] all = [.. shown];
        FakeListControl control = ShownFrom(shown, first: "08", keyboard: row, selected: all);

        shown.SyncWith(With(shown, row, at: to), control);

        AssertIsAsItWas(control, first: "08", keyboard: row, selected: all);
    }

    /// <summary>Rows come, go and change place, a few at a time, whatever is selected and wherever the keyboard is.</summary>
    [Fact]
    public void WhateverChanges_TheUserFindsTheListTheWayItWas()
    {
        for (int seed = 0; seed < 3000; seed++)
        {
            var random = new Random(seed);
            ObservableCollection<string> shown = Rows(random.Next(1, 40));
            string[] selected = [.. shown.Where(_ => random.Next(4) < seed % 5)];
            string? keyboard = random.Next(4) == 0 ? null : shown[random.Next(shown.Count)];
            FakeListControl control = ShownFrom(shown, first: shown[random.Next(shown.Count)], keyboard, selected);
            object[] onScreen = [.. control.RowsOnScreen];

            List<string> wanted = [.. shown];
            for (int change = random.Next(1, 4); change > 0; change--)
            {
                int at = random.Next(wanted.Count);
                switch (random.Next(4))
                {
                    case 0: wanted.Insert(at, $"new {change}"); break;
                    case 1 when wanted.Count > 1: wanted.RemoveAt(at); break;
                    default: wanted = With(wanted, wanted[at], random.Next(wanted.Count)); break;
                }
            }
            shown.SyncWith(wanted, control);

            string round = $"seed {seed}";
            Assert.True(wanted.SequenceEqual(shown), round);
            Assert.True(selected.Intersect(wanted).ToHashSet().SetEquals(control.SelectedItems.Cast<string>()), round);
            Assert.True(keyboard is null || !wanted.Contains(keyboard) || keyboard.Equals(control.FocusedItem), round);
            Assert.True(control.RowsOnScreen.Intersect(onScreen).Any() || !onScreen.Intersect(wanted).Any(), round);
        }
    }

    /// <summary>Another order puts nearly every row elsewhere.</summary>
    [Fact]
    public void AnotherOrder_LeavesSelectionAndKeyboardWithTheirRows()
    {
        for (int seed = 0; seed < 500; seed++)
        {
            var random = new Random(seed);
            ObservableCollection<string> shown = Rows(random.Next(1, 40));
            string[] selected = [.. shown.Where(_ => random.Next(4) < seed % 5)];
            string keyboard = shown[random.Next(shown.Count)];
            FakeListControl control = ShownFrom(shown, first: shown[random.Next(shown.Count)], keyboard, selected);
            string[] wanted = [.. shown];
            random.Shuffle(wanted);

            shown.SyncWith(wanted, control);

            string round = $"seed {seed}";
            Assert.True(wanted.SequenceEqual(shown), round);
            Assert.True(selected.ToHashSet().SetEquals(control.SelectedItems.Cast<string>()), round);
            Assert.True(keyboard.Equals(control.FocusedItem), round);
            Assert.True(control.NewLists <= 1, round);
        }
    }

    private static ObservableCollection<string> Rows(int count) => new(Enumerable.Range(0, count).Select(row => $"{row:00}"));

    /// <summary>The same rows with one of them elsewhere.</summary>
    private static List<string> With(IEnumerable<string> rows, string row, int at)
    {
        List<string> others = [.. rows.Where(other => other != row)];
        others.Insert(at, row);
        return others;
    }

    private static FakeListControl ShownFrom(ObservableCollection<string> shown, string first, string? keyboard, string[] selected)
    {
        var control = new FakeListControl(shown);
        foreach (string row in selected) control.SelectedItems.Add(row);
        control.FocusedItem = keyboard;
        control.ScrollToTop(first);
        return control;
    }

    private static void AssertIsAsItWas(FakeListControl control, string first, string keyboard, string[] selected)
    {
        Assert.Equal(selected, control.SelectedItems.Cast<string>().Order());
        Assert.Equal(keyboard, control.FocusedItem);
        Assert.Equal(first, control.FirstVisibleItem);
    }

    [Fact]
    public void ObjectsWithoutValueEquality_AreMatchedByReference()
    {
        TaskRow kept = new(@"\Kept"), shownBefore = new(@"\Backup");
        var shown = new ObservableCollection<TaskRow>([shownBefore, kept]);
        TaskRow readAnew = new(@"\Backup");

        shown.SyncWith([kept, readAnew]);

        Assert.Equal([kept, readAnew], shown);
    }
}
