using FixedBytes;
using OtherAssembly;

// There is deliberately no BytesN identifier or Erase call in this consumer.
internal static class SharedRead
{
    static int Main()
    {
        var slot = Shared.Rows()[0];
        slot.AsPrefixRef<float>() = -5f;
        if (slot.AsPrefix<float>() != -5f || slot.AsRef<Float2>().Y != 30f) return 1;
        return slot.TryAsPrefix(out float x) && x == -5f ? 0 : 1;
    }
}
