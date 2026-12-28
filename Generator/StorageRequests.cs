using System;
using System.Collections.Generic;
using System.Globalization;

namespace FixedBytes.Generator;

internal static class Capacities
{
    internal const int MaxSize = 0xFFFFF;

    // Only explicit capacity selection uses this list. Natural layouts retain exact sizes.
    internal static bool IsPreset(int n) =>
        n is 1 or 2 ||
        n >= 4 && n <= 64 && n % 4 == 0 ||
        n >= 80 && n <= 256 && n % 16 == 0 ||
        n >= 320 && n <= 1024 && n % 64 == 0 ||
        n is 2048 or 4096;

    internal static bool TryParse(string name, string prefix, out int size)
    {
        size = 0;
        return name.Length > prefix.Length && name.Length <= prefix.Length + 7 &&
               name.StartsWith(prefix, StringComparison.Ordinal) && name[prefix.Length] != '0' &&
               int.TryParse(name.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out size) &&
               size > 0 && size <= MaxSize;
    }

    internal static bool IsEraseName(string name)
    {
        if (name == "Erase") return true;
        if (!name.StartsWith("Erase", StringComparison.Ordinal)) return false;
        for (int i = 5; i < name.Length; i++)
            if (name[i] < '0' || name[i] > '9') return false;
        return true;
    }
}

// Track overloads independently so only the requested combinations appear in the assembly.
internal sealed class StorageRequests
{
    internal readonly int Size;
    internal readonly bool IsEnum;
    internal bool Exact;
    internal readonly SortedSet<int> Typed = new();
    internal readonly SortedSet<int> Shortcuts = new();

    internal StorageRequests(int size, bool isEnum) => (Size, IsEnum) = (size, isEnum);

    internal bool Request(int capacity, bool typed)
    {
        if (capacity != 0) return (typed ? Typed : Shortcuts).Add(capacity);
        if (Exact) return false;
        Exact = true;
        return true;
    }
}
