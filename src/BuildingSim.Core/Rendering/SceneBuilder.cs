using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;

namespace BuildingSim.Core.Rendering;

/// <summary>建物・地面・周辺建物を1つの描画用メッシュにまとめる。</summary>
public static class SceneBuilder
{
    public static Mesh Ground(double halfSize, double gridStep, BuildingParameters? site = null)
    {
        var m = new Mesh();
        double s = halfSize;
        m.AddQuad(new(-s, -s, 0), new(s, -s, 0), new(s, s, 0), new(-s, s, 0), Catalog.GroundColor, SurfaceKind.Ground);
        for (double v = -Math.Floor(s / gridStep) * gridStep; v <= s + 1e-9; v += gridStep)
        {
            m.AddEdge(new(v, -s, 0), new(v, s, 0), EdgeKind.Grid);
            m.AddEdge(new(-s, v, 0), new(s, v, 0), EdgeKind.Grid);
        }
        if (site != null)
        {
            double w = site.SiteWidth / 2, d = site.SiteDepth / 2, z = 0.03;
            m.AddLoop(new Vec3[] { new(-w, -d, z), new(w, -d, z), new(w, d, z), new(-w, d, z) }, EdgeKind.FloorLine);
        }
        return m;
    }

    /// <summary>周辺建物を押し出して立体にする。計画建物に重なるもの (建替え前の既存建物など) は除外。</summary>
    public static Mesh Neighbors(IEnumerable<NeighborBuilding> list, BuildingModel? model, out int excluded)
    {
        var m = new Mesh();
        excluded = 0;
        foreach (var nb in list)
        {
            if (model != null && OverlapsSite(nb, model)) { excluded++; continue; }
            var fp = nb.Footprint.ToList();
            if (Polygon2.SignedArea(fp) < 0) fp.Reverse();
            double h = nb.Height;
            for (int i = 0; i < fp.Count; i++)
            {
                var a = fp[i]; var b = fp[(i + 1) % fp.Count];
                m.AddQuad(a.At(0), b.At(0), b.At(h), a.At(h), Catalog.NeighborColor, SurfaceKind.Neighbor);
                m.AddEdge(a.At(0), a.At(h));
            }
            foreach (var (A, B, C) in Polygon2.Triangulate(fp))
                m.AddTri(fp[A].At(h), fp[B].At(h), fp[C].At(h), Catalog.NeighborColor, SurfaceKind.Neighbor);
            m.AddLoop(fp.Select(v => v.At(h)).ToList());
        }
        return m;
    }

    /// <summary>計画建物と重なる (= 建替え前の既存建物とみなして除外する) か。</summary>
    public static bool OverlapsSite(NeighborBuilding nb, BuildingModel model)
    {
        var a = nb.Footprint; var b = model.WorldRings[0];
        return a.Any(p => Polygon2.Contains(b, p)) || b.Any(p => Polygon2.Contains(a, p)) || Polygon2.Contains(a, new Vec2(0, 0));
    }

    public static Mesh Compose(Mesh building, Mesh? neighbors, Mesh? ground)
    {
        var m = new Mesh();
        if (ground != null) m.Append(ground);
        m.Append(building);
        if (neighbors != null) m.Append(neighbors);
        return m;
    }
}

/// <summary>数値 → 色 (ヒートマップ)。</summary>
public static class ColorMaps
{
    static readonly (double T, int R, int G, int B)[] Stops =
    {
        (0.00, 0x30, 0x3C, 0x9C),
        (0.20, 0x2C, 0x7F, 0xD8),
        (0.40, 0x3F, 0xB8, 0xAF),
        (0.60, 0xB5, 0xD6, 0x4A),
        (0.80, 0xF5, 0xA6, 0x23),
        (1.00, 0xD7, 0x30, 0x27),
    };

    /// <summary>0〜1 を 青→緑→黄→赤 に対応させる。</summary>
    public static uint Heat(double t)
    {
        if (double.IsNaN(t)) return 0xFF808080;
        t = Math.Clamp(t, 0, 1);
        for (int i = 1; i < Stops.Length; i++)
        {
            if (t > Stops[i].T) continue;
            var a = Stops[i - 1]; var b = Stops[i];
            double u = (t - a.T) / (b.T - a.T);
            return SoftwareRenderer.Rgb((int)(a.R + (b.R - a.R) * u), (int)(a.G + (b.G - a.G) * u), (int)(a.B + (b.B - a.B) * u));
        }
        return SoftwareRenderer.Rgb(Stops[^1].R, Stops[^1].G, Stops[^1].B);
    }
}
