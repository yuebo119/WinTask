using System;
using System.Collections.Generic;

namespace WinTask.Windows;

/// <summary>
/// Bounded LRU string intern pool keyed by UTF-16 span. Hot-path parsers reuse instance names
/// across ticks without keeping an unbounded string set or clearing everything at capacity.
/// </summary>
internal sealed class BoundedStringPool
{
    private readonly int _capacity;
    private readonly Dictionary<string, LinkedListNode<string>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();

    internal BoundedStringPool(int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
    }

    internal int Count => _entries.Count;

    internal string Intern(ReadOnlySpan<char> value)
    {
        var lookup = _entries.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.TryGetValue(value, out LinkedListNode<string>? existing))
        {
            if (!ReferenceEquals(existing, _order.Last))
            {
                _order.Remove(existing);
                _order.AddLast(existing);
            }

            return existing.Value;
        }

        string created = new(value);
        if (_entries.Count >= _capacity)
        {
            LinkedListNode<string>? oldest = _order.First;
            if (oldest is not null)
            {
                _order.RemoveFirst();
                _entries.Remove(oldest.Value);
            }
        }

        LinkedListNode<string> node = _order.AddLast(created);
        _entries.Add(created, node);
        return created;
    }

    internal void Clear()
    {
        _entries.Clear();
        _order.Clear();
    }
}
