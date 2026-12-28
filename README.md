# FixedBytes

**This project is entirely powered by AI. If you don’t like it or reject AI-generated code, feel free to ignore it—that’s perfectly fine. In short, this is a simple project that implements unmanaged struct type erasure for C# 10. You can also write your own code generator to achieve the same result.**

FixedBytes is a C# source generator for storing `unmanaged` values in strongly typed, inline byte slots. An 8-byte position and an 8-byte velocity both erase to `Bytes8`. A 4-byte color erases to `Bytes4`. To put all three in the same container, explicitly choose a larger slot. You can also [read or write at byte offsets](#read-and-write-at-byte-offsets) in a slot or an existing unmanaged struct.

```csharp
using System;
using System.Runtime.InteropServices;
using FixedBytes;

public struct Position { public float X, Y; }
public struct Velocity { public float X, Y; }

public static class Example
{
    public static Position Run()
    {
        var p = new Position { X = 1, Y = 2 };
        var v = new Velocity { X = 3, Y = 4 };

        Bytes8 exact = p.Erase();
        Velocity bits = exact.As<Velocity>();     // Same bytes, different interpretation

        Span<Bytes64> rows = stackalloc Bytes64[3];
        rows[0] = p.Erase<Bytes64>();             // 8 input bytes + 56 zero bytes
        rows[1] = v.Erase64();                    // Shorthand for the generic form
        rows[2] = 42.Erase64();                   // 4 input bytes + 60 zero bytes

        ref Position edit = ref rows[0].AsPrefixRef<Position>();
        edit.X += rows[1].AsPrefix<Velocity>().X;
        return rows[0].AsPrefix<Position>();      // (4, 2). The original p is unchanged.
    }
}
```

Each `BytesN` occupies exactly N bytes. The slot stores no length or type tag. The caller must know what to read. Both forms of erasure copy the source's managed memory representation, including any internal padding. Explicit expansion clears every byte after the source.

## Install

### Unity 2022.3 and Unity 6

1. Import `dist/FixedBytes.unitypackage`. Alternatively, copy the contents of `Unity/Assets` into your project's `Assets` directory, including the `.meta` files. Use one installation method.
2. Enable **Allow ‘unsafe’ Code** for the consuming assembly. For an assembly definition, enable `allowUnsafeCode` on the corresponding `.asmdef`. For a default assembly, use Player Settings. Select the **.NET Standard 2.1** API compatibility level.
3. Add `using FixedBytes;` to the calling script. To check the installation, copy `Samples/QuickStart.cs` into your project and call `FixedBytesDemo.QuickStart.Run()`. It should return `true`.

The generator is written in C# 10. Its output works with C# 9. The included Unity metadata labels the DLL `RoslynAnalyzer` and disables it as a runtime plug-in. If you configure the DLL manually, disable Any Platform, Editor and Standalone and place it outside unrelated assembly definition scopes.

### .NET

Use a compiler with source generator support and a target that provides the .NET Standard 2.1 memory APIs. In your project's directory, install the local package from the release folder.

```sh
dotnet add package FixedBytes.Generator --version 1.2.0 --source /path/to/dist
```

Enable fixed buffers in the consuming project.

```xml
<PropertyGroup>
  <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
</PropertyGroup>
```

If you prefer a direct DLL reference, skip the NuGet step and use an analyzer item.

```xml
<ItemGroup>
  <Analyzer Include="path/to/FixedBytes.Generator.dll" />
</ItemGroup>
```

## Choose a size

**Automatic erasure** uses `value.Erase()`. The generator infers the concrete source layout and emits the corresponding slot on demand. A packed 3-byte structure becomes `Bytes3` and a 513-byte structure becomes `Bytes513`. The preset list does not limit automatic erasure.

**Explicit capacity** uses `value.Erase<Bytes64>()` or `value.Erase64()`. Both return `Bytes64`. The same source type can use several capacities in one method. The compiler rejects an undersized destination with `FB003`, including when the source is an existing slot. Equal capacity is valid. There is no truncation or rounding up.

