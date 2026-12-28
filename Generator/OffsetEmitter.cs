using System.Text;

namespace FixedBytes.Generator;

// Keep the range checks and byte movement in one generic implementation. Slot
// extensions use ref receivers for writes so a temporary cannot silently be edited.
internal static class OffsetEmitter
{
    internal static void AppendExtensions(StringBuilder code, int n) => code.AppendLine($@"
        /// <summary>Reads an independent value at a zero-based byte offset.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T Read<T>(this in Bytes{n} source, int offset = 0) where T : unmanaged
        {{
            ByteAccess.Read(in source, offset, out T value);
            return value;
        }}

        public static void Read<T>(this in Bytes{n} source, int offset, out T value) where T : unmanaged =>
            ByteAccess.Read(in source, offset, out value);

        public static bool TryRead<T>(this in Bytes{n} source, int offset, out T value) where T : unmanaged =>
            ByteAccess.TryRead(in source, offset, out value);

        public static bool TryRead<T>(this in Bytes{n} source, out T value) where T : unmanaged =>
            ByteAccess.TryRead(in source, 0, out value);

        /// <summary>Replaces only the bytes covered by the value.</summary>
        public static void Write<T>(this ref Bytes{n} destination, int offset, in T value) where T : unmanaged =>
            ByteAccess.Write(ref destination, offset, in value);

        public static void Write<T>(this ref Bytes{n} destination, in T value) where T : unmanaged =>
            ByteAccess.Write(ref destination, 0, in value);

        public static bool TryWrite<T>(this ref Bytes{n} destination, int offset, in T value) where T : unmanaged =>
            ByteAccess.TryWrite(ref destination, offset, in value);

        public static bool TryWrite<T>(this ref Bytes{n} destination, in T value) where T : unmanaged =>
            ByteAccess.TryWrite(ref destination, 0, in value);

        /// <summary>Writes all {n} bytes into the existing destination at its byte offset.</summary>
        public static void WriteTo<T>(this in Bytes{n} source, ref T destination, int offset = 0) where T : unmanaged =>
            ByteAccess.Write(ref destination, offset, in source);

        public static bool TryWriteTo<T>(this in Bytes{n} source, ref T destination, int offset = 0) where T : unmanaged =>
            ByteAccess.TryWrite(ref destination, offset, in source);

        /// <summary>Replaces this entire slot with {n} bytes starting at the source byte offset.</summary>
        public static void ReadFrom<T>(this ref Bytes{n} destination, in T source, int offset = 0) where T : unmanaged =>
            ByteAccess.Read(in source, offset, out destination);

        public static bool TryReadFrom<T>(this ref Bytes{n} destination, in T source, int offset = 0) where T : unmanaged =>
            ByteAccess.TryCopy(in source, offset, ref destination, 0, sizeof(Bytes{n}));

        /// <summary>Copies a byte range. Source and destination may overlap.</summary>
        public static void CopyTo<T>(this in Bytes{n} source, ref T destination,
            int sourceOffset, int destinationOffset, int byteCount) where T : unmanaged =>
            ByteAccess.Copy(in source, sourceOffset, ref destination, destinationOffset, byteCount);

        public static bool TryCopyTo<T>(this in Bytes{n} source, ref T destination,
            int sourceOffset, int destinationOffset, int byteCount) where T : unmanaged =>
            ByteAccess.TryCopy(in source, sourceOffset, ref destination, destinationOffset, byteCount);");

    internal const string Runtime = @"
    /// <summary>Checked byte access for any two unmanaged values, including generated slots.</summary>
    internal static unsafe class ByteAccess
    {
        // Subtraction avoids overflowing offset + count, including under /checked+.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Fits(int size, int offset, int count) =>
            offset >= 0 && count >= 0 && offset <= size - count;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OutOfRange(string parameter) =>
            throw new ArgumentOutOfRangeException(parameter, ""The byte range must fit within the value."");

        /// <summary>Copies a value from source at the specified byte offset.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read<TSource, T>(in TSource source, int offset, out T value)
            where TSource : unmanaged where T : unmanaged
        {
            if (!Fits(sizeof(TSource), offset, sizeof(T))) OutOfRange(nameof(offset));
            fixed (T* target = &value)
                Move(in source, offset, (byte*)target, sizeof(T));
        }

        public static bool TryRead<TSource, T>(in TSource source, int offset, out T value)
            where TSource : unmanaged where T : unmanaged
        {
            if (!Fits(sizeof(TSource), offset, sizeof(T)))
            {
                value = default;
                return false;
            }
            fixed (T* target = &value)
                Move(in source, offset, (byte*)target, sizeof(T));
            return true;
        }

        /// <summary>Overwrites exactly sizeof(T) bytes starting at the destination byte offset.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write<TDestination, T>(ref TDestination destination, int offset, in T value)
            where TDestination : unmanaged where T : unmanaged
        {
            if (!TryWrite(ref destination, offset, in value)) OutOfRange(nameof(offset));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryWrite<TDestination, T>(ref TDestination destination, int offset, in T value)
            where TDestination : unmanaged where T : unmanaged =>
            TryCopy(in value, 0, ref destination, offset, sizeof(T));

        /// <summary>Copies bytes between existing unmanaged values, including overlapping ranges.</summary>
        public static void Copy<TSource, TDestination>(in TSource source, int sourceOffset,
            ref TDestination destination, int destinationOffset, int byteCount)
            where TSource : unmanaged where TDestination : unmanaged
        {
            if (TryCopy(in source, sourceOffset, ref destination, destinationOffset, byteCount)) return;
            if (byteCount < 0) OutOfRange(nameof(byteCount));
            if (!Fits(sizeof(TSource), sourceOffset, byteCount)) OutOfRange(nameof(sourceOffset));
            OutOfRange(nameof(destinationOffset));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryCopy<TSource, TDestination>(in TSource source, int sourceOffset,
            ref TDestination destination, int destinationOffset, int byteCount)
            where TSource : unmanaged where TDestination : unmanaged
        {
            if (!Fits(sizeof(TSource), sourceOffset, byteCount) ||
                !Fits(sizeof(TDestination), destinationOffset, byteCount)) return false;

            if (byteCount != 0)
                fixed (TDestination* target = &destination)
                    Move(in source, sourceOffset, (byte*)target + destinationOffset, byteCount);
            return true;
        }

        // The caller pins the destination. Byte spans allow unaligned offsets without
        // creating unaligned T references. CopyTo preserves overlapping source bytes.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Move<TSource>(in TSource source, int offset, byte* target, int count)
            where TSource : unmanaged
        {
            fixed (TSource* start = &source)
                new ReadOnlySpan<byte>((byte*)start + offset, count).CopyTo(new Span<byte>(target, count));
        }
    }";
}
