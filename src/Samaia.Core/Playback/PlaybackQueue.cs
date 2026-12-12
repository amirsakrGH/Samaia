namespace Samaia.Core.Playback;

public enum RepeatMode { Off, All, One }

/// <summary>
/// Ordered play queue with shuffle and repeat. Pure logic, not thread-safe: owned by the UI/application layer,
/// which hands the chosen item to the audio engine.
/// </summary>
public sealed class PlaybackQueue<T>
{
    readonly List<T> _items = [];
    List<int> _order = [];      // play order: indices into _items
    int _cursor = -1;            // position within _order
    readonly Random _random;

    public PlaybackQueue(Random? random = null) => _random = random ?? new Random();

    public IReadOnlyList<T> Items => _items;
    public bool Shuffle { get; private set; }
    public RepeatMode Repeat { get; set; }
    public int CurrentIndex => _cursor >= 0 && _cursor < _order.Count ? _order[_cursor] : -1;
    public T? Current => CurrentIndex >= 0 ? _items[CurrentIndex] : default;

    public event EventHandler? Changed;

    public void Add(IEnumerable<T> items)
    {
        foreach (var i in items)
        {
            _items.Add(i);
            int idx = _items.Count - 1;
            // Shuffled: insert new items at random positions after the current one so they still get played.
            int at = Shuffle ? _random.Next(Math.Max(_cursor + 1, 0), _order.Count + 1) : _order.Count;
            _order.Insert(at, idx);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _items.Clear();
        _order.Clear();
        _cursor = -1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Makes the item at <paramref name="index"/> current.</summary>
    public T PlayAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _items.Count);
        _cursor = _order.IndexOf(index);
        Changed?.Invoke(this, EventArgs.Empty);
        return _items[index];
    }

    public void RemoveAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _items.Count);
        int current = CurrentIndex;
        int pos = _order.IndexOf(index);
        _items.RemoveAt(index);
        _order.RemoveAt(pos);
        for (int i = 0; i < _order.Count; i++) if (_order[i] > index) _order[i]--;
        if (index == current) _cursor = Math.Min(pos, _order.Count) - 1; // Next() continues with the following item
        else if (pos < _cursor) _cursor--;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reorders the visible list (drag and drop); the current item stays current.</summary>
    public void Move(int from, int to)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(from, _items.Count);
        to = Math.Clamp(to, 0, _items.Count - 1);
        if (from == to) return;
        int current = CurrentIndex;
        var item = _items[from];
        _items.RemoveAt(from);
        _items.Insert(to, item);
        int Map(int i) => i == from ? to : from < to ? (i > from && i <= to ? i - 1 : i) : (i >= to && i < from ? i + 1 : i);
        for (int i = 0; i < _order.Count; i++) _order[i] = Map(_order[i]);
        if (!Shuffle) { _order = Enumerable.Range(0, _items.Count).ToList(); _cursor = current < 0 ? -1 : Map(current); }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetShuffle(bool on)
    {
        if (on == Shuffle) return;
        Shuffle = on;
        int current = CurrentIndex;
        _order = Enumerable.Range(0, _items.Count).ToList();
        if (on)
        {
            for (int i = _order.Count - 1; i > 0; i--) { int j = _random.Next(i + 1); (_order[i], _order[j]) = (_order[j], _order[i]); }
            if (current >= 0) { _order.Remove(current); _order.Insert(0, current); }
            _cursor = current >= 0 ? 0 : -1;
        }
        else _cursor = current;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Advances. <paramref name="userInitiated"/> = Next button (RepeatMode.One does not trap it).</summary>
    public bool TryNext(bool userInitiated, out T? item)
    {
        item = default;
        if (_order.Count == 0) return false;
        if (Repeat == RepeatMode.One && !userInitiated && _cursor >= 0) { item = Current; return true; }
        if (_cursor + 1 < _order.Count) _cursor++;
        else if (Repeat != RepeatMode.Off || userInitiated && Repeat == RepeatMode.One) _cursor = 0;
        else return false;
        item = Current;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>What an automatic (end-of-track) advance would play, without advancing. Used for gapless pre-roll.</summary>
    public bool TryPeekNext(out T? item)
    {
        item = default;
        if (_order.Count == 0) return false;
        if (Repeat == RepeatMode.One && _cursor >= 0) { item = Current; return true; }
        if (_cursor + 1 < _order.Count) { item = _items[_order[_cursor + 1]]; return true; }
        if (Repeat == RepeatMode.All) { item = _items[_order[0]]; return true; }
        return false;
    }

    public bool TryPrevious(out T? item)
    {
        item = default;
        if (_order.Count == 0) return false;
        if (_cursor > 0) _cursor--;
        else if (Repeat != RepeatMode.Off) _cursor = _order.Count - 1;
        else _cursor = 0;
        item = Current;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
