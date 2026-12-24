using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace FenUISharp.Objects.Text
{
    /// <summary>
    /// Reads pair kerning (e.g. "AV" or "To") from the GPOS table of a typeface. Skia itself only places
    /// glyphs by their advance width, which leaves visible gaps between such pairs
    /// </summary>
    public static class FontKerning
    {
        private static readonly ConditionalWeakTable<SKTypeface, Table> _tables = new();

        /// <summary>
        /// The distance to add between two characters, in pixels for the given font size
        /// </summary>
        public static float Get(SKTypeface typeface, char left, char right, float fontSize)
        {
            // Digits should keep their positions if a number changes
            if (char.IsWhiteSpace(left) || char.IsWhiteSpace(right) || (char.IsDigit(left) && char.IsDigit(right))) return 0;
            return _tables.GetValue(typeface, x => new Table(x)).Get(left, right) * fontSize;
        }

        private sealed class Table
        {
            private const uint GposTag = 0x47504F53;

            private readonly byte[]? _data;
            private readonly float _unitsPerEm;
            private readonly List<List<int>> _lookups = new(); // Offsets of the pair subtables of every kerning lookup
            private readonly ConcurrentDictionary<int, float> _pairs = new();
            private readonly ConcurrentDictionary<char, ushort> _glyphs = new();
            private readonly WeakReference<SKTypeface> _typeface;

            public Table(SKTypeface typeface)
            {
                _typeface = new(typeface);
                _unitsPerEm = MathF.Max(1, typeface.UnitsPerEm);

                try
                {
                    if (!typeface.TryGetTableData(GposTag, out var data) || data == null) return;
                    _data = data;
                    ReadLookups();
                }
                catch (Exception)
                {
                    // A broken font just isn't kerned
                    _lookups.Clear();
                }
            }

            public float Get(char left, char right)
            {
                if (_lookups.Count == 0) return 0;

                return _pairs.GetOrAdd((left << 16) | right, _ =>
                {
                    ushort a = GetGlyph(left), b = GetGlyph(right);
                    if (a == 0 || b == 0) return 0;

                    try
                    {
                        int units = 0;
                        foreach (var lookup in _lookups)
                            foreach (int subtable in lookup)
                                if (TryGetPair(subtable, a, b, out int value)) { units += value; break; }
                        return units / _unitsPerEm;
                    }
                    catch (IndexOutOfRangeException) { return 0; }
                });
            }

            private ushort GetGlyph(char c)
                => _glyphs.GetOrAdd(c, x => _typeface.TryGetTarget(out var typeface) ? typeface.GetGlyph(x) : (ushort)0);

            private int U16(int offset) => (_data![offset] << 8) | _data[offset + 1];
            private int S16(int offset) => (short)U16(offset);
            private int U32(int offset) => (U16(offset) << 16) | U16(offset + 2);

            private void ReadLookups()
            {
                int scripts = U16(4), features = U16(6), lookups = U16(8);

                // Kerning features of the default language of the latin script, or of the default one
                int script = 0;
                for (int i = 0; i < U16(scripts); i++)
                {
                    int record = scripts + 2 + i * 6;
                    uint tag = (uint)U32(record);
                    if (tag == 0x6C61746E || (tag == 0x44464C54 && script == 0)) script = scripts + U16(record + 4);
                }
                if (script == 0 || U16(script) == 0) return;

                int language = script + U16(script);
                var indices = new SortedSet<int>();
                for (int i = 0; i < U16(language + 4); i++)
                {
                    int record = features + 2 + U16(language + 6 + i * 2) * 6;
                    if ((uint)U32(record) != 0x6B65726E) continue; // kern

                    int feature = features + U16(record + 4);
                    for (int k = 0; k < U16(feature + 2); k++) indices.Add(U16(feature + 4 + k * 2));
                }

                foreach (int index in indices)
                {
                    int lookup = lookups + U16(lookups + 2 + index * 2);
                    int type = U16(lookup);
                    var subtables = new List<int>();

                    for (int i = 0; i < U16(lookup + 4); i++)
                    {
                        int subtable = lookup + U16(lookup + 6 + i * 2);
                        int subtableType = type;
                        if (type == 9)
                        {
                            subtableType = U16(subtable + 2);
                            subtable += U32(subtable + 4);
                        }
                        if (subtableType == 2) subtables.Add(subtable);
                    }
                    if (subtables.Count > 0) _lookups.Add(subtables);
                }
            }

            private bool TryGetPair(int table, int left, int right, out int value)
            {
                value = 0;
                int covered = GetCoverage(table + U16(table + 2), left);
                if (covered < 0) return false;

                int format1 = U16(table + 4), format2 = U16(table + 6);
                int size1 = System.Numerics.BitOperations.PopCount((uint)format1) * 2;
                int size2 = System.Numerics.BitOperations.PopCount((uint)format2) * 2;

                // XAdvance comes after XPlacement and YPlacement, if there are any
                int advance = (format1 & 4) == 0 ? -1 : System.Numerics.BitOperations.PopCount((uint)(format1 & 3)) * 2;

                if (U16(table) == 1)
                {
                    int set = table + U16(table + 10 + covered * 2);
                    int recordSize = 2 + size1 + size2;
                    int low = 0, high = U16(set) - 1;
                    while (low <= high)
                    {
                        int mid = (low + high) / 2, record = set + 2 + mid * recordSize, glyph = U16(record);
                        if (glyph == right)
                        {
                            if (advance >= 0) value = S16(record + 2 + advance);
                            return true;
                        }
                        if (glyph < right) low = mid + 1; else high = mid - 1;
                    }
                    return false;
                }

                if (U16(table) != 2) return false;

                int class1 = GetClass(table + U16(table + 8), left);
                int class2 = GetClass(table + U16(table + 10), right);
                int count2 = U16(table + 14);
                if (class1 >= U16(table + 12) || class2 >= count2) return false;

                if (advance >= 0) value = S16(table + 16 + (class1 * count2 + class2) * (size1 + size2) + advance);
                return true;
            }

            private int GetCoverage(int table, int glyph)
            {
                bool ranges = U16(table) == 2;
                int low = 0, high = U16(table + 2) - 1;
                while (low <= high)
                {
                    int mid = (low + high) / 2, record = table + 4 + mid * (ranges ? 6 : 2);
                    int start = U16(record), end = ranges ? U16(record + 2) : start;
                    if (glyph < start) high = mid - 1;
                    else if (glyph > end) low = mid + 1;
                    else return ranges ? U16(record + 4) + glyph - start : mid;
                }
                return -1;
            }

            private int GetClass(int table, int glyph)
            {
                if (U16(table) == 1)
                {
                    int index = glyph - U16(table + 2);
                    return index >= 0 && index < U16(table + 4) ? U16(table + 6 + index * 2) : 0;
                }

                int low = 0, high = U16(table + 2) - 1;
                while (low <= high)
                {
                    int mid = (low + high) / 2, record = table + 4 + mid * 6;
                    if (glyph < U16(record)) high = mid - 1;
                    else if (glyph > U16(record + 2)) low = mid + 1;
                    else return U16(record + 4);
                }
                return 0;
            }
        }
    }
}
