using System;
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
            return restored.X == 1 && restored.Y == 12 && p.Y == 2 &&
                   exact[0].As<Position>().X == 4 && !slot.TryAs(out Position _);
        }
    }
}
