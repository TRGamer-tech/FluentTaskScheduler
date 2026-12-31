using System.Collections.ObjectModel;

namespace FluentTaskScheduler.ViewModels;

internal static class CollectionSync
{
    /// <summary>
    /// Makes <paramref name="shown"/> equal to <paramref name="wanted"/> by taking out and putting in
    /// as few entries as possible. The others stay where they are, so the list control showing the
    /// collection keeps its scroll position, and focus and selection as far as they are on those.
    /// </summary>
    /// <remarks>
    /// An entry that changes place is taken out and put in again. It could be moved, but WinUI takes
    /// that for a new list, in which nothing is selected any more that is not where it was.
    /// Entries are compared with Equals: records by value, other classes by reference. An entry
    /// that equals one that is shown already stays the instance that is shown. Of several equal
    /// entries, the first shown stands for the first wanted, and so on.
    /// </remarks>
    public static void SyncWith<T>(this ObservableCollection<T> shown, IReadOnlyList<T> wanted) where T : notnull
    {
        int[] places = PlacesOf(shown, wanted);
        bool[] stays = LongestInOrder(places);

        T[] entries = [.. wanted];
        var isThere = new bool[entries.Length];
        for (int i = shown.Count - 1; i >= 0; i--)
        {
            if (places[i] >= 0) entries[places[i]] = shown[i];
            if (stays[i]) isThere[places[i]] = true;
            else shown.RemoveAt(i);
        }
        for (int i = 0; i < entries.Length; i++)
            if (!isThere[i]) shown.Insert(i, entries[i]);
    }

    /// <summary>
    /// The same for a list whose rows can be selected and change place. Such a row stays selected and
    /// keeps the keyboard, and the list does not scroll after it.
    /// </summary>
    /// <param name="control">The list control. Null while there is none, and then there is nothing to look after.</param>
    public static void SyncWith<T>(this ObservableCollection<T> shown, IReadOnlyList<T> wanted, IListControl? control) where T : class
    {
        if (shown.SequenceEqual(wanted)) return;
        if (control is null)
        {
            shown.SyncWith(wanted);
            return;
        }

        int[] places = PlacesOf(shown, wanted);
        bool[] stays = LongestInOrder(places);

        // A row that is taken out loses the keyboard, and one that is moved does not. So the row with the keyboard
        // is the one that is moved, at the very end. Until then it stays behind the row it follows now.
        T? keyboard = control.FocusedItem as T;
        int focused = keyboard is null ? -1 : shown.IndexOf(keyboard);
        int from = -1, to = -1;
        if (focused >= 0 && places[focused] >= 0 && !stays[focused])
        {
            to = places[focused];
            int above = Array.LastIndexOf(stays, true, focused);
            from = above < 0 ? 0 : places[above] < to ? places[above] + 1 : places[above];
        }

        // What is taken out is no longer selected, nor is anything the move goes past.
        var selected = new HashSet<object>(control.SelectedItems);
        var lost = new List<T>();
        T? spare = null;
        bool keepsSome = false;
        for (int i = 0; i < places.Length; i++)
        {
            if (places[i] < 0) continue;
            bool isLeftAlone = stays[i] && (places[i] < Math.Min(from, to) || places[i] > Math.Max(from, to));
            if (!selected.Contains(shown[i])) spare ??= isLeftAlone ? shown[i] : null;
            else if (isLeftAlone) keepsSome = true;
            else lost.Add(shown[i]);
        }

        // A row that is selected while no other is gets the keyboard, and the control scrolls to it. So one is
        // selected all the while. If none of these is left alone, another one that is stands in, or else the
        // one with the keyboard.
        T? standIn = lost.Count > 0 && !keepsSome ? spare ?? keyboard : null;
        if (standIn is not null) SelectOnce(standIn);

        // It scrolls all the same to the one with the keyboard, and after the first row on screen when that is moved.
        T? top = null;
        if (to >= 0 && control.FirstVisibleItem is T onTop && shown.IndexOf(onTop) is >= 0 and var first && (first == focused || standIn == keyboard))
        {
            int next = Array.IndexOf(stays, true, first);
            if (next >= 0) top = shown[next];
        }

        if (to >= 0)
        {
            List<T> others = [.. wanted];
            others.RemoveAt(to);
            others.Insert(from, shown[focused]);
            shown.SyncWith(others);
            shown.Move(from, to);
        }
        else
        {
            shown.SyncWith(wanted);
        }

        if (standIn is not null) SelectOnce(standIn);
        foreach (T row in lost) SelectOnce(row);
        if (standIn is not null && !selected.Contains(standIn)) control.SelectedItems.Remove(standIn);
        if (top is not null) control.ScrollToTop(top);

        void SelectOnce(T row)
        {
            if (!control.SelectedItems.Contains(row)) control.SelectedItems.Add(row);
        }
    }

    /// <summary>For each entry of <paramref name="shown"/> its place in <paramref name="wanted"/>, or -1 when it is not wanted.</summary>
    private static int[] PlacesOf<T>(IReadOnlyList<T> shown, IReadOnlyList<T> wanted) where T : notnull
    {
        // The first place of each entry, and from there on where an equal one comes next.
        var first = new Dictionary<T, int>(wanted.Count);
        var next = new int[wanted.Count];
        for (int i = wanted.Count - 1; i >= 0; i--)
        {
            next[i] = first.GetValueOrDefault(wanted[i], -1);
            first[wanted[i]] = i;
        }

        var places = new int[shown.Count];
        for (int i = 0; i < places.Length; i++)
        {
            places[i] = first.GetValueOrDefault(shown[i], -1);
            if (places[i] >= 0) first[shown[i]] = next[places[i]];
        }
        return places;
    }

    /// <summary>
    /// The largest set of entries that are in the wanted order already: a longest increasing
    /// subsequence of their places, found the way the card game patience does it.
    /// </summary>
    private static bool[] LongestInOrder(int[] places)
    {
        // For each length the row of entries that ends lowest: its last entry, and for each entry the one before it.
        var ends = new List<int>();
        var before = new int[places.Length];
        for (int i = 0; i < places.Length; i++)
        {
            if (places[i] < 0) continue;
            int low = 0, high = ends.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (places[ends[middle]] < places[i]) low = middle + 1;
                else high = middle;
            }
            before[i] = low > 0 ? ends[low - 1] : -1;
            if (low == ends.Count) ends.Add(i);
            else ends[low] = i;
        }

        var stays = new bool[places.Length];
        for (int i = ends.Count > 0 ? ends[^1] : -1; i >= 0; i = before[i]) stays[i] = true;
        return stays;
    }
}
