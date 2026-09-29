using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;

namespace BuildingSim.Core.Simulation;

public sealed class ShadowStudyOptions
{
    /// <summary>測定日 (既定は冬至)。</summary>
    public DateTime Date { get; set; } = new(2026, 12, 22);
    /// <summary>測定面の高さ (m)。日影規制では 1.5m / 4m / 6.5m が使われる。</summary>
    public double PlaneHeight { get; set; } = 4;
    public double StartHour { get; set; } = 8;
    public double EndHour { get; set; } = 16;
    public int StepMinutes { get; set; } = 10;
    /// <summary>true = 真太陽時 (日影規制の測り方)、false = 日本標準時。</summary>
    public bool TrueSolarTime { get; set; } = true;
    /// <summary>計算格子の大きさ (m)。0 なら自動。</summary>
    public double CellSize { get; set; }
    /// <summary>規制の目安 (5〜10m ライン, 10m超ライン) の時間。</summary>
    public (double Near, double Far) Limit { get; set; } = (4, 2.5);
}

public sealed class ShadowStudyResult
{
    public required ShadowStudyOptions Options { get; init; }
    public double X0 { get; init; }
    public double Y0 { get; init; }
    public double Cell { get; init; }
    public int Nx { get; init; }
    public int Ny { get; init; }
    /// <summary>日影時間 (時間)。[iy, ix]。</summary>
    public required double[,] Hours { get; init; }
    /// <summary>毎正時の影の範囲 (時刻線)。</summary>
    public List<(double Hour, bool[,] Mask, SunAngles Sun)> Hourly { get; } = new();
    public double MaxHoursNear { get; set; }
    public double MaxHoursFar { get; set; }
    public double MaxShadowLength { get; set; }
    public double ElapsedMs { get; set; }

    public Vec2 CellCenter(int ix, int iy) => new(X0 + (ix + 0.5) * Cell, Y0 + (iy + 0.5) * Cell);

    public bool PassesNear => MaxHoursNear <= Options.Limit.Near + 1e-9;
    public bool PassesFar => MaxHoursFar <= Options.Limit.Far + 1e-9;
}

