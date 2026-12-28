# FixedBytes 1.2 verification

## Execution matrix

The host was Linux x64. x86, ARM32 and ARM64 binaries ran under QEMU user-mode emulation. The NativeAOT rows use published native binaries. Each row ran the application tests, the generated layout cases and both forms of explicit erasure for all 44 presets.

| Runtime | Architecture | Pointer bytes | Bytes for a byte followed by nint | Bytes for a byte followed by long | Exact loop | Padded loop | Offset loop | 250 layouts + 44 presets |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Mono 6.12.0.199 | x64 | 8 | 16 | 16 | 0 B | 0 B | 0 B | Pass |
| Mono 6.12.0.199 | x86 | 4 | 8 | 12 | 0 B | 0 B | 0 B | Pass |
| Mono 6.12.0.199 | ARM32 | 4 | 8 | 16 | 0 B | 0 B | 0 B | Pass |
| Mono 6.12.0.199 | ARM64 | 8 | 16 | 16 | 0 B | 0 B | 0 B | Pass |
| .NET 8 CoreCLR | x64 | 8 | 16 | 16 | 0 B | 0 B | 0 B | Pass |
| .NET 8 NativeAOT | x64 | 8 | 16 | 16 | 0 B | 0 B | 0 B | Pass |
| .NET 8 NativeAOT | ARM64 | 8 | 16 | 16 | 0 B | 0 B | 0 B | Pass |
| .NET 10 NativeAOT | ARM32 | 4 | 8 | 16 | 0 B | 0 B | 0 B | Pass |

The two compound sizes include padding. For example, the byte followed by a long occupies 12 bytes on x86 Mono and 16 on ARM32 Mono. The generator selected different slot types for those layouts.

## What the tests exercise

- **Offset reads and writes.** `Tests/Offsets.cs` checks packed structs, unaligned longs, native integers, enums, the first and last legal offsets, array and span elements, whole slots transferred to and from an existing struct, and partial copies between ordinary structs. Each of the 250 generated layouts is also written at offset 1 with guard bytes, then read back and compared byte by byte. Every preset supports access to its last byte and rejects a one-byte overrun.
- **Overlap and bounds.** All 1,785 valid combinations of source offset, destination offset and length within a 16-byte slot are compared to a snapshot. The tests also move 4,095 bytes in both directions in a 4,096-byte slot. Negative offsets, extreme integers, zero-length ranges, oversized types and failed writes verify bounds, exception types and destination preservation. Separate Mono programs compiled with `-checked+` exercise an imported slot obtained through `var` and raw structs with no slots.
- **Explicit capacity.** An 8-byte source is copied into a 64-byte slot through both `Erase<Bytes64>()` and `Erase64()`. Checks cover identical bytes, zero padding, prefix copies, writes through a reference, a live alias across garbage collection, mixed-width lists, multiple capacities for one source, repacking a slot and preserving strict reads. The preset suite checks each target with a known first byte and verifies every remaining byte.
- **Exact layout.** A deterministic Python script generates 250 structs with sequential and explicit layouts, packing, size overrides, nesting, fixed buffers, and target-dependent fields. Each case compares the generated size with `sizeof`, checks every byte, verifies reference identity and writes through the alias.
- **Managed allocations.** Each of the three application loops runs 1,000,000 iterations after warm-up. A separate array allocation checks that the thread allocation counter is active. The first loop exercises exact erasure, copy and reference reads, `TryAs` and a preallocated list. The second runs both explicit capacity APIs, compares slots and exercises all three prefix APIs. The third loop mixes variable-offset reads, writes, failed bounds checks, whole-slot transfer to and from a packed struct, and range copies. Each loop validates a checksum. The reported deltas exclude initialization, container creation, growth, logging and exceptions.
- **Compile-time failures.** Each Mono configuration checks 24 invalid snippets. Cases include insufficient capacities, unsupported targets, instance storage added by a partial declaration, references escaping a local, a temporary or property used as a writable receiver, managed types passed to offset operations, and a call to the unsupported `Erase(int)` form.
- **Partial declarations.** A second Roslyn generator reads the interface on the handwritten `Bytes64` declaration. Both generator orders give the same result. The peer sees the interface before FixedBytes emits any storage. The final compilation contains the combined unmanaged type and its size constant. A separate consumer also reads a public slot obtained through `var` from a referenced assembly.

## Unity and packaging checks

The analyzer targets .NET Standard 2.0 with Microsoft.CodeAnalysis.CSharp 3.8.0. Roslyn 3.8.0 and 4.3.1 compiled C# 9 consumers. The .NET applications used C# 10. The released analyzer was extracted from the Unity archive, compared byte-for-byte with the NuGet analyzer, and used to compile the sample against .NET Standard 2.1. The source archive was rebuilt in a clean directory. A separate C# 10 project installed the local NuGet package and ran the sample.

The Unity.Mathematics 1.3.2 integration test used the official package compiled separately without its two UnityEngine-dependent adapter files. Editor, Android ARM32, Android ARM64 and desktop x86 configurations were simulated with compiler symbols on Mono. `Verification/MathematicsSmoke.cs` checks vectors, quaternions, transforms, matrices and mixed-width `Bytes64` slots. It writes vectors at offsets 1 and 37 and updates a column of an existing `float4x4` at offset 16. The Unity math library is not bundled.

Unity Editor import and IL2CPP builds were not executed. NativeAOT checks native precompilation. Unity asset import, stripping and IL2CPP code generation still depend on the actual Unity project.

### Mono ARM caveats

In the ARM32 Mono test, a direct read or write through a packed nested `float` field at offset 5 caused a native fault. A plain C# program with no analyzer reproduced the issue. The same layout works when copying through `ByteAccess` using the address of the enclosing struct. The Mono script compiles and runs the README examples and the quick-start sample on every target to cover this case.

With inlining disabled, Mono 6.12 ARM64 JIT can lose elements of a fixed floating-point buffer returned by value. Some explicit layouts with misaligned floating-point fields can also trigger a JIT assertion. Plain C# probes reproduced both issues independently of the library. The optimized suite passed. For those layouts, prefer an output parameter or a reference, such as `Read(offset, out T)`, `TryAsPrefix(out T)` or `AsPrefixRef<T>()`, and ensure proper alignment before taking a reference.

## Reproduce

Use the .NET 8 SDK and Python 3 from the source root. NativeAOT also requires an appropriate linker and target libraries.

```sh
dotnet build FixedBytes.sln -c Release -warnaserror
dotnet run --project Tests -c Release
dotnet run --project Verification -c Release
dotnet run --project Verification/PeerScan -c Release
dotnet publish Tests -c Release -r linux-x64
Tests/bin/Release/net8.0/linux-x64/publish/Tests
dotnet publish Verification -c Release -r linux-x64
Verification/bin/Release/net8.0/linux-x64/publish/Layouts
```

For ARM64 use `linux-arm64`. For ARM32 use the .NET 10 SDK and add `-p:TestFramework=net10.0 -r linux-arm`. Cross-publishing requires the target sysroot and linker. The cross builds here used Clang/LLD 19 with the target glibc, libgcc and zlib.

The Mono script uses the local SDK's compiler, the `mono` executable and `/usr/lib/mono/4.5/mscorlib.dll` by default. The runner must match the requested target. These paths are configurable.

```sh
bash Verification/mono.sh x64
CSC_DLL=/path/to/csc.dll MONO_BIN=/path/to/mono32 \
  MONO_MSCORLIB=/path/to/mscorlib.dll bash Verification/mono.sh x86
```
