"""Emit deterministic managed-layout stress tests to stdout. No external packages."""
import random

rng = random.Random(702033)
primitive = ["int", "long", "byte", "short", "double", "float", "nint", "nuint",
             "ushort", "uint", "ulong", "sbyte", "bool", "char", "Guid", "decimal",
             "DateTime", "TimeSpan"]
names = []
print("""using System;
using System.Runtime.InteropServices;
using FixedBytes;
#pragma warning disable CS0649
""")
for index in range(250):
    name = f"S{index}"
    layout = rng.choice(["Sequential"] * 6 + ["Explicit"] * 2)
    pack = rng.choice([1, 2, 4, 8, 0])
    size = rng.choice([0] * 7 + [47, 51])
    print(f"[StructLayout(LayoutKind.{layout}, Pack={pack}, Size={size})]")
    print(f"internal unsafe struct {name} {{")
    for j in range(rng.randint(1, 6)):
        t = rng.choice(primitive + rng.sample(names, k=min(3, len(names))))
        where = f"[FieldOffset({rng.randrange(25)})] " if layout == "Explicit" else ""
        if t in primitive[:6] and rng.randrange(4) == 0:
            print(f"    {where}public fixed {t} V{j}[{rng.randrange(2,11)}];")
        else:
            print(f"    {where}public {t} V{j};")
    print("}")
    names.append(name)

print("""
internal static unsafe class LayoutChecks
{
    static void Check<T, U>(in T original, in U data, in T copy, in T other, ref T alias)
        where T : unmanaged where U : unmanaged
    {
        if (sizeof(T) != sizeof(U)) throw new Exception(typeof(T) + " size");
        Bytes4096 packet = default;
        packet.Write(0, (byte)0x84);
        packet.Write(sizeof(T) + 1, (byte)0x41);
        packet.Write(1, in original);
        T returned = packet.Read<T>(1);
        if (!packet.TryRead(1, out T unaligned) ||
            packet.Read<byte>() != 0x84 || packet.Read<byte>(sizeof(T) + 1) != 0x41)
            throw new Exception(typeof(T) + " offset bounds");
        fixed (T* src = &original, a = &copy, b = &other, view = &alias)
        fixed (U* slot = &data)
        {
            if ((void*)view != (void*)slot) throw new Exception(typeof(T) + " ref");
            for (int i = 0; i < sizeof(T); ++i)
            {
                byte value = ((byte*)src)[i];
                if (value != ((byte*)slot)[i] || value != ((byte*)a)[i] || value != ((byte*)b)[i] ||
                    value != ((byte*)&packet)[i + 1] || value != ((byte*)&unaligned)[i] ||
                    value != ((byte*)&returned)[i])
                    throw new Exception(typeof(T) + " differs at byte " + i);
            }
            ((byte*)view)[sizeof(T) - 1] ^= 0x80;
            if (((byte*)slot)[sizeof(T) - 1] == ((byte*)src)[sizeof(T) - 1])
                throw new Exception(typeof(T) + " alias");
        }
    }
""")
# Use in/out parameters in the oracle. Some Mono ARM64 JITs mishandle unaligned
# floating-point aggregates passed by value even in plain C# methods.
for n in names:
    print(f"""
    private static void Test{n}()
    {{
        {n} v = default;
        for (int i = 0; i < sizeof({n}); ++i) ((byte*)&v)[i] = (byte)(i * 17 + 1);
        var slot = v.Erase();
        var copy = slot.As<{n}>();
        if (!slot.TryAs(out {n} other)) throw new Exception("{n} TryAs");
        Check(in v, in slot, in copy, in other, ref slot.AsRef<{n}>());
    }}""")
# Check every supported capacity through both call forms, including the zero tail.
presets = [1, 2, *range(4, 65, 4), *range(80, 257, 16), *range(320, 1025, 64), 2048, 4096]
for size in presets:
    print(f"""
    private static void TestCapacity{size}()
    {{
        byte v = 0xAF;
        var a = v.Erase{size}();
        Bytes{size} b = v.Erase<Bytes{size}>();
        if (a != b || sizeof(Bytes{size}) != {size} || a.AsPrefix<byte>() != v)
            throw new Exception("capacity {size}");
        for (int i = 1; i < {size}; i++)
            if (((byte*)&a)[i] != 0) throw new Exception("nonzero tail in Bytes{size}");
        a.Write({size - 1}, (byte)0x10);
        if (a.Read<byte>({size - 1}) != 0x10 || a.TryWrite({size}, v) ||
            a.TryRead({size}, out byte _) || !a.TryCopyTo(ref b, {size - 1}, 0, 1) || b.Read<byte>() != 0x10)
            throw new Exception("offset in Bytes{size}");
    }}""")
print("    public static void Main() {")
for n in names:
    print(f"        Test{n}();")
for size in presets:
    print(f"        TestCapacity{size}();")
print(f'        Console.WriteLine("PASS {len(names)} layouts and {len(presets)} capacity presets");')
print("    }\n}")