/// <summary>
/// 日影図 (時刻別日影図・等時間日影図) の計算。
/// 各時刻に建物の三角形を太陽光線の方向へ測定面まで投影し、格子に塗って日影時間を積算する。
/// </summary>
public static class ShadowStudy
{
    public static ShadowStudyResult Run(BuildingModel model, ShadowStudyOptions o, IEnumerable<Tri>? extraCasters = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var p = model.Params;
        var casters = Casters(model).Concat(extraCasters ?? Enumerable.Empty<Tri>()).ToList();
        double top = casters.Count == 0 ? 0 : casters.Max(t => Math.Max(t.A.Z, Math.Max(t.B.Z, t.C.Z)));

        // 時刻ごとの太陽位置
        var suns = new List<(double Hour, SunAngles Sun)>();
        for (double m = o.StartHour * 60; m <= o.EndHour * 60 + 1e-6; m += o.StepMinutes)
            suns.Add((m / 60, SunAt(o, p, m / 60)));

        // 影の最大長さから計算範囲を決める
        double minAlt = suns.Where(s => s.Sun.AltitudeDeg > 0).Select(s => s.Sun.AltitudeDeg).DefaultIfEmpty(90).Min();
        double shadowLen = Math.Max(0, top - o.PlaneHeight) / Math.Tan(Math.Max(minAlt, 3) * Math.PI / 180);
        double radius = model.WorldRings[0].Max(v => v.Length);
        double half = Math.Min(shadowLen + radius + 5, 400);
        half = Math.Max(half, Math.Max(p.SiteWidth, p.SiteDepth) / 2 + 15);
        double cell = o.CellSize > 0 ? o.CellSize : Math.Max(0.25, half * 2 / 480);
        // 格子を原点に揃える (条件を変えて比べたとき、同じ点どうしで比べられるように)
        half = Math.Ceiling(half / cell) * cell;
        int n = (int)Math.Round(half * 2 / cell);

        var hours = new double[n, n];
        var res = new ShadowStudyResult
        {
            Options = o, X0 = -half, Y0 = -half, Cell = cell, Nx = n, Ny = n, Hours = hours, MaxShadowLength = shadowLen,
        };

        double stepH = o.StepMinutes / 60.0;
        // 積算は各区間の中央時刻で代表させる (8:00〜16:00 を 10分刻みなら 48 区間)
        var mids = new List<double>();
        for (double m = o.StartHour * 60 + o.StepMinutes / 2.0; m < o.EndHour * 60; m += o.StepMinutes) mids.Add(m / 60);
        bool[,]?[] masks = new bool[mids.Count][,];
        Parallel.For(0, mids.Count, i =>
        {
            var sun = SunAt(o, p, mids[i]);
            if (sun.AltitudeDeg > 0) masks[i] = Project(casters, sun, o.PlaneHeight, res);
        });
        foreach (var mask in masks)
        {
            if (mask == null) continue;
            for (int iy = 0; iy < n; iy++)
                for (int ix = 0; ix < n; ix++)
                    if (mask[iy, ix]) hours[iy, ix] += stepH;
        }
        // 毎正時の時刻日影線
        for (double h = Math.Ceiling(o.StartHour); h <= o.EndHour + 1e-9; h += 1)
        {
            var sun = SunAt(o, p, h);
            if (sun.AltitudeDeg <= 0) continue;
            res.Hourly.Add((h, Project(casters, sun, o.PlaneHeight, res), sun));
        }

        // 敷地境界から 5〜10m の範囲と 10m 超の範囲で最大日影時間を求める
        double sw2 = p.SiteWidth / 2, sd2 = p.SiteDepth / 2;
        for (int iy = 0; iy < n; iy++)
            for (int ix = 0; ix < n; ix++)
            {
                var c = res.CellCenter(ix, iy);
                double dx = Math.Max(Math.Abs(c.X) - sw2, 0), dy = Math.Max(Math.Abs(c.Y) - sd2, 0);
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist > 10) res.MaxHoursFar = Math.Max(res.MaxHoursFar, hours[iy, ix]);
                else if (dist > 5) res.MaxHoursNear = Math.Max(res.MaxHoursNear, hours[iy, ix]);
            }
        res.ElapsedMs = sw.Elapsed.TotalMilliseconds;
        return res;
    }

    /// <summary>
    /// 影を落とす面を簡略化する。窓ごとに分かれた外壁パネルの代わりに、外周の辺ごとに全高の壁1枚を使う
    /// (影の形は同じで三角形数が数十分の一になる)。屋根・庇・妻壁はそのまま。
    /// </summary>
    public static List<Tri> Casters(BuildingModel model)
    {
        double top = model.WallTop;
        var list = model.Mesh.Tris.Where(t => t.Kind is SurfaceKind.Roof or SurfaceKind.Eave ||
            (t.Kind == SurfaceKind.Wall && Math.Min(t.A.Z, Math.Min(t.B.Z, t.C.Z)) >= top - 1e-6)).ToList();
        foreach (var ring in model.WorldRings)
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % ring.Count];
                list.Add(new Tri(a.At(0), b.At(0), b.At(top), 0, SurfaceKind.Wall));
                list.Add(new Tri(a.At(0), b.At(top), a.At(top), 0, SurfaceKind.Wall));
            }
        return list;
    }

    public static SunAngles SunAt(ShadowStudyOptions o, BuildingParameters p, double hour) =>
        o.TrueSolarTime
            ? SunPosition.ComputeTrueSolar(o.Date, hour, p.Latitude)
            : SunPosition.Compute(o.Date.Date.AddHours(hour), p.Latitude, p.Longitude);

    /// <summary>測定面 (z = h) より上の部分を太陽光線に沿って測定面へ投影し、格子を塗る。</summary>
    static bool[,] Project(List<Tri> casters, SunAngles sun, double h, ShadowStudyResult g)
    {
        var mask = new bool[g.Ny, g.Nx];
        var d = sun.Direction;
        var poly = new List<Vec3>(4);
        var pts = new List<Vec2>(4);
        foreach (var t in casters)
        {
            ClipAbove(t, h, poly);
            if (poly.Count < 3) continue;
            pts.Clear();
            foreach (var v in poly)
            {
                double k = (v.Z - h) / d.Z;
                pts.Add(new Vec2(v.X - d.X * k, v.Y - d.Y * k));
            }
            for (int i = 1; i + 1 < pts.Count; i++) Fill(mask, g, pts[0], pts[i], pts[i + 1]);
        }
        return mask;
    }

    static void ClipAbove(Tri t, double h, List<Vec3> o)
    {
        o.Clear();
        Span<Vec3> v = stackalloc Vec3[] { t.A, t.B, t.C };
        for (int i = 0; i < 3; i++)
        {
            var a = v[i]; var b = v[(i + 1) % 3];
            bool ai = a.Z >= h, bi = b.Z >= h;
            if (ai) o.Add(a);
            if (ai != bi) o.Add(Vec3.Lerp(a, b, (h - a.Z) / (b.Z - a.Z)));
        }
    }

    static void Fill(bool[,] mask, ShadowStudyResult g, Vec2 a, Vec2 b, Vec2 c)
    {
        double area = (b - a).Cross(c - a);
        if (Math.Abs(area) < 1e-9) return;
        double inv = 1 / area;
        int xs = Math.Max(0, (int)Math.Floor((Math.Min(a.X, Math.Min(b.X, c.X)) - g.X0) / g.Cell));
        int xe = Math.Min(g.Nx - 1, (int)Math.Floor((Math.Max(a.X, Math.Max(b.X, c.X)) - g.X0) / g.Cell));
        int ys = Math.Max(0, (int)Math.Floor((Math.Min(a.Y, Math.Min(b.Y, c.Y)) - g.Y0) / g.Cell));
        int ye = Math.Min(g.Ny - 1, (int)Math.Floor((Math.Max(a.Y, Math.Max(b.Y, c.Y)) - g.Y0) / g.Cell));
        for (int iy = ys; iy <= ye; iy++)
        {
            double py = g.Y0 + (iy + 0.5) * g.Cell;
            for (int ix = xs; ix <= xe; ix++)
            {
                if (mask[iy, ix]) continue;
                double px = g.X0 + (ix + 0.5) * g.Cell;
                var p = new Vec2(px, py);
                double w0 = (c - b).Cross(p - b) * inv, w1 = (a - c).Cross(p - c) * inv, w2 = 1 - w0 - w1;
                if (w0 >= -1e-9 && w1 >= -1e-9 && w2 >= -1e-9) mask[iy, ix] = true;
            }
        }
    }
}

