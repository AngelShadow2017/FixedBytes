// Optional integration check for projects already referencing Unity.Mathematics.
using System;
using FixedBytes;
using Unity.Mathematics;

namespace FixedBytesDemo
{
    public static class MathematicsSmoke
    {
        public static bool Run()
        {
            Span<Bytes12> rows = stackalloc Bytes12[2];
            rows[0] = new float3(1, 2, 3).Erase();
            rows[1] = new int3(4, 5, 6).Erase();
            ref float3 position = ref rows[0].AsRef<float3>();
            position.y += rows[1].As<int3>().y;
            Bytes3 mask = new bool3(true, false, true).Erase();
            Bytes8 uv = new float2(3, 4).Erase();
            Bytes8 halves = new half4((half)1f).Erase();
            Bytes16 rotation = quaternion.identity.Erase();
            Bytes24 point = new double3(5, 6, 7).Erase();
            Bytes28 pose = new RigidTransform(quaternion.identity, position).Erase();
            Bytes36 matrix = float3x3.identity.Erase();
            Bytes64 transform = float4x4.identity.Erase();
            Span<Bytes64> mixed = stackalloc Bytes64[3];
            mixed[0] = position.Erase<Bytes64>();
            mixed[1] = quaternion.identity.Erase64();
            mixed[2] = transform;
            mixed[0].AsPrefixRef<float3>().x += 5;

            Bytes64 offsets = default;
            offsets.Write(1, in position);
            offsets.Write(37, new double3(31, 32, 33));
            var existing = float4x4.identity;
            rows[0].WriteTo(ref existing, 16);
            Bytes12 column = default;
            column.ReadFrom(in existing, 16);
            return offsets.Read<float3>(1).y == 7 && offsets.Read<double3>(37).z == 33 &&
                   column == rows[0] && existing.c0.x == 1 && existing.c1.y == 7 && existing.c3.w == 1 &&
                   mixed[0].AsPrefix<float3>().x == 6 && mixed[1].AsPrefix<quaternion>().value.w == 1 &&
                   mixed[2].As<float4x4>().c0.x == 1 &&
                   rows[0].As<float3>().y == 7 && mask.As<bool3>().z && uv.As<float2>().y == 4 &&
                   (float)halves.As<half4>().w == 1f && rotation.As<float4>().w == 1f &&
                   point.As<double3>().z == 7 && pose.As<RigidTransform>().pos.y == 7 &&
                   matrix.As<float3x3>().c1.y == 1f && transform.As<float4x4>().c3.w == 1f;
        }
    }
}
