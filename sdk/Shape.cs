using System.Numerics;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace AstroCore;

/// <summary>The colours of the game's own machines. The ones that start with Glow shine in the dark.</summary>
public enum Paint { White, LightGray, Gray, DarkGray, Black, Red, Orange, Yellow, Green, Blue, GlowRed, GlowGreen, GlowYellow, GlowOrange, GlowCyan, GlowPurple, GlowWhite }

/// <summary>A 3D model made in code, in centimetres: X forward, Y right, Z up. Edges flatter than 40 degrees look round.</summary>
public sealed class Shape
{
    readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, Paint Paint, int Part);
    public readonly record struct Corner(Vector3 P, Vector3 N, Paint Paint);
    readonly List<Face> faces = new();
    int parts;
    public int Triangles => faces.Count;

    /// <summary>Where a colour is in the game's palette texture (512 x 512).</summary>
    public static Vector2 Uv(Paint p) => (p switch
    {
        Paint.White => new Vector2(352, 490), Paint.LightGray => new(288, 90), Paint.Gray => new(352, 90), Paint.DarkGray => new(416, 90), Paint.Black => new(32, 224),
        Paint.Red => new(32, 490), Paint.Orange => new(96, 490), Paint.Yellow => new(160, 490), Paint.Green => new(224, 490), Paint.Blue => new(288, 490),
        Paint.GlowRed => new(32, 360), Paint.GlowGreen => new(96, 360), Paint.GlowYellow => new(160, 360), Paint.GlowOrange => new(224, 360),
        Paint.GlowCyan => new(288, 360), Paint.GlowPurple => new(352, 360), _ => new(416, 360),
    }) / 512;

    /// <summary>A closed body through several outlines with the same number of points. The colour is chosen per outline and point.</summary>
    public Shape Loft(IReadOnlyList<Vector3[]> rings, Func<int, int, Paint> paint, bool loop = false)
    {
        int n = rings[0].Length, part = parts++, count = rings.Count;
        if (count < 2 || rings.Any(r => r.Length != n)) throw new ModException("A loft needs at least two outlines with the same number of points.");
        var made = new List<Face>();
        void Add(Vector3 a, Vector3 b, Vector3 c, Paint p) { if (Vector3.Cross(b - a, c - a).Length() > 1e-5f) made.Add(new(a, b, c, p, part)); }
        for (int r = 0; r < (loop ? count : count - 1); r++)
            for (int i = 0; i < n; i++)
            {
                Vector3[] p = rings[r], q = rings[(r + 1) % count];
                int j = (i + 1) % n;
                Add(p[i], p[j], q[j], paint(r, i)); Add(p[i], q[j], q[i], paint(r, i));
            }
        if (!loop)
            foreach (int r in new[] { 0, count - 1 })
            {
                Vector3 mid = rings[r].Aggregate((a, b) => a + b) / n;
                for (int i = 0; i < n; i++)
                    if (r == 0) Add(mid, rings[r][(i + 1) % n], rings[r][i], paint(r, i)); else Add(mid, rings[r][i], rings[r][(i + 1) % n], paint(r - 1, i));
            }
        // Everything is closed, so the volume tells which side is out
        if (made.Sum(f => (double)Vector3.Dot(f.A, Vector3.Cross(f.B, f.C))) < 0) for (int i = 0; i < made.Count; i++) made[i] = made[i] with { B = made[i].C, C = made[i].B };
        faces.AddRange(made);
        return this;
    }

    /// <summary>A round body along an axis, given as (distance along the axis, radius) from one end to the other.</summary>
    public Shape Turned(Vector3 start, Vector3 axis, Paint paint, int sides, params (float At, float Radius)[] profile) => Turned(start, axis, _ => paint, sides, profile);
    public Shape Turned(Vector3 start, Vector3 axis, Func<int, Paint> paint, int sides, params (float At, float Radius)[] profile)
    {
        axis = Vector3.Normalize(axis);
        Vector3 u = Vector3.Normalize(Vector3.Cross(axis, Math.Abs(axis.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX)), v = Vector3.Cross(axis, u);
        return Loft(profile.Select(p => Enumerable.Range(0, sides).Select(i =>
        {
            float a = MathF.Tau * i / sides;
            return start + axis * p.At + (u * MathF.Cos(a) + v * MathF.Sin(a)) * p.Radius;
        }).ToArray()).ToList(), (r, _) => paint(r));
    }

    /// <summary>A box with rounded corners and bevelled edges. "Thin" is the axis it is flat along: 0 = X, 1 = Y, 2 = Z.</summary>
    public Shape Plate(Vector3 centre, Vector3 size, float corner, float bevel, int thin, Paint paint)
    {
        int a = (thin + 1) % 3, b = (thin + 2) % 3;
        Vector3[] Ring(float t, float shrink) => Enumerable.Range(0, 4).SelectMany(q => Enumerable.Range(0, 5).Select(k =>
        {
            float angle = (q + k / 4f) * MathF.PI / 2, r = Math.Max(corner - shrink, 0.01f);
            float ca = MathF.Cos(angle), sa = MathF.Sin(angle), sx = q is 0 or 3 ? 1 : -1, sy = q < 2 ? 1 : -1;
            var p = new float[3];
            p[a] = centre[a] + sx * (size[a] / 2 - corner) + ca * r; p[b] = centre[b] + sy * (size[b] / 2 - corner) + sa * r; p[thin] = centre[thin] + t;
            return new Vector3(p[0], p[1], p[2]);
        })).ToArray();
        float h = size[thin] / 2;
        return Loft([Ring(-h, bevel), Ring(-h + bevel, 0), Ring(h - bevel, 0), Ring(h, bevel)], (_, _) => paint);
    }

    /// <summary>Another shape as part of this one, resized and then moved.</summary>
    public Shape Add(Shape other, float scale, Vector3 move)
    {
        foreach (Face f in other.faces) faces.Add(new(f.A * scale + move, f.B * scale + move, f.C * scale + move, f.Paint, parts + f.Part));
        parts += other.parts;
        return this;
    }

    /// <summary>The corners with their smooth or sharp normals, and three numbers for every triangle.</summary>
    public (List<Corner> Corners, List<ushort> Triangles) Build()
    {
        static (int, int, int, int) Key(Vector3 p, int part) => ((int)MathF.Round(p.X * 500), (int)MathF.Round(p.Y * 500), (int)MathF.Round(p.Z * 500), part);
        var normals = faces.Select(f => Vector3.Cross(f.B - f.A, f.C - f.A)).ToArray();
        var around = new Dictionary<(int, int, int, int), List<int>>();
        for (int i = 0; i < faces.Count; i++)
            foreach (Vector3 p in new[] { faces[i].A, faces[i].B, faces[i].C })
                (around.TryGetValue(Key(p, faces[i].Part), out var l) ? l : around[Key(p, faces[i].Part)] = new()).Add(i);
        var corners = new List<Corner>(); var index = new Dictionary<((int, int, int, int), (int, int, int), Paint), ushort>(); var tris = new List<ushort>();
        for (int i = 0; i < faces.Count; i++)
        {
            Vector3 mine = Vector3.Normalize(normals[i]);
            foreach (Vector3 p in new[] { faces[i].A, faces[i].C, faces[i].B }) // the game's triangles run clockwise
            {
                Vector3 n = Vector3.Normalize(around[Key(p, faces[i].Part)].Where(k => Vector3.Dot(Vector3.Normalize(normals[k]), mine) > 0.766f).Aggregate(Vector3.Zero, (s, k) => s + normals[k]));
                var key = (Key(p, faces[i].Part), ((int)MathF.Round(n.X * 100), (int)MathF.Round(n.Y * 100), (int)MathF.Round(n.Z * 100)), faces[i].Paint);
                if (!index.TryGetValue(key, out ushort at)) { index[key] = at = checked((ushort)corners.Count); corners.Add(new(p, n, faces[i].Paint)); }
                tris.Add(at);
            }
        }
        return (corners, tris);
    }

    // Puts the shape into one of the game's own model files, which also gives it the collision of that model.
    internal void Save(string template, string oldPackage, string path, string material, string stage)
    {
        string old = oldPackage[(oldPackage.LastIndexOf('/') + 1)..], name = path[(path.LastIndexOf('/') + 1)..];
        var asset = new UAsset(template, EngineVersion.VER_UE4_27);
        var mesh = asset.Exports.OfType<NormalExport>().Single(e => e.ObjectName.ToString() == old);
        byte[] x = mesh.Extras;
        int I(int o) => BitConverter.ToInt32(x, o);
        void Expect(bool ok, string what) { if (!ok) throw new ModException("The game's model file has changed: " + what); }

        // Positions, then flags, tangents, UVs, (no) colours and two index buffers (normal and depth-only)
        int pos = Enumerable.Range(0, x.Length - 16).First(o => I(o) == 12 && I(o + 8) == 12 && I(o + 4) == I(o + 12) && I(o + 4) > 50);
        int nv = I(pos + 4), section = pos - 50, info = pos + 18 + 12 * nv, tan = info + 24, uv = tan + 8 * nv + 8, sets = I(info), end = uv + 4 * nv * sets + 10;
        Expect(sets is 1 or 2 && I(section - 4) == 1 && I(info + 4) == nv && I(info + 8) == 0 && I(info + 12) == 0 && I(tan - 8) == 8 && I(uv - 8) == 4 && I(uv - 4) == nv * sets && I(end - 4) == 0, "corners");
        int oldIndexBytes = I(end + 8);
        Expect(I(end + 4) == 1 && oldIndexBytes == 6 * I(section + 8) && I(section + 16) == nv - 1, "triangles");
        byte[] beforeIndices = x[(end - 10)..end];
        for (int k = 0; k < 2; k++) end += 16 + I(end + 8);
        int sizes = end + 24, bounds = sizes + 19;
        Expect(I(sizes) == nv * (20 + 4 * sets) + 2 * oldIndexBytes && I(sizes + 4) == oldIndexBytes, "size");
        var ext = mesh.Data.OfType<StructPropertyData>().Single(p => p.Name.ToString() == "ExtendedBounds");
        VectorPropertyData Vec(string n) => ext.Value.OfType<StructPropertyData>().Single(p => p.Name.ToString() == n).Value.OfType<VectorPropertyData>().Single();
        Expect(Math.Abs(BitConverter.ToSingle(x, bounds + 16) - (float)Vec("BoxExtent").Value.Y) < 0.1f, "bounds");

        var (v, tris) = Build();
        var ms = new MemoryStream(); var w = new BinaryWriter(ms); int count = v.Count;
        void Pack(Vector3 n) { w.Write((sbyte)MathF.Round(n.X * 127)); w.Write((sbyte)MathF.Round(n.Y * 127)); w.Write((sbyte)MathF.Round(n.Z * 127)); w.Write((sbyte)127); }
        w.Write(12); w.Write(count); w.Write(12); w.Write(count);
        foreach (Corner c in v) { w.Write(c.P.X); w.Write(c.P.Y); w.Write(c.P.Z); }
        w.Write(x, info - 2, 2); w.Write(sets); w.Write(count); w.Write(0); w.Write(0); w.Write(8); w.Write(count);
        foreach (Corner c in v) { Pack(Vector3.Normalize(Vector3.Cross(c.N, Math.Abs(c.N.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX))); Pack(c.N); }
        w.Write(4); w.Write(count * sets);
        foreach (Corner c in v) for (int k = 0; k < sets; k++) { Vector2 t = Uv(c.Paint); w.Write((Half)t.X); w.Write((Half)t.Y); }
        w.Write(beforeIndices);
        byte[] index = tris.SelectMany(BitConverter.GetBytes).ToArray();
        for (int k = 0; k < 2; k++) { w.Write(0); w.Write(1); w.Write(index.Length); w.Write(index); w.Write(0); }

        Vector3 lo = v.Select(c => c.P).Aggregate(Vector3.Min), hi = v.Select(c => c.P).Aggregate(Vector3.Max), mid = (lo + hi) / 2, half = (hi - lo) / 2;
        float radius = v.Max(c => (c.P - mid).Length());
        byte[] head = x[..pos], tail = x[end..];
        BitConverter.GetBytes(tris.Count / 3).CopyTo(head, section + 8);
        BitConverter.GetBytes(count - 1).CopyTo(head, section + 16);
        BitConverter.GetBytes(count * (20 + 4 * sets) + 2 * index.Length).CopyTo(tail, sizes - end);
        BitConverter.GetBytes(index.Length).CopyTo(tail, sizes - end + 4);
        float[] b = [mid.X, mid.Y, mid.Z, half.X, half.Y, half.Z, radius];
        for (int k = 0; k < 7; k++) BitConverter.GetBytes(b[k]).CopyTo(tail, bounds - end + 4 * k);
        mesh.Extras = [.. head, .. ms.ToArray(), .. tail];

        Vec("Origin").Value = new FVector(mid.X, mid.Y, mid.Z); Vec("BoxExtent").Value = new FVector(half.X, half.Y, half.Z);
        ext.Value.OfType<FloatPropertyData>().Single(p => p.Name.ToString() == "SphereRadius").Value = radius;

        Import look = asset.Imports.Single(i => i.ClassName.ToString() is "Material" or "MaterialInstanceConstant");
        look.ClassName = FName.FromString(asset, "Material");
        look.ObjectName = FName.FromString(asset, material[(material.LastIndexOf('/') + 1)..]);
        asset.Imports[-look.OuterIndex.Index - 1].ObjectName = FName.FromString(asset, material);
        asset.FolderName = FString.FromString(path);
        asset.PackageGuid = Guid.NewGuid();
        var names = asset.GetNameMapIndexList();
        for (int i = 0; i < names.Count; i++)
        {
            string s = names[i].Value;
            if (s == oldPackage) asset.SetNameReference(i, FString.FromString(path));
            else if (s == old) asset.SetNameReference(i, FString.FromString(name));
        }
        string file = System.IO.Path.Combine(stage, "Astro/Content" + path["/Game".Length..] + ".uasset");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        asset.Write(file);
    }
}
