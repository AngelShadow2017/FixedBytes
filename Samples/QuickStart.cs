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
        // 可以在 Unity 或普通 .NET 项目中调用 FixedBytesDemo.QuickStart.Run()。
        public static bool Run()
        {
            var p = new Position { X = 1, Y = 2 };
            var v = new Velocity { X = 3, Y = 4 };

            var first = p.Erase();                  // 自动得到 Bytes8
            Span<Bytes8> rows = stackalloc Bytes8[2];
            rows[0] = first;
            rows[1] = v.Erase();                   // 相同大小，容器类型相同

            ref Position edit = ref rows[0].AsRef<Position>();
            edit.X += rows[1].As<Velocity>().X;    // 直接修改第 0 个槽位

            Position result = rows[0].As<Position>();
            return result.X == 4 && result.Y == 2 && p.X == 1 &&
                   rows[0].As<Velocity>().X == 4 && !rows[0].TryAs(out int _);
        }
    }
}
