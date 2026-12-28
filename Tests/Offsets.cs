using System;
using System.Runtime.InteropServices;
using FixedBytes;

internal static unsafe partial class Program
{
    // Deliberately private, with the payload starting at an unaligned byte address.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Frame
    {
        internal byte Header;
        internal Pair<int> Payload;
        internal byte Footer;
    }

    private static void TestOffsets()
    {
        Bytes16 slot = default;
        slot.Write(-1L);
        slot.Write(8, -1L);
        long bits = 0x013579AB2468CDEF;
        slot.Write(3, in bits);
        slot.Read(3, out long copy);
        Expect(copy == bits && slot.Read<long>(3) == bits, "unaligned long read");
        for (int i = 0; i < Bytes16.Size; i++)
        {
            byte expected = i >= 3 && i < 11 ? ((byte*)&bits)[i - 3] : (byte)255;
            Expect(((byte*)&slot)[i] == expected, "write touched surrounding bytes");
        }

        Expect(slot.TryWrite(8, in bits) && slot.Read<long>(8) == bits, "last whole value");
        Expect(slot.TryWrite(1234) && slot.TryRead(out int head) && head == 1234, "default offset");
        slot.Write(6, State.Ready);
        Expect(slot.Read<State>(6) == State.Ready, "enum offset");
        slot.Write(1, (nint)0x3141);
        Expect(slot.Read<nint>(1) == (nint)0x3141, "pointer-sized offset");
        var packed = new Three { Tag = 99, Number = -31 };
        slot.Write(13, in packed);
        Expect(slot.TryRead(13, out Three unpacked) && unpacked.Tag == 99 && unpacked.Number == -31, "packed offset");

        var rows = new Bytes16[2];
        rows[1].Write(3, in bits);
        Expect(rows[0] == default && rows[1].Read<long>(3) == bits, "array update");
        Span<Bytes16> span = stackalloc Bytes16[2];
        span[0] = slot;
        span[1] = default;
        span[0].CopyTo(ref span[1], 13, 3, 3);
        Expect(span[1].Read<Three>(3).Number == -31, "span update");
        var composed = span[1].Read<Three>(3).Erase();
        Expect(composed.As<Three>().Number == -31, "erase result of offset read");

        var pair = new Pair<int> { A = 948, B = -16 };
        var payload = pair.Erase();
        var frame = new Frame { Header = 0xAB, Footer = 0xCD };
        Expect(sizeof(Frame) == 10, "packed frame");
        payload.WriteTo(ref frame, offset: 1);
        Expect(frame.Header == 0xAB && frame.Footer == 0xCD &&
            frame.Payload.A == 948 && frame.Payload.B == -16, "write into existing struct");
        Bytes8 readBack = default;
        readBack.ReadFrom(in frame, offset: 1);
        Expect(readBack == payload, "read from existing struct");
        readBack.Write(4, 3);
        Expect(readBack.TryWriteTo(ref frame, 1) && frame.Payload.B == 3 && pair.B == -16, "try write into frame");
        Expect(payload.TryReadFrom(in frame, 1) && payload == readBack, "try read into existing slot");

        Bytes64 block = default;
        block.Write(17, in pair);
        block.CopyTo(ref frame, sourceOffset: 17, destinationOffset: 1, byteCount: 8);
        Expect(frame.Payload.B == -16 && frame.Header == 0xAB && frame.Footer == 0xCD, "copy from large slot");
        ByteAccess.Write(ref frame, 1, 19);
        ByteAccess.Read(in frame, 1, out Pair<int> direct);
        Expect(direct.A == 19 && direct.B == -16, "raw read and write");
        var next = new Frame { Header = 8, Footer = 7 };
        ByteAccess.Copy(in frame, 5, ref next, 1, sizeof(int));
        Expect(next.Payload.A == -16 && next.Payload.B == 0 && next.Header == 8 && next.Footer == 7, "raw range");
        Expect(ByteAccess.TryWrite(ref next, 5, 704) &&
            ByteAccess.TryRead(in next, 5, out int raw) && raw == 704, "raw try methods");
        int headValue = 13;
        Bytes4 first = default;
        first.ReadFrom(in headValue);
        first.WriteTo(ref next.Payload.A);
        Expect(first.Read<int>() == 13 && next.Payload.A == 13, "default external offsets");

        TestOffsetFailures();
        TestOverlap();
    }