/// <summary>マーチングスクエア法による等値線 (等時間日影線・時刻日影線の描画用)。</summary>
public static class Contour
{
    public static List<(Vec2 A, Vec2 B)> Lines(Func<int, int, double> field, int nx, int ny, double x0, double y0, double cell, double level)
    {
        var segs = new List<(Vec2, Vec2)>();
        Vec2 P(double ix, double iy) => new(x0 + (ix + 0.5) * cell, y0 + (iy + 0.5) * cell);
        for (int iy = 0; iy < ny - 1; iy++)
            for (int ix = 0; ix < nx - 1; ix++)
            {
                double v0 = field(ix, iy), v1 = field(ix + 1, iy), v2 = field(ix + 1, iy + 1), v3 = field(ix, iy + 1);
                int code = (v0 >= level ? 1 : 0) | (v1 >= level ? 2 : 0) | (v2 >= level ? 4 : 0) | (v3 >= level ? 8 : 0);
                if (code == 0 || code == 15) continue;
                double T(double a, double b) => Math.Abs(b - a) < 1e-12 ? 0.5 : (level - a) / (b - a);
                var e0 = P(ix + T(v0, v1), iy);          // 下辺
                var e1 = P(ix + 1, iy + T(v1, v2));      // 右辺
                var e2 = P(ix + T(v3, v2), iy + 1);      // 上辺
                var e3 = P(ix, iy + T(v0, v3));          // 左辺
                switch (code)
                {
                    case 1: case 14: segs.Add((e3, e0)); break;
                    case 2: case 13: segs.Add((e0, e1)); break;
                    case 3: case 12: segs.Add((e3, e1)); break;
                    case 4: case 11: segs.Add((e1, e2)); break;
                    case 5: segs.Add((e3, e2)); segs.Add((e0, e1)); break;
                    case 6: case 9: segs.Add((e0, e2)); break;
                    case 7: case 8: segs.Add((e3, e2)); break;
                    case 10: segs.Add((e3, e0)); segs.Add((e1, e2)); break;
                }
            }
        return segs;
    }
}
