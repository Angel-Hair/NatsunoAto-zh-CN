using System;
using System.Collections.Generic;

namespace NatsunoAtoZh;

/// <summary>
/// Tracks final outputs generated at runtime (template/composition results).
/// Only exact values are remembered; prefixes and source keys are never
/// derived from these entries.
/// </summary>
internal sealed class RuntimeOutputRegistry
{
    private readonly int _capacity;
    private readonly Dictionary<string, LinkedListNode<string>> _nodes =
        new Dictionary<string, LinkedListNode<string>>(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new LinkedList<string>();
    private readonly object _gate = new object();

    public RuntimeOutputRegistry(int capacity = 4096)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _nodes.Count;
            }
        }
    }

    public bool Contains(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        lock (_gate)
        {
            return _nodes.ContainsKey(value);
        }
    }

    public bool Add(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        lock (_gate)
        {
            if (_nodes.TryGetValue(value, out var existing))
            {
                _order.Remove(existing);
                _order.AddFirst(existing);
                return false;
            }

            var node = _order.AddFirst(value);
            _nodes[value] = node;
            while (_nodes.Count > _capacity)
            {
                var last = _order.Last;
                if (last == null)
                {
                    break;
                }

                _order.RemoveLast();
                _nodes.Remove(last.Value);
            }

            return true;
        }
    }
}
