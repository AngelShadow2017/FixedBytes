using System.Runtime.InteropServices;

namespace OtherAssembly
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public readonly struct Packed
    {
        private readonly byte a;
        private readonly int b;
        public Packed(byte a, int b) => (this.a, this.b) = (a, b);
        public int Sum => a + b;
    }

    public static class Container
    {
        [StructLayout(LayoutKind.Explicit, Size = 19)]
        public struct Nested
        {
            [FieldOffset(7)] public long Value;
            [FieldOffset(0)] public Packed Payload;
        }
    }

    public unsafe struct Buffer
    {
        public fixed int Elements[5];
    }

    public readonly struct Two<T> where T : unmanaged
    {
        public readonly T First;
        public readonly T Second;
        public Two(T a, T b) => (First, Second) = (a, b);
    }

    public struct Float2
    {
        public float X, Y;
    }
}
