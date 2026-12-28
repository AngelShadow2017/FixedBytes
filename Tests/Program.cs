using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FixedBytes;
using OtherAssembly;
using LargeSlot = FixedBytes.Bytes128;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif

#pragma warning disable CS0649
namespace FixedBytes
{
    internal interface IScannable
    {
        int Capacity { get; }
    }

    // Hand-written part visible to other tools before the generators run.
    internal partial struct Bytes64 : IScannable
    {
        public readonly int Capacity => Size;
    }
}

internal struct Position
{
    public float X, Y;
}
internal struct Velocity
{
    public float X, Y;
}
internal struct Color32
{
    public byte R, G, B, A;
}
internal struct Pair<T> where T : unmanaged
{
    public T A, B;
}
internal struct ThreeFloats
{
    public float X, Y, Z;
}
internal struct Padded
{
    public byte Flag;
    public int Number;
    public short Small;
}
internal struct WithPointer
{
    public byte Prefix;
    public nint Handle;
}
internal struct Wide
{
    public byte Prefix;
    public long Value;
}
internal struct Mixed
{
    public bool B;
    public char C;
    public bool B2;
}
internal enum State : short { Ready = 55 }
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct Three
{
    public byte Tag;
    public short Number;
}
[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct Packet
{
    public byte Tag;
    public long Number;
    public Three Tiny;
}
[StructLayout(LayoutKind.Explicit)]
internal struct Union
{
    [FieldOffset(0)] public long Bits;
    [FieldOffset(0)] public double Value;
}
[StructLayout(LayoutKind.Explicit, Size = 23)]
internal struct Explicit23
{
    [FieldOffset(19)] public int Data;
}
[StructLayout(LayoutKind.Sequential, Size = 513)]
internal struct Large { }
internal unsafe struct FixedBuffer
{
    const int N = 13;
    public fixed short Values[N + 2];
}
internal unsafe struct Ptr
{
    public int* Address;
}
internal struct Empty { }
internal struct Wrapper { public Bytes4 Data; }
internal unsafe struct Floats { public fixed float Values[4]; }
internal struct Prefixed<T> where T : unmanaged { public byte Tag; public T Body; }
internal struct Identity<T> where T : unmanaged { public T Value; }
internal struct HasOwnMethod
{
    public int Erase() => 42;
    public int Erase64() => 123;
    public int Erase<T>() => 80;
}
internal readonly struct Properties
{
    public static readonly string Ignored = "static";
    public int X { get; }
    public int Y { get; }
    public Properties(int a, int b) => (X,Y) = (a,b);
}

internal static unsafe partial class Program
{
    static void Expect(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
    }

    static void TestContainers()
    {
        Position p = new Position { X = 123.5f, Y = -2f };
        Velocity v = new Velocity { X = 4f, Y = 9f };
        var data = p.Erase();
        var values = new List<Bytes8> { data, v.Erase(), 1L.Erase(), 1d.Erase() };
        Expect(values[0].As<Position>().X == p.X, "list");
        Expect(values[1].As<Position>().Y == v.Y, "same-size reinterpret");
        Expect(values[2].As<long>() == 1L && values[3].As<double>() == 1d, "primitive");
        var rows = new[] { p.Erase(), v.Erase(), 0L.Erase() };
        ref var view = ref rows[0].AsRef<Velocity>();
        view.X = 98;
        Expect(rows[0].As<Position>().X == 98 && p.X == 123.5f, "array ref");
        rows[0] = v.Erase();
        Expect(view.Y == v.Y, "alias follows slot");
        GC.Collect();
        view.Y = 21;
        Expect(rows[0].As<Position>().Y == 21 && rows[1].As<Position>().Y == 9, "GC safe ref");
        var copy = data.As<Velocity>();
        copy.Y = 5;
        Expect(data.As<Position>().Y == -2 && copy.Y == 5, "independent copy");
        ref var local = ref data.AsRef<Position>();
        local.X = 6;
        Expect(data.As<Velocity>().X == 6, "write through");
        bool rejected = false;
        try { data.As<int>(); }
        catch (ArgumentException) { rejected = true; }
        Expect(rejected, "reject smaller");
        rejected = false;
        try { data.AsRef<ThreeFloats>() = default; }
        catch (ArgumentException) { rejected = true; }
        Expect(rejected && data.As<Velocity>().X == 6, "reject larger ref");
        rejected = false;
        try { Bytes8.From(1); }
        catch (ArgumentException) { rejected = true; }
        Expect(rejected, "reject wrong From size");
        Expect(data.TryAs(out Position ok) && ok.X == 6, "TryAs success");
        Expect(!data.TryAs(out int fail) && fail == 0, "TryAs mismatch");
        Expect(new HasOwnMethod().Erase() == 42, "leave unrelated methods alone");
        Span<Bytes8> stack = stackalloc Bytes8[2];
        stack[0] = data;
        stack[0].AsRef<Position>().X = 22;
        Expect(stack[0].As<Velocity>().X == 22 && data.As<Position>().X == 6, "stack");
        var target = new Wrapper { Data = 123.Erase() }.Erase();
        Expect(target.As<int>() == 123, "slot field");
    }

    static int GetCapacity<T>(in T value) where T : unmanaged, IScannable => value.Capacity;

    static void CheckTail<T>(in T slot, int used) where T : unmanaged
    {
        fixed (T* data = &slot)
            for (int i = used; i < sizeof(T); i++)
                Expect(((byte*)data)[i] == 0, "unused bytes are zero");
    }

    static void TestCapacity()
    {
        var p = new Position { X = 11, Y = 22 };
        Bytes8 natural = p.Erase();
        Bytes64 typed = p.Erase<Bytes64>();
        Bytes64 shortcut = p.Erase64();
        Bytes16 smaller = p.Erase<Bytes16>();
        LargeSlot alias = p.Erase<LargeSlot>();
        Expect(typed == shortcut && sizeof(Bytes64) == 64 && GetCapacity(typed) == 64, "partial marker");
        Expect(natural == p.Erase8() && natural == p.Erase<Bytes8>(), "equal capacity");
        Expect(smaller == p.Erase16() && alias == p.Erase128(), "multiple capacities");
        Expect(natural.Erase64() == typed && p.Erase().Erase<Bytes64>() == typed, "repack existing slot");
        Expect(p.Erase64().Erase128() == alias, "chained capacity");
        CheckTail(typed, 8);
        CheckTail(smaller, 8);
        CheckTail(alias, 8);
        Expect(typed.AsPrefix<Position>().X == 11 && typed.AsPrefix<Velocity>().Y == 22, "prefix copy");
        Expect(typed.AsPrefix<Bytes8>() == natural && typed.As<Bytes64>() == typed, "prefix slot");
        Expect(typed.TryAsPrefix(out Position copy) && copy.Y == 22, "try prefix");
        copy.X = -7;
        Expect(typed.AsPrefix<Position>().X == 11, "copy independent");
        Expect(!typed.TryAs(out Position _) && !typed.TryAsPrefix(out Bytes128 _), "strict and prefix limits");
        bool threw = false;
        try { typed.As<Position>(); } catch (ArgumentException) { threw = true; }
        Expect(threw, "strict read still rejects a shorter type");
        threw = false;
        try { typed.AsPrefix<Bytes128>(); } catch (ArgumentException) { threw = true; }
        Expect(threw, "oversized prefix copy");
        threw = false;
        try { typed.AsPrefixRef<Bytes128>() = default; } catch (ArgumentException) { threw = true; }
        Expect(threw && typed == shortcut, "oversized prefix ref");
        ref Position edit = ref typed.AsPrefixRef<Position>();
        edit.Y = 99;
        Expect(typed.AsPrefix<Velocity>().Y == 99 && p.Y == 22 && typed != shortcut, "prefix write");
        CheckTail(typed, 8);
        var mixed = new List<Bytes64> { p.Erase64(), 3.Erase<Bytes64>(), new ThreeFloats { Z = 8 }.Erase64() };
        Expect(mixed[1].AsPrefix<int>() == 3 && mixed[2].AsPrefix<ThreeFloats>().Z == 8, "mixed sizes");
        var array = new[] { shortcut, typed };
        ref var live = ref array[1].AsPrefixRef<Velocity>();
        GC.Collect();
        live.X = 100;
        Expect(array[1].AsPrefix<Position>().X == 100 && array[0] == shortcut, "managed prefix alias");

        Bytes12 odd = new Three { Tag = 9, Number = -2 }.Erase12();
        Expect(odd.AsPrefix<Three>().Number == -2 && odd.AsPrefix<Three>().Tag == 9, "packed prefix");
        CheckTail(odd, 3);
        var negative = (-1L).Erase64();
        for (int i = 0; i < 8; i++) Expect(((byte*)&negative)[i] == 255, "raw prefix");
        CheckTail(negative, 8);
        var enumSlot = State.Ready.Erase<Bytes32>();
        Expect(enumSlot == State.Ready.Erase32() && enumSlot.AsPrefix<State>() == State.Ready, "enum");
        var ptrSlot = new WithPointer { Handle = (nint)123 }.Erase64();
        CheckTail(ptrSlot, sizeof(WithPointer));
        Expect(ptrSlot.AsPrefix<WithPointer>().Handle == (nint)123, "platform-dependent input");
        var alreadyUsed = new HasOwnMethod();
        Expect(alreadyUsed.Erase64() == 123 && alreadyUsed.Erase<int>() == 80, "unrelated overloads");
        Expect(1.Erase<Bytes8>() == 1.Erase8(), "public shared slot");
        var large = new Large().Erase<Bytes1024>();
        CheckTail(large, 513);
    }

    static void TestLayout()
    {
        Bytes4 color = new Color32 { A = 253 }.Erase();
        Bytes4 bits = 0x7FC01234.Erase();
        Expect(color.As<Color32>().A == 253 && bits.As<float>().Erase().As<int>() == 0x7FC01234, "color / NaN payload");
        Bytes4 i32 = 0x3f800000u.Erase();
        Expect(i32.As<float>() == 1f, "IEEE-754");
        Bytes1 b = true.Erase();
        Bytes2 ch = '文'.Erase();
        Bytes2 state = State.Ready.Erase();
        Expect(b.As<byte>() == 1 && ch.As<char>() == '文' && state.As<short>() == 55, "primitive sizes");
        Bytes6 m = new Mixed { B = true, C = 'A', B2 = true }.Erase();
        Expect(m.As<Mixed>().B2, "bool / char");
        Bytes8 xy = new Properties(11, 55).Erase();
        Expect(xy.As<Properties>().Y == 55, "properties");
        Bytes8 pairs = new Pair<int> { A = 3, B = 4 }.Erase();
        Expect(pairs.As<Pair<int>>().B == 4, "generic");
        Bytes12 padded = new Padded { Flag = 32, Small = -45 }.Erase();
        Expect(padded.As<Padded>().Small == -45, "implicit padding");
        Bytes12 xyz = new ThreeFloats { Z = 5f }.Erase();
        Expect(xyz.As<ThreeFloats>().Z == 5f, "12-byte struct");
        Bytes3 three = new Three { Tag = 9, Number = -1220 }.Erase();
        three.AsRef<Three>().Number++;
        Expect(three.As<Three>().Number == -1219, "packed odd");
        Bytes14 packed = new Packet { Tag = 8, Number = 84, Tiny = new Three { Tag = 3 } }.Erase();
        Expect(packed.As<Packet>().Tiny.Tag == 3, "nested packed");
        Bytes8 union = new Union { Value = -2.5 }.Erase();
        Expect(union.As<double>() == -2.5, "union");
        Bytes23 explicitLayout = new Explicit23 { Data = -1 }.Erase();
        Expect(explicitLayout.As<Explicit23>().Data == -1, "explicit");
        Bytes1 empty = new Empty().Erase();
        Expect(empty.As<byte>() == 0, "empty");
        FixedBuffer buffer = default;
        buffer.Values[14] = 122;
        Bytes30 wrap = buffer.Erase();
        var roundTrip = wrap.As<FixedBuffer>();
        Expect(roundTrip.Values[14] == 122, "fixed buffer");
        Large large = default;
        byte* ptr = (byte*)&large;
        for (int i = 0; i < sizeof(Large); ++i) ptr[i] = (byte)(i * 37 + 3);
        Bytes513 saved = large.Erase();
        var restored = saved.As<Large>();
        for (int i = 0; i < 513; ++i) Expect(((byte*)&restored)[i] == ptr[i], "large struct");
        var sameBytes = restored.Erase();
        Expect(saved == sameBytes && sameBytes.GetHashCode() == saved.GetHashCode(), "equal");
        ((byte*)&restored)[512] ^= 1;
        var differentTail = restored.Erase();
        Expect(saved != differentTail, "compare last byte");
        var keys = new Dictionary<Bytes513, int> { [saved] = 1, [differentTail] = 2 };
        Expect(keys.Count == 2 && keys[sameBytes] == 1, "dictionary identity");
        Floats samples = default;
        samples.Values[0] = 1.5f;
        samples.Values[3] = -45f;
        var floats = samples.Erase();
        Expect(floats.TryAs(out Floats four) && four.Values[0] == 1.5f && four.Values[3] == -45f,
               "floating point fixed buffer");
        Bytes16 guid = new Guid("abcdef01-2345-6789-abcd-ef0123456789").Erase();
        Expect(guid.As<Guid>().ToString("N") == "abcdef0123456789abcdef0123456789", "Guid");
        Bytes16 dec = 3.5m.Erase();
        Expect(dec.As<decimal>() == 3.5m, "decimal");
        Bytes8 ticks = new DateTime(456).Erase();
        Expect(ticks.As<DateTime>().Ticks == 456, "DateTime");
        Expect(sizeof(Bytes1) == 1 && sizeof(Bytes3) == 3 && sizeof(Bytes8) == 8 && sizeof(Bytes12) == 12 &&
               sizeof(Bytes23) == 23 && sizeof(Bytes30) == 30 && sizeof(Bytes513) == 513, "sizeof");
    }

    static void TestMetadata()
    {
        Bytes8 kv = new KeyValuePair<int, int>(113, 225).Erase();
        Expect(kv.As<KeyValuePair<int, int>>().Value == 225, "framework generic members");
        var triple = (1, 2, 3).Erase();
        Expect(triple.As<(int, int, int)>().Item3 == 3, "auto tuple padding");
        var v = new Velocity { X = 10f, Y = 4f };
        List<Bytes8> list = Shared.Rows();
        list.Add(v.Erase());
        list.Add(new Float2 { Y = 7f }.Erase());
        Expect(list[0].As<Position>().X == 20f && list[1].As<Float2>().Y == 4f &&
               list[2].As<Velocity>().Y == 7f, "shared type identity");
        Bytes5 tiny = new Packed(1, 2).Erase();
        Expect(tiny.As<Packed>().Sum == 3, "foreign non-public fields and pack");
        Bytes19 nested = new Container.Nested { Value = 10 }.Erase();
        Expect(nested.As<Container.Nested>().Value == 10, "foreign explicit");
        OtherAssembly.Buffer buffer = default;
        buffer.Elements[4] = -234;
        Bytes20 raw = buffer.Erase();
        var copy = raw.As<OtherAssembly.Buffer>();
        Expect(copy.Elements[4] == -234, "foreign fixed");
        Bytes10 pair = new Two<Packed>(new Packed(2, 3), new Packed(4, 5)).Erase();
        Expect(pair.As<Two<Packed>>().Second.Sum == 9, "foreign generic");
    }

#if NET8_0_OR_GREATER
    // Framework reference assemblies often expose a placeholder in place of real fields.
    static void TestFrameworkLayouts()
    {
        Bytes8 range = new Range(1, 3).Erase();
        Expect(range.As<Range>().End.Value == 3, "range");
        Bytes16 rect = new System.Drawing.Rectangle(1, 2, 3, 4).Erase();
        Expect(rect.As<System.Drawing.Rectangle>().Height == 4, "rectangle");
        Bytes16 c = new System.Numerics.Complex(3, 4).Erase();
        Expect(c.As<System.Numerics.Complex>().Real == 3, "complex");
        Bytes16 a = ((Int128)123).Erase();
        Expect(a.As<UInt128>() == 123, "Int128");
        var b = new Prefixed<Int128> { Body = 123 }.Erase();
        Expect(b.As<Prefixed<Int128>>().Body == 123, "Int128 alignment");
        Bytes16 v = Vector128.Create(20).Erase();
        Expect(v.As<Vector128<int>>().GetElement(3) == 20, "Vector128");
        var simd = new Prefixed<Vector256<byte>> { Tag = 5 }.Erase();
        Expect(simd.As<Prefixed<Vector256<byte>>>().Tag == 5, "Vector256 alignment");
    }
#endif

    static void TestArchitecture()
    {
        var a = new WithPointer { Handle = (nint)42 }.Erase();
        Expect(a.As<WithPointer>().Handle == (nint)42, "native size");
        var handle = ((nint)5).Erase();
        var equivalent = new IntPtr(5).Erase();
        Expect(handle.As<IntPtr>() == (IntPtr)5 && handle == equivalent, "native integer");
        var wrapper1 = new Identity<nint> { Value = 6 }.Erase();
        var wrapper2 = new Identity<IntPtr> { Value = new IntPtr(6) }.Erase();
        Expect(wrapper1 == wrapper2, "native aliases");
        var stamp = new DateTimeOffset(1234, TimeSpan.Zero).Erase();
        Expect(stamp.As<DateTimeOffset>().Ticks == 1234, "DateTimeOffset");
        var t1 = (X: 4, Y: 6).Erase();
        var t2 = (U: 4, V: 6).Erase();
        Expect(t1 == t2 && t1.As<(int A, int B)>().B == 6, "tuple");
        int v = 387;
        var addr = new Ptr { Address = &v }.Erase();
        Expect(*addr.As<Ptr>().Address == 387, "pointer");
        var wide = new Wide { Value = 9999999L }.Erase();
        Expect(wide.As<Wide>().Value == 9999999L, "64-bit alignment");
        Console.WriteLine("IntPtr " + IntPtr.Size + ", pointer " + addr.GetType().Name +
            ", byte+nint " + a.GetType().Name + ", byte+long " + wide.GetType().Name);
    }

    private static int HotLoop(Bytes8[] rows, List<Bytes8> list, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            int index = i & (rows.Length - 1);
            rows[index] = new Pair<int> { A = i, B = i + 1 }.Erase();
            ref var view = ref rows[index].AsRef<Pair<int>>();
            view.A++;
            list[0] = rows[index];
            var pair = list[0].As<Pair<int>>();
            if (rows[index].TryAs(out int _) || !rows[index].TryAs(out Pair<int> copy) ||
                copy.B != pair.A || !list.Contains(rows[index])) return -1;
            sum = unchecked(sum + pair.A);
        }
        return sum;
    }

    static int PaddedLoop(Bytes64[] rows, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            ref Bytes64 slot = ref rows[i & 7];
            var input = new Pair<int> { A = i, B = i + 1 };
            slot = input.Erase<Bytes64>();
            if (slot != input.Erase64()) return -1;
            slot.AsPrefixRef<Pair<int>>().A++;
            if (!slot.TryAsPrefix(out Pair<int> result) || result.A != result.B) return -1;
            sum = unchecked(sum + slot.AsPrefix<Pair<int>>().A);
        }
        return sum;
    }

    static void Main()
    {
        TestContainers();
        TestCapacity();
        TestOffsets();
        TestLayout();
        TestArchitecture();
        TestMetadata();
#if NET8_0_OR_GREATER
        TestFrameworkLayouts();
#endif
        const int iterations = 1000000;
        var slots = new Bytes8[32];
        var list = new List<Bytes8>(1) { default };
        HotLoop(slots, list, 1000);
        long check = GC.GetAllocatedBytesForCurrentThread();
        var allocated = new byte[1024];
        Expect(GC.GetAllocatedBytesForCurrentThread() - check >= 1024, "allocation counter");
        GC.KeepAlive(allocated);
        long start = GC.GetAllocatedBytesForCurrentThread();
        int result = HotLoop(slots, list, iterations);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine("Erase / AsRef / As / TryAs / List.Contains x " + iterations + ", managed bytes = " + bytes);
        Expect(result == unchecked((int)((long)iterations * (iterations + 1) / 2)) && bytes == 0, "allocation test");
        var padded = new Bytes64[8];
        PaddedLoop(padded, 1000);
        start = GC.GetAllocatedBytesForCurrentThread();
        int paddedResult = PaddedLoop(padded, iterations);
        bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine("Erase<Bytes64> / Erase64 / prefix x " + iterations + ", managed bytes = " + bytes);
        Expect(paddedResult == result && bytes == 0, "padded allocation test");
        OffsetLoop(padded, 1000);
        start = GC.GetAllocatedBytesForCurrentThread();
        int offsetResult = OffsetLoop(padded, iterations);
        bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine("Offset reads / writes / range copies x " + iterations + ", managed bytes = " + bytes);
        Expect(offsetResult == result && bytes == 0, "offset allocation test");
        Console.WriteLine("PASS");
    }
}