    private static void TestOffsetFailures()
    {
        Bytes8 source = 0x1020304050607080L.Erase();
        Bytes8 target = (-1L).Erase();
        Bytes8 saved = target;
        foreach (int offset in new[] { -1, int.MinValue, 5, 8, 9, int.MaxValue })
        {
            Expect(!source.TryRead(offset, out int bad) && bad == default, "failed read returns default");
            Expect(!target.TryWrite(offset, 314159), "failed write");
            Expect(!source.TryWriteTo(ref target, offset), "failed external write");
            Expect(!target.TryReadFrom(in source, offset), "failed external read");
            Expect(!source.TryCopyTo(ref target, offset, 0, 4) &&
                !source.TryCopyTo(ref target, 0, offset, 4), "failed copy");
            Expect(target == saved, "failed Try calls changed destination");
        }
        Expect(!target.TryWrite(default(Bytes16)) && !source.TryRead(out Bytes16 tooLarge) &&
            tooLarge == default && target == saved, "oversized typed values");
        Expect(source.TryCopyTo(ref target, 8, 8, 0) && !source.TryCopyTo(ref target, 9, 8, 0) &&
            !source.TryCopyTo(ref target, 8, 9, 0), "empty range boundary");
        foreach (int count in new[] { -1, int.MinValue, 9, int.MaxValue })
            Expect(!source.TryCopyTo(ref target, 0, 0, count) && target == saved, "invalid count");
        var frame = new Frame { Header = 1, Footer = 2 };
        Expect(!source.TryWriteTo(ref frame, 3) && frame.Header == 1 && frame.Footer == 2 &&
            frame.Payload.A == 0 && frame.Payload.B == 0, "no partial external write");
        Expect(!target.TryReadFrom(in frame, 3) && target == saved, "no partial external read");

        int caught = 0;
        try { target.Write(-1, 3); } catch (ArgumentOutOfRangeException e) when (e.ParamName == "offset") { caught++; }
        try { source.Read<long>(1); } catch (ArgumentOutOfRangeException e) when (e.ParamName == "offset") { caught++; }
        try { source.WriteTo(ref target, int.MaxValue); } catch (ArgumentOutOfRangeException) { caught++; }
        try { target.ReadFrom(in source, 1); } catch (ArgumentOutOfRangeException) { caught++; }
        try { source.CopyTo(ref target, 0, 0, -1); }
        catch (ArgumentOutOfRangeException e) when (e.ParamName == "byteCount") { caught++; }
        try { source.CopyTo(ref target, int.MaxValue, 0, 1); }
        catch (ArgumentOutOfRangeException e) when (e.ParamName == "sourceOffset") { caught++; }
        try { source.CopyTo(ref target, 0, 6, 3); }
        catch (ArgumentOutOfRangeException e) when (e.ParamName == "destinationOffset") { caught++; }
        Expect(caught == 7 && target == saved, "throwing range validation before writes");
    }

    private static void TestOverlap()
    {
        Bytes16 initial = default;
        for (int i = 0; i < 16; i++) ((byte*)&initial)[i] = (byte)(i * 7 + 1);
        // Compare all legal in-place ranges with an independent snapshot.
        for (int count = 0; count <= 16; count++)
        for (int from = 0; from + count <= 16; from++)
        for (int to = 0; to + count <= 16; to++)
        {
            var actual = initial;
            var expected = initial;
            for (int i = 0; i < count; i++) ((byte*)&expected)[to + i] = ((byte*)&initial)[from + i];
            actual.CopyTo(ref actual, from, to, count);
            Expect(actual == expected, "overlapping copy");
        }

        var slot = initial;
        ref long prefix = ref slot.AsPrefixRef<long>();
        slot.Write(1, in prefix);
        Expect(slot.Read<long>(1) == initial.Read<long>(), "overlapping typed write");
        slot.Read(1, out prefix);
        Expect(prefix == initial.Read<long>(), "overlapping typed read");
        slot.ReadFrom(in slot);
        Expect(prefix == initial.Read<long>(), "full self read");

        Bytes4096 large = default;
        for (int i = 0; i < 4096; ++i) ((byte*)&large)[i] = unchecked((byte)i);
        Expect(large.TryCopyTo(ref large, 0, 1, 4095), "large overlapping copy");
        for (int i = 1; i < 4096; ++i) Expect(((byte*)&large)[i] == unchecked((byte)(i - 1)), "move right");
        ByteAccess.Copy(in large, 1, ref large, 0, 4095);
        for (int i = 0; i < 4095; ++i) Expect(((byte*)&large)[i] == unchecked((byte)i), "move left");
    }

    private static int OffsetLoop(Bytes64[] rows, int count)
    {
        int sum = 0;
        var frame = new Frame { Header = 5, Footer = 9 };
        Bytes8 slot = default;
        for (int i = 0; i < count; i++)
        {
            ref var row = ref rows[i & 7];
            int offset = 1 + (i & 15);
            var pair = new Pair<int> { A = i, B = i + 1 };
            row.Write(offset, in pair);
            if (!row.TryWrite(offset, i + 1) || row.TryWrite(int.MaxValue, i) || row.TryRead(61, out int _))
                return -1;
            row.Read(offset, out Bytes8 payload);
            payload.WriteTo(ref frame, 1);
            slot.ReadFrom(in frame, 1);
            slot.CopyTo(ref row, 0, offset + 8, 8);
            if (!row.TryRead(offset + 8, out Pair<int> copy) || copy.A != copy.B || copy.B != i + 1 ||
                frame.Header != 5 || frame.Footer != 9) return -1;
            sum = unchecked(sum + row.Read<int>(offset + 8));
        }
        return sum;
    }
}