The 44 explicit capacities below cover common scalar widths, Unity vector and matrix layouts, larger 16-byte groups and 64-byte blocks. The generator emits only the requested combinations.

| Inclusive range in bytes | Step | Examples |
| --- | --- | --- |
| 1, 2 | Individual widths | Byte and 16-bit values |
| 4–64 | 4 | 8, 12, 20, 24, 28, 36, 48, 64 |
| 80–256 | 16 | 80, 96, 112, 128, 192, 256 |
| 320–1024 | 64 | 320, 384, 512, 768, 1024 |
| 2048, 4096 | Individual widths | Larger fixed buffers |

The target is part of the generic type or method name, so the return type is known at compile time. There is no `Erase(int)` overload. For example, a 9-byte input can use `Erase12()` or `Erase<Bytes16>()`. Calling `Erase8()` fails at compile time. Calling `Erase13()` also fails because 13 is outside the preset list.

## Read and write at byte offsets

Offsets and counts are **zero-based bytes**. A write changes exactly the requested range and preserves the surrounding bytes. Reads return independent copies. Offsets such as 1 and 13 are valid even for an 8-byte value. The methods copy through byte spans and never expose an unaligned typed reference.

This example uses the imports and `Position` from the first example. The packed packet places its position at byte 1, between two one-byte fields.

```csharp
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PositionPacket
{
    public byte Version;
    public Position Data;
    public byte Flags;
}

public static class OffsetExample
{
    public static bool Run()
    {
        var p = new Position { X = 3, Y = 4 };
        Bytes64 slot = default;
        slot.Write(13, in p);                      // Slot bytes 13 through 20
        Position copy = slot.Read<Position>(13);

        var packet = new PositionPacket { Version = 5, Flags = 0x80 };
        Bytes8 payload = copy.Erase();
        payload.WriteTo(ref packet, offset: 1);    // Change only packet.Data

        ByteAccess.Write(ref packet, 5, 7f);        // Update the packed Y field safely
        payload.ReadFrom(in packet, offset: 1);    // Refill the same Bytes8
        if (payload.Read<float>(4) != 7) return false;

        // Move only the 8-byte payload from the larger slot.
        slot.CopyTo(ref packet, sourceOffset: 13, destinationOffset: 1, byteCount: 8);

        // Read the packed fields into an aligned local.
        ByteAccess.Read(in packet, 1, out Position result);
        return result.X == 3 && result.Y == 4 && packet.Version == 5 && packet.Flags == 0x80;
    }
}
```

| Call on a `BytesN` slot | Offset is measured in | Bytes copied |
| --- | --- | --- |
| `slot.Read<T>(offset)` or `slot.Read(offset, out T value)` | Slot | `sizeof(T)` into a value |
| `slot.Write(offset, in value)` | Slot | `sizeof(T)` from a value |
| `slot.WriteTo(ref destination, offset)` | Destination | All N bytes from the slot |
| `slot.ReadFrom(in source, offset)` | Source | All N bytes into the existing slot |
| `slot.CopyTo(ref destination, sourceOffset, destinationOffset, byteCount)` | Both | Exactly `byteCount` |

Use `slot.Read<T>()`, `slot.Write(value)`, `slot.WriteTo(ref destination)` or `slot.ReadFrom(in source)` for offset zero. The `in` modifier is optional at call sites. Write to a variable, a writable field, an array element or a span element. A temporary or a property returning a copy cannot receive a write.

**Whole slots and partial copies.** `WriteTo` on `Bytes64` always writes 64 bytes, including any zero padding. To transfer an 8-byte value at offset 13 into a smaller destination, use `slot.CopyTo(ref destination, 13, 0, 8)` or `slot.Read(13, out Position value)`. The slot carries no original length.

