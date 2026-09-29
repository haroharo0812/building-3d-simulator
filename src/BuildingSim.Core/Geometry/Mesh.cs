namespace BuildingSim.Core.Geometry;

/// <summary>面の種類。描画色・書き出し時のマテリアル・シミュレーション対象の判定に使う。</summary>
public enum SurfaceKind
{
    Wall,
    Window,
    Roof,
    Slab,
    Eave,
    Ground,
    Neighbor,
}

/// <summary>三角形1枚。法線は外向き (A→B→C が外から見て反時計回り)。</summary>
public readonly record struct Tri(Vec3 A, Vec3 B, Vec3 C, uint Color, SurfaceKind Kind, int CellId = -1)
{
    public Vec3 Normal => (B - A).Cross(C - A).Normalized();
    public double Area => (B - A).Cross(C - A).Length / 2;
}

/// <summary>CAD 風の線 (外形線・窓枠・階の区切り)。</summary>
public readonly record struct Edge(Vec3 A, Vec3 B, EdgeKind Kind = EdgeKind.Outline);

public enum EdgeKind { Outline, Window, FloorLine, Grid }

/// <summary>三角形と線の集合。</summary>
public sealed class Mesh
{
    public List<Tri> Tris { get; } = new();
    public List<Edge> Edges { get; } = new();

    public void AddTri(Vec3 a, Vec3 b, Vec3 c, uint color, SurfaceKind kind, int cell = -1)
    {
        if ((b - a).Cross(c - a).Length < 1e-10) return; // 面積ゼロは捨てる
        Tris.Add(new Tri(a, b, c, color, kind, cell));
    }

    /// <summary>四角形 (a,b,c,d は外から見て反時計回り) を2枚の三角形で追加する。</summary>
    public void AddQuad(Vec3 a, Vec3 b, Vec3 c, Vec3 d, uint color, SurfaceKind kind, int cell = -1)
    {
        AddTri(a, b, c, color, kind, cell);
        AddTri(a, c, d, color, kind, cell);
    }

    public void AddEdge(Vec3 a, Vec3 b, EdgeKind kind = EdgeKind.Outline) => Edges.Add(new Edge(a, b, kind));

    public void AddLoop(IReadOnlyList<Vec3> pts, EdgeKind kind = EdgeKind.Outline)
    {
        for (int i = 0; i < pts.Count; i++) AddEdge(pts[i], pts[(i + 1) % pts.Count], kind);
    }

    public void Append(Mesh other)
    {
        Tris.AddRange(other.Tris);
        Edges.AddRange(other.Edges);
    }

    /// <summary>全頂点に変換を掛けた新しいメッシュを返す (地震時の変形図などに使う)。</summary>
    public Mesh Transform(Func<Vec3, Vec3> f)
    {
        var m = new Mesh();
        foreach (var t in Tris) m.Tris.Add(t with { A = f(t.A), B = f(t.B), C = f(t.C) });
        foreach (var e in Edges) m.Edges.Add(e with { A = f(e.A), B = f(e.B) });
        return m;
    }

    public (Vec3 Min, Vec3 Max) Bounds()
    {
        if (Tris.Count == 0) return (Vec3.Zero, Vec3.Zero);
        double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue;
        double x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
        foreach (var t in Tris)
            foreach (var p in new[] { t.A, t.B, t.C })
            {
                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
                x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
            }
        return (new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
    }

    /// <summary>閉じた立体の体積 (発散定理)。検証用。</summary>
    public double SignedVolume(Func<Tri, bool>? filter = null)
    {
        double v = 0;
        foreach (var t in Tris)
        {
            if (filter != null && !filter(t)) continue;
            v += t.A.Dot(t.B.Cross(t.C)) / 6;
        }
        return v;
    }
}
