using System.Numerics;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

// The XXL slot's socket, built the way the game builds its own: every size is two sockets of the previous size joined by a bar.
// Both halves and the bar come from the vanilla XL socket (Socket_T4), so shape, connectors and material match the game's.
// Units and axes are the slot's (808 x 768, +Z points away from the backpack or platform). The back is at Z = 0.
static class SocketMesh
{
    public const string Name = "SM_AstroCoreXXLSocket";
    const string Folder = "/Game/AstroCore/Slots/", VanillaFolder = "/Game/Models/Sockets/", Vanilla = "Socket_T4";
    const float HalfY = 192f;      // centre of each XL half
    const float BarEnd = 167f;     // the bar runs into the raised rim of both halves
    const float Back = 7.8f;       // the vanilla mesh is centred on Z

    record struct Vertex(Vector3 P, Vector4 Tangent, Vector4 Normal, uint Uv);

    static (List<Vertex>, List<ushort>) Build(Vertex[] src, ushort[] idx)
    {
        var v = new List<Vertex>();
        var tris = new List<ushort>();
        foreach (float y in new[] { HalfY, -HalfY })
        {
            int first = v.Count;
            // yaw 90, like the vanilla XL slot places it
            v.AddRange(src.Select(s => new Vertex(new(-s.P.Y, s.P.X + y, s.P.Z + Back), Turn(s.Tangent), Turn(s.Normal), s.Uv)));
            tris.AddRange(idx.Select(i => checked((ushort)(first + i))));
        }
        // The bar: the triangles of the vanilla centre bar are the only ones that cross Y = 0
        int bar = 0;
        for (int t = 0; t < idx.Length; t += 3)
        {
            var tri = new[] { src[idx[t]], src[idx[t + 1]], src[idx[t + 2]] };
            if (!(tri.Any(s => s.P.Y > 0) && tri.Any(s => s.P.Y < 0))) continue;
            foreach (Vertex s in tri)
            {
                tris.Add(checked((ushort)v.Count));
                v.Add(s with { P = new(s.P.X, Math.Sign(s.P.Y) * BarEnd, s.P.Z + Back) });
            }
            bar++;
        }
        if (bar != 52) throw new Exception($"Unexpected XL socket: {bar} bar triangles");
        return (v, tris);
        static Vector4 Turn(Vector4 n) => new(-n.Y, n.X, n.Z, n.W);
    }