**Direct struct access.** `ByteAccess.Write(ref destination, offset, in value)` and `ByteAccess.Read(in source, offset, out T value)` work with any unmanaged types, including private types and generic parameters constrained to `unmanaged`. Use `ByteAccess.Copy(in source, sourceOffset, ref destination, destinationOffset, byteCount)` for a partial copy between ordinary structs. These operations use runtime `sizeof` and require no `Erase()` call.

**Bounds and overlap.** Each operation validates the full range against the actual source and destination sizes before copying. Negative offsets or counts, overflowing ranges and insufficient space throw `ArgumentOutOfRangeException`. A zero-length copy at either end is valid. A source and destination may overlap, including a single slot copied into itself. The result matches copying from a snapshot. These operations provide no synchronization between threads.

**Non-throwing calls.** Use `slot.TryRead(offset, out T value)`, `slot.TryWrite(offset, in value)`, `slot.TryWriteTo(ref destination, offset)`, `slot.TryReadFrom(in source, offset)` and `slot.TryCopyTo(ref destination, sourceOffset, destinationOffset, byteCount)`. The zero-offset shortcuts also have `Try` forms. The static equivalents are `ByteAccess.TryRead`, `ByteAccess.TryWrite` and `ByteAccess.TryCopy`. On a range error these return `false`, leave `ref` destinations unchanged and set `out` values to `default`.

All offsets use the current platform's managed memory layout. Account for padding and pointer width when choosing offsets. The methods preserve raw bytes, including native byte order and any padding in a copied value.

**Packed fields on ARM32.** Direct access to an unaligned floating-point field such as `packet.Data.Y` can fault on Mono ARM32. Pass the whole packet to `ByteAccess.Read` or `ByteAccess.Write` with the field's byte offset. Use an aligned local for typed arithmetic. See the [platform notes](TESTS.md#mono-arm-caveats).

## Reinterpret a slot

| Operation | Required size of T | Result |
| --- | --- | --- |
| `slot.As<T>()` | Exactly N | Independent value |
| `slot.AsRef<T>()` | Exactly N | Writable reference to the slot |
| `slot.TryAs(out T value)` | Exactly N | Copy on success |
| `slot.AsPrefix<T>()` | At most N | Copy of the first `sizeof(T)` bytes |
| `slot.AsPrefixRef<T>()` | At most N | Writable reference starting at byte zero |
| `slot.TryAsPrefix(out T value)` | At most N | Prefix copy on success |
| `Bytes8.From(value)` | Exactly 8 | Explicit exact-size copy with a runtime check |
| `Bytes64.Size` | — | Compile-time constant 64 |

Use **prefix access** to restore a value from a larger slot. For an 8-byte position in `Bytes64`, `slot.AsPrefix<Position>()` succeeds and `slot.As<Position>()` throws. The exact-size APIs retain their original checks. Prefix reads know the slot capacity only. For example, reading a 12-byte prefix after writing 8 bytes also reads four zero bytes.

The runtime verifies sizes before copying or returning a reference. A mismatch throws `ArgumentException`. The two `Try` methods return `false` and write `default` on a size mismatch. Neither one checks type identity.

Use a writable variable, array element or span element for reference access. A `List<T>` indexer returns a copy. To update a list element, retrieve the slot, modify it and assign it back. Keep the reference within the storage lifetime and use suitably aligned storage, especially inside packed outer structs. When alignment is uncertain, use a copying read.

## Add interfaces for scanners

Every generated slot is a **partial struct**. Put the following declaration in a normal source file in the same assembly and namespace as the generated slot. See `Samples/SlotMarkers.cs`.

```csharp
namespace FixedBytes
{
    public interface IScanSlot
    {
        int Capacity { get; }
    }

    public partial struct Bytes64 : IScanSlot
    {
        public readonly int Capacity => Size;
    }
}
```

A marker interface may also be empty. Methods, attributes and computed properties preserve the layout. Instance fields and automatic properties add storage and trigger `FB005`. A generic constraint such as `where T : unmanaged, IScanSlot` lets a scanner or algorithm use the interface without boxing the value.

