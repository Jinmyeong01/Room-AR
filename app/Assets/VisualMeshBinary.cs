using System;
using System.IO;

// RMV1: little-endian magic, vertex count, triangle count, XYZ float32, uint32 indices.
// Coordinates are metres, Unity Y-up, +Z depth. This is visual geometry only.
public sealed class VisualMeshBinary
{
    public readonly float[] Coordinates;
    public readonly int[] Indices;
    public int VertexCount => Coordinates.Length / 3;
    VisualMeshBinary(float[] coordinates, int[] indices) { Coordinates = coordinates; Indices = indices; }

    public static VisualMeshBinary Read(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 12) throw new InvalidDataException("Missing RMV1 header");
        using (var reader = new BinaryReader(new MemoryStream(bytes, false))) {
            if (reader.ReadUInt32() != 0x31564D52) throw new InvalidDataException("Unknown visual mesh format");
            uint vertices = reader.ReadUInt32(), triangles = reader.ReadUInt32();
            if (vertices < 3 || vertices > 500000 || triangles < 1 || triangles > 1000000 ||
                12L + vertices * 12L + triangles * 12L != bytes.LongLength)
                throw new InvalidDataException("Invalid mesh counts or length");
            var xyz = new float[(int)vertices * 3];
            var min = new[] { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity };
            var max = new[] { float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity };
            for (int i = 0; i < xyz.Length; i++) {
                float v = reader.ReadSingle();
                if (float.IsNaN(v) || float.IsInfinity(v) || Math.Abs(v) > 100)
                    throw new InvalidDataException("Invalid vertex coordinate");
                xyz[i] = v; min[i % 3] = Math.Min(min[i % 3], v); max[i % 3] = Math.Max(max[i % 3], v);
            }
            for (int axis = 0; axis < 3; axis++)
                if (max[axis] - min[axis] < .00001f) throw new InvalidDataException("Flat or empty furniture mesh");
            var indices = new int[(int)triangles * 3];
            for (int i = 0; i < indices.Length; i++) {
                uint index = reader.ReadUInt32();
                if (index >= vertices) throw new InvalidDataException("Triangle index outside vertex buffer");
                indices[i] = (int)index;
            }
            return new VisualMeshBinary(xyz, indices);
        }
    }
}
