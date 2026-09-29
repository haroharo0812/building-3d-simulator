using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.Rendering;

/// <summary>
/// 太陽方向からの平行投影で「一番手前の面までの距離」を記録した深度画像。
/// 任意の点について、太陽との間に遮るものがあるか (= 影か) を高速に判定する。
/// </summary>
public sealed class ShadowMap
{
    readonly Vec3 fwd, right, up;
    readonly double u0, v0, texel;
    readonly int n;
    readonly float[] depth;

    public int Resolution => n;
    /// <summary>1画素の大きさ (m)。影の判定の「ずらし量」の目安にする。</summary>
    public double Texel => texel;

    ShadowMap(Vec3 sunDir, double u0, double v0, double texel, int n)
    {
        fwd = (-sunDir).Normalized();
        var r = fwd.Cross(Vec3.UnitZ);
        if (r.Length < 1e-6) r = new Vec3(1, 0, 0);
        right = r.Normalized();
        up = right.Cross(fwd).Normalized();
        this.u0 = u0; this.v0 = v0; this.texel = texel; this.n = n;
        depth = new float[n * n];
        Array.Fill(depth, float.MaxValue);
    }

    /// <param name="sunDir">地点から太陽へ向かう単位ベクトル</param>
    /// <param name="min">影を判定したい範囲 (受ける側も含めた範囲) の最小点</param>
    public static ShadowMap Build(IEnumerable<Tri> casters, Vec3 sunDir, Vec3 min, Vec3 max, int resolution)
    {
        // 範囲の8隅を光の座標へ投影して、画像がカバーすべき範囲を決める
        var probe = new ShadowMap(sunDir, 0, 0, 1, 1);
        double uMin = double.MaxValue, uMax = double.MinValue, vMin = double.MaxValue, vMax = double.MinValue;
        for (int i = 0; i < 8; i++)
        {
            var c = new Vec3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
            double u = c.Dot(probe.right), v = c.Dot(probe.up);
            uMin = Math.Min(uMin, u); uMax = Math.Max(uMax, u); vMin = Math.Min(vMin, v); vMax = Math.Max(vMax, v);
        }
        double size = Math.Max(uMax - uMin, vMax - vMin) + 2;
        var map = new ShadowMap(sunDir, uMin - 1, vMin - 1, size / resolution, resolution);
        foreach (var t in casters) map.Rasterize(t);
        return map;
    }

    void Rasterize(Tri t)
    {
        Span<double> px = stackalloc double[3], py = stackalloc double[3], pd = stackalloc double[3];
        Vec3[] v = { t.A, t.B, t.C };
        for (int i = 0; i < 3; i++)
        {
            px[i] = (v[i].Dot(right) - u0) / texel;
            py[i] = (v[i].Dot(up) - v0) / texel;
            pd[i] = v[i].Dot(fwd);
        }
        double area = (px[1] - px[0]) * (py[2] - py[0]) - (px[2] - px[0]) * (py[1] - py[0]);
        if (Math.Abs(area) < 1e-9) return;
        int xs = Math.Max(0, (int)Math.Floor(Math.Min(px[0], Math.Min(px[1], px[2]))));
        int xe = Math.Min(n - 1, (int)Math.Ceiling(Math.Max(px[0], Math.Max(px[1], px[2]))));
        int ys = Math.Max(0, (int)Math.Floor(Math.Min(py[0], Math.Min(py[1], py[2]))));
        int ye = Math.Min(n - 1, (int)Math.Ceiling(Math.Max(py[0], Math.Max(py[1], py[2]))));
        double inv = 1 / area;
        for (int y = ys; y <= ye; y++)
        {
            double cy = y + 0.5;
            for (int x = xs; x <= xe; x++)
            {
                double cx = x + 0.5;
                double w0 = ((px[1] - cx) * (py[2] - cy) - (px[2] - cx) * (py[1] - cy)) * inv;
                double w1 = ((px[2] - cx) * (py[0] - cy) - (px[0] - cx) * (py[2] - cy)) * inv;
                double w2 = 1 - w0 - w1;
                // 薄い面の取りこぼしを防ぐため、境界を少しだけ広げる
                const double tol = -0.02;
                if (w0 < tol || w1 < tol || w2 < tol) continue;
                float d = (float)(w0 * pd[0] + w1 * pd[1] + w2 * pd[2]);
                int k = y * n + x;
                if (d < depth[k]) depth[k] = d;
            }
        }
    }

    /// <summary>点 p に日が当たっていれば true。</summary>
    public bool IsLit(Vec3 p, double bias = 0.08)
    {
        int x = (int)((p.Dot(right) - u0) / texel), y = (int)((p.Dot(up) - v0) / texel);
        if (x < 0 || y < 0 || x >= n || y >= n) return true;
        return p.Dot(fwd) - bias <= depth[y * n + x];
    }
}