    public static void Write(string vanillaMesh, string outPath)
    {
        var asset = new UAsset(vanillaMesh, EngineVersion.VER_UE4_27);
        NormalExport mesh = asset.Exports.OfType<NormalExport>().Single(e => e.ObjectName.ToString() == Vanilla);
        byte[] x = mesh.Extras;
        int I(int o) => BitConverter.ToInt32(x, o);
        void Expect(bool ok, string what) { if (!ok) throw new Exception("Unexpected mesh layout: " + what); }

        // Vertex positions, then flags, tangents, UVs, (no) colours and two index buffers (normal and depth-only)
        int pos = Enumerable.Range(0, x.Length - 16).First(o => I(o) == 12 && I(o + 8) == 12 && I(o + 4) == I(o + 12) && I(o + 4) > 50);
        int nv = I(pos + 4), section = pos - 2 - 12 - 36;
        int info = pos + 16 + 12 * nv + 2, tan = info + 16 + 8, uv = tan + 8 * nv + 8, end = uv + 4 * nv + 10;
        Expect(I(info) == 1 && I(info + 4) == nv && I(info + 8) == 0 && I(info + 12) == 0, "one half-float UV set, 8-bit tangents");
        Expect(I(tan - 8) == 8 && I(tan - 4) == nv && I(uv - 8) == 4 && I(uv - 4) == nv && I(end - 4) == 0, "vertex buffers");
        var src = Enumerable.Range(0, nv).Select(i => new Vertex(
            new(BitConverter.ToSingle(x, pos + 16 + 12 * i), BitConverter.ToSingle(x, pos + 20 + 12 * i), BitConverter.ToSingle(x, pos + 24 + 12 * i)),
            Unpack(tan + 8 * i), Unpack(tan + 8 * i + 4), BitConverter.ToUInt32(x, uv + 4 * i))).ToArray();
        Vector4 Unpack(int o) => new((sbyte)x[o], (sbyte)x[o + 1], (sbyte)x[o + 2], (sbyte)x[o + 3]);
        Expect(I(end) == 0 && I(end + 4) == 1 && I(end + 8) == 6 * I(section + 8), "index buffer");
        var idx = Enumerable.Range(0, I(end + 8) / 2).Select(i => BitConverter.ToUInt16(x, end + 12 + 2 * i)).ToArray();
        byte[] beforeIndices = x[(end - 10)..end];
        for (int k = 0; k < 2; k++) end += 12 + I(end + 8) + 4;
        int sizes = end + 24, bounds = sizes + 12 + 7; // after two empty area samplers; then buffer sizes, LOD count and distance field
        Expect(I(section) == 0 && I(section + 4) == 0 && I(section + 12) == 0 && I(section + 16) == nv - 1 && I(section - 4) == 1, "section");
        Expect(I(sizes + 4) == idx.Length * 2, "depth-only index buffer size");
        Expect(Math.Abs(BitConverter.ToSingle(x, bounds + 16) - 387.1f) < 0.1f, "bounds");

        var (v, tris) = Build(src, idx);
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        void Pack(Vector4 n) { foreach (float f in new[] { n.X, n.Y, n.Z, n.W }) w.Write((sbyte)Math.Clamp(f, -128, 127)); }
        int count = v.Count;
        w.Write(12); w.Write(count); w.Write(12); w.Write(count);
        foreach (Vertex p in v) { w.Write(p.P.X); w.Write(p.P.Y); w.Write(p.P.Z); }
        w.Write(x, info - 2, 2); w.Write(1); w.Write(count); w.Write(0); w.Write(0);
        w.Write(8); w.Write(count);
        foreach (Vertex p in v) { Pack(p.Tangent); Pack(p.Normal); }
        w.Write(4); w.Write(count);
        foreach (Vertex p in v) w.Write(p.Uv);
        w.Write(beforeIndices);
        byte[] indexBytes = tris.SelectMany(BitConverter.GetBytes).ToArray();
        for (int k = 0; k < 2; k++) { w.Write(0); w.Write(1); w.Write(indexBytes.Length); w.Write(indexBytes); w.Write(0); }

        Vector3 lo = v.Select(p => p.P).Aggregate(Vector3.Min), hi = v.Select(p => p.P).Aggregate(Vector3.Max), origin = (lo + hi) / 2, extent = (hi - lo) / 2;
        float radius = v.Max(p => (p.P - origin).Length());
        byte[] head = x[..pos], tail = x[end..];
        BitConverter.GetBytes(tris.Count / 3).CopyTo(head, section + 8);
        BitConverter.GetBytes(count - 1).CopyTo(head, section + 16);
        BitConverter.GetBytes(count * (12 + 8 + 4) + 2 * indexBytes.Length).CopyTo(tail, sizes - end);
        BitConverter.GetBytes(indexBytes.Length).CopyTo(tail, sizes - end + 4);
        float[] b = { origin.X, origin.Y, origin.Z, extent.X, extent.Y, extent.Z, radius };
        for (int k = 0; k < 7; k++) BitConverter.GetBytes(b[k]).CopyTo(tail, bounds - end + 4 * k);
        Expect(BitConverter.ToInt32(x, sizes) == nv * 24 + 2 * 2 * idx.Length, "buffer size");
        mesh.Extras = head.Concat(ms.ToArray()).Concat(tail).ToArray();

        var ext = mesh.Data.OfType<StructPropertyData>().Single(p => p.Name.ToString() == "ExtendedBounds");
        VectorPropertyData V(string n) => ext.Value.OfType<StructPropertyData>().Single(p => p.Name.ToString() == n).Value.OfType<VectorPropertyData>().Single();
        V("Origin").Value = new FVector(origin.X, origin.Y, origin.Z);
        V("BoxExtent").Value = new FVector(extent.X, extent.Y, extent.Z);
        ext.Value.OfType<FloatPropertyData>().Single(p => p.Name.ToString() == "SphereRadius").Value = radius;

        asset.FolderName = FString.FromString(Folder + Name);
        var names = asset.GetNameMapIndexList();
        for (int i = 0; i < names.Count; i++)
        {
            if (names[i].Value == VanillaFolder + Vanilla) asset.SetNameReference(i, FString.FromString(Folder + Name));
            else if (names[i].Value == Vanilla) asset.SetNameReference(i, FString.FromString(Name));
        }
        asset.Write(outPath);
        Console.WriteLine($"Wrote {outPath} ({count} vertices, {tris.Count / 3} triangles, size {2 * extent.X:F0} x {2 * extent.Y:F0} x {2 * extent.Z:F1})");
    }
}
