using System;
using System.Runtime.InteropServices;
using FixedBytes;

namespace FixedBytesDemo
{
    public struct Position
    {
        public float X, Y;
    }

    public struct Velocity
    {
        public float X, Y;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct PositionPacket
    {
        public byte Version;
        public Position Data;
        public byte Flags;
    }

    public static class QuickStart
    {
        // Call FixedBytesDemo.QuickStart.Run() from Unity or a .NET project.
        public static bool Run()
        {
            var p = new Position { X = 1, Y = 2 };
            var v = new Velocity { X = 3, Y = 4 };
            Span<Bytes8> exact = stackalloc Bytes8[2];
            exact[0] = p.Erase();
            exact[1] = v.Erase();
            exact[0].AsRef<Position>().X += exact[1].As<Velocity>().X;

            // The first eight bytes hold the position. The remaining 56 are zero.
            Bytes64 slot = p.Erase<Bytes64>();
            if (slot != p.Erase64()) return false;
            slot.AsPrefixRef<Position>().Y += 10;
            Position restored = slot.AsPrefix<Position>();

            // Offset 13 is inside the slot. Offset 1 is inside an existing packed struct.
            slot.Write(13, in p);
            var packet = new PositionPacket { Version = 5, Flags = 0x80 };
            Bytes8 payload = slot.Read<Bytes8>(13);
            payload.WriteTo(ref packet, offset: 1);
            // On ARM32, avoid direct floating-point access through a packed field.
            ByteAccess.Read(in packet, 1, out Position inserted);
            if (inserted.X != p.X || inserted.Y != p.Y) return false;

            // Change only Data.Y, then reload an existing slot from the packet.
            ByteAccess.Write(ref packet, 5, 7f);
            payload.ReadFrom(in packet, offset: 1);
            if (payload.Read<float>(4) != 7f) return false;
            slot.CopyTo(ref packet, sourceOffset: 13, destinationOffset: 1, byteCount: 8);
            ByteAccess.Read(in packet, 1, out Position final);
            return packet.Version == 5 && packet.Flags == 0x80 && final.Y == p.Y &&
                   restored.X == 1 && restored.Y == 12 && p.Y == 2 &&
                   exact[0].As<Position>().X == 4 && !slot.TryAs(out Position _);
        }
    }
}
