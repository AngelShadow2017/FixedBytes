// Optional. Place this file in the assembly that owns Bytes64.
namespace FixedBytes
{
    public interface IScanSlot
    {
        int Capacity { get; }
    }

    public partial struct Bytes64 : IScanSlot
    {
        // Computed properties preserve the fixed layout.
        public readonly int Capacity => Size;
    }
}
