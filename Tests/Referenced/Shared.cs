using System.Collections.Generic;
using FixedBytes;

// A common public slot type for two or more consuming assemblies.
namespace FixedBytes
{
    public partial struct Bytes8 { }
}

namespace OtherAssembly
{
    public static class Shared
    {
        public static List<Bytes8> Rows() => new List<Bytes8> { new Float2 { X = 20f, Y = 30f }.Erase() };
    }
}
