using FixedBytes;
using OtherAssembly;

// Only offset extensions identify the imported slot. No local slot declaration is necessary.
internal static class OffsetOnly
{
    static int Main()
    {
        var slot = Shared.Rows()[0];
        slot.Write(3, 1729);
        if (!slot.TryRead(3, out int value) || value != 1729) return 1;
        var second = Shared.Rows()[0];
        slot.CopyTo(ref second, 3, 4, 4);
        if (second.Read<int>(4) != value) return 2;
        if (second.TryWrite(int.MinValue, value) || second.TryRead(int.MaxValue, out int _)) return 3;
        if (slot.TryCopyTo(ref second, 1, int.MaxValue, int.MaxValue)) return 4;
        return second.Read<int>(4) == value ? 0 : 5;
    }
}