Other Roslyn generators running in the same compilation see the handwritten declaration and its interfaces. They cannot rely on seeing the fields or members emitted by FixedBytes during that pass. Tools inspecting the compiled assembly see the combined type.

Slots default to assembly-internal visibility. To share a slot across assemblies, declare `public partial struct Bytes64 { }` in the common assembly, or use the public interface example above. Enable the generator in each consumer. Consumers reuse the public type from the referenced assembly. Add interfaces in the owning assembly, since C# partial declarations cannot span assemblies.

## Target architecture

Layouts follow managed `sizeof`, including alignment and padding. A `bool` uses one byte and a `char` uses two. The generator reads the compilation target. The examples below assume the default packing rules.

| Target | Configuration |
| --- | --- |
| Unity 2022.3+ Editor | Always uses the 64-bit editor layout |
| .NET x86, x64, ARM, ARM64 | The generator reads `PlatformTarget` |
| Unity 64-bit player | Default. `FIXEDBYTES_64` explicitly selects it |
| Unity Android ARMv7 | Add `FIXEDBYTES_32` to Scripting Define Symbols |
| Unity 32-bit x86 | Add `FIXEDBYTES_32`. For Android x86 also add `FIXEDBYTES_ALIGN4` |
| Unity 32-bit WebGL player | Automatic 4-byte pointers and 8-byte alignment for `long` |
| Unspecified AnyCPU | Defaults to 64-bit. Use `FIXEDBYTES_32` for 32-bit and add `FIXEDBYTES_ALIGN8` when required |

Use `FIXEDBYTES_ALIGN4` or `FIXEDBYTES_ALIGN8` to tell the generator how the target aligns 64-bit scalars. These symbols do not change the runtime layout or the pointer width. Unity Editor, `ENABLE_MONO` and a recognized Mono core library select Mono layout rules. For a standalone Mono application compiled against generic reference assemblies, define `FIXEDBYTES_MONO`.

If a layout changes across architectures, build separately for each target. This matters for pointers, `nint`, some tuples and alignment-sensitive fields. A single compiled method has a fixed return type. Runtime checks also guard against mismatched layouts. For a single AnyCPU binary, prefer fixed-width fields or branch on `IntPtr.Size` and write to appropriately sized slots with `BytesN.From`.

## Limits and diagnostics

| Code | Meaning | Action |
| --- | --- | --- |
| `FB001` | The source layout cannot be inferred | Use an accessible, closed unmanaged type or an exact `BytesN.From(value)` call |
| `FB002` | Unsafe compilation is off | Enable unsafe code on the consuming assembly |
| `FB003` | The requested capacity is too small | Choose a larger preset or use `Erase()` |
| `FB004` | The manual target is unsupported | Choose a preset from the table above |
| `FB005` | A handwritten slot adds instance storage | Replace the field or auto-property with a computed member |

- The generator handles sequential and explicit layouts, packing, fixed buffers, nested unmanaged types, enums and closed generic structs. Private nested types, open generic parameters, hidden implementation fields and runtime-dependent layouts can prevent automatic inference. Types containing managed references are rejected.
- Successful operations use inline storage and avoid managed allocations after warm-up. Creating or growing collections, boxing, first-use initialization and exceptions can allocate. Large slots increase stack and copy costs.
- Equality and hashing include all bytes, including padding. Copying a pointer preserves its address only. The caller owns the pointed-to memory. Use an explicit encoding for persistent or cross-platform data.
- On Mono 6.12 ARM64 with inlining disabled, some floating-point fixed buffers and unusually misaligned floating-point layouts can hit JIT issues on by-value returns. Prefer the `Try` or reference APIs for those layouts. See [verification notes](TESTS.md).

## Build and verify

Run `dotnet build FixedBytes.sln -c Release` from the source root. The release script `python3 Packaging/release.py` builds the local NuGet package, Unity import and source ZIP. The [test report](TESTS.md) includes reproduction commands and target coverage.
