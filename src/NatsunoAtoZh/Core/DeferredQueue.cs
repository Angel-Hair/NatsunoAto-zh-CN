using System;
using System.Collections.Generic;

namespace NatsunoAtoZh;

/// <summary>
/// Small keyed FIFO used to defer expensive/unsafe text updates until the
/// next frame. Duplicate keys are ignored.
/// </summary>
internal sealed class DeferredQueue<T> where T : class
{
    private readonly Func<T, int> _keySelector;
    private readonly List<T> _items = new List<T>();
    private readonly HashSet<int> _keys = new HashSet<int>();

    public DeferredQueue(Func<T, int> keySelector)
    {
        _keySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
    }

    public int Count => _items.Count;

    public bool Enqueue(T value)
    {
        if (value == null)
        {
            return false;
        }

        int key;
        try
        {
            key = _keySelector(value);
        }
        catch
        {
            return false;
        }

        if (!_keys.Add(key))
        {
            return false;
        }

        _items.Add(value);
        return true;
    }

    public T[] Drain()
    {
        if (_items.Count == 0)
        {
            return Array.Empty<T>();
        }

        var items = _items.ToArray();
        _items.Clear();
        _keys.Clear();
        return items;
    }
}
