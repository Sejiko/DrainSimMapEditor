using System.Collections;
using System.Collections.Generic;
using Godot;

namespace DrainSimMapEditor;

/// <summary>A set of water cells: a bit per cell of the build area and the cells in the order they came. The pool search asks
/// it up to a million times; with a HashSet that took most of its second (playtest 3: "check is too slow").</summary>
public sealed class CellSet : IEnumerable<Vector2I>
{
    const int Off = 640, Side = 2 * Off;   // the build area is ±512 cells
    readonly ulong[] _bits = new ulong[Side * Side / 64];
    readonly List<Vector2I> _list = new();

    public CellSet() { }
    public CellSet(IEnumerable<Vector2I> cells) => UnionWith(cells);
    public int Count => _list.Count;

    static int At(Vector2I c) => (uint)(c.X + Off) < Side && (uint)(c.Y + Off) < Side ? (c.Y + Off) * Side + c.X + Off : -1;
    public bool Contains(Vector2I c) => At(c) is var i and >= 0 && (_bits[i >> 6] >> (i & 63) & 1) != 0;
    /// <summary>False when it is in already (or far outside the build area).</summary>
    public bool Add(Vector2I c)
    {
        int i = At(c);
        if (i < 0 || (_bits[i >> 6] >> (i & 63) & 1) != 0) return false;
        _bits[i >> 6] |= 1UL << (i & 63); _list.Add(c);
        return true;
    }
    public void UnionWith(IEnumerable<Vector2I> cells) { foreach (var c in cells) Add(c); }
    public void ExceptWith(IEnumerable<Vector2I> cells)
    {
        foreach (var c in cells) if (At(c) is var i and >= 0) _bits[i >> 6] &= ~(1UL << (i & 63));
        _list.RemoveAll(c => !Contains(c));
    }
    public void Clear() { System.Array.Clear(_bits); _list.Clear(); }
    public List<Vector2I>.Enumerator GetEnumerator() => _list.GetEnumerator();
    IEnumerator<Vector2I> IEnumerable<Vector2I>.GetEnumerator() => _list.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _list.GetEnumerator();
}
