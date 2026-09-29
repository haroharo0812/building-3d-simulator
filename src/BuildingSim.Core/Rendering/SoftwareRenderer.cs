using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.Rendering;

public enum RenderMode { Shaded, ShadedWithEdges, Wireframe, XRay }

public sealed class RenderOptions
{
    public RenderMode Mode { get; set; } = RenderMode.ShadedWithEdges;
    public bool Shadows { get; set; } = true;
    /// <summary>地点から太陽へ向かう単位ベクトル。null なら既定の斜め上方向の光。</summary>
    public Vec3? SunDirection { get; set; }
    /// <summary>三角形の色を差し替える (ヒートマップ用)。null を返したら元の色。</summary>
    public Func<Tri, uint?>? ColorOverride { get; set; }
    /// <summary>陰影を弱くして色をそのまま見せる (ヒートマップ用)。</summary>
    public bool FlatColors { get; set; }
    /// <summary>1 = 通常、2 = 縦横2倍で描いて縮小 (アンチエイリアス)。</summary>
    public int Supersample { get; set; } = 1;
    public int ShadowResolution { get; set; } = 2048;
    /// <summary>0 のときは空のグラデーション。</summary>
    public uint Background { get; set; }
}

/// <summary>描画結果 (32bit ARGB の画素配列)。</summary>
public sealed class FrameBuffer
{
    public int Width { get; }
    public int Height { get; }
    public int[] Pixels { get; }
    public float[] Depth { get; }
    public double ElapsedMs { get; set; }
    public int TriangleCount { get; set; }

    public FrameBuffer(int w, int h)
    {
        Width = w; Height = h;
        Pixels = new int[w * h];
        Depth = new float[w * h];
        Array.Fill(Depth, float.MaxValue);
    }

    public uint Get(int x, int y) => (uint)Pixels[y * Width + x];
}

/// <summary>
/// CPU だけで動く三角形ラスタライザ (Zバッファ法)。GPU や 3D ライブラリに頼らないので、
/// 低スペックPCでも同じ絵が出る。数千〜数万三角形なら 1 枚あたり数十〜数百ミリ秒。
/// </summary>
public static class SoftwareRenderer
{
    const double Near = 0.2;

    readonly struct View
    {
        public readonly Vec3 Pos, R, U, F;
        public readonly bool Ortho;
        public readonly double Focal, Cx, Cy;

        public View(Camera cam, int w, int h)
        {
            (R, U, F) = cam.Basis();
            Pos = cam.Position;
            Ortho = cam.Orthographic;
            Cx = w / 2.0; Cy = h / 2.0;
            Focal = Ortho ? (h / 2.0) / cam.OrthoHalfHeight : (h / 2.0) / Math.Tan(cam.FovDeg * Math.PI / 360);
        }

        public Vec3 ToView(Vec3 p) { var d = p - Pos; return new Vec3(d.Dot(R), d.Dot(U), d.Dot(F)); }

        /// <summary>画面座標 (x, y) と深度キー (小さいほど手前、画面上で線形補間できる量)。</summary>
        public (double X, double Y, double Key, double Q) Project(Vec3 v)
        {
            if (Ortho) return (Cx + v.X * Focal, Cy - v.Y * Focal, v.Z, 1);
            double q = 1 / v.Z;
            return (Cx + v.X * q * Focal, Cy - v.Y * q * Focal, -q, q);
        }
    }

    public static FrameBuffer Render(Mesh mesh, Camera cam, int width, int height, RenderOptions opt)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int ss = Math.Clamp(opt.Supersample, 1, 3);
        int w = Math.Max(1, width * ss), h = Math.Max(1, height * ss);
        var fb = new FrameBuffer(w, h);
        FillBackground(fb, opt.Background);

        var view = new View(cam, w, h);
        var sun = (opt.SunDirection ?? new Vec3(-0.35, -0.55, 0.75)).Normalized();
        bool sunUp = sun.Z > 0.01;
        ShadowMap? shadow = null;
        if (opt.Shadows && sunUp && (opt.Mode is RenderMode.Shaded or RenderMode.ShadedWithEdges))
        {
            // 影を落とす物 (地面以外) の範囲だけを覆えば十分。広い地面まで含めると画素が粗くなり縞模様が出る。
            // 建物内部の床 (Slab) は外壁に囲まれていて外に影を落とさないのに、外壁との接線で偽の影の縞を作るので除く
            var casters = new Mesh();
            casters.Tris.AddRange(mesh.Tris.Where(t => t.Kind is not (SurfaceKind.Ground or SurfaceKind.Slab)));
            if (casters.Tris.Count > 0)
            {
                var (bmin, bmax) = casters.Bounds();
                shadow = ShadowMap.Build(casters.Tris, sun, bmin, bmax, opt.ShadowResolution);
            }
        }

        switch (opt.Mode)
        {
            case RenderMode.Shaded:
            case RenderMode.ShadedWithEdges:
                foreach (var t in mesh.Tris) DrawTriangle(fb, view, t, opt, sun, sunUp, shadow, alpha: 1);
                if (opt.Mode == RenderMode.ShadedWithEdges)
                    foreach (var e in mesh.Edges)
                        if (e.Kind != EdgeKind.Grid) DrawEdge(fb, view, e, depthTest: true, ss);
                break;
            case RenderMode.XRay:
                foreach (var t in mesh.Tris)
                    if (t.Kind != SurfaceKind.Ground) DrawTriangle(fb, view, t, opt, sun, sunUp, null, alpha: 0.22);
                foreach (var e in mesh.Edges) DrawEdge(fb, view, e, depthTest: false, ss);
                break;
            case RenderMode.Wireframe:
                foreach (var e in mesh.Edges) DrawEdge(fb, view, e, depthTest: false, ss);
                break;
        }

        var result = ss == 1 ? fb : Downsample(fb, ss);
        result.ElapsedMs = sw.Elapsed.TotalMilliseconds;
        result.TriangleCount = mesh.Tris.Count;
        return result;
    }

    static void FillBackground(FrameBuffer fb, uint bg)
    {
        for (int y = 0; y < fb.Height; y++)
        {
            uint c = bg;
            if (bg == 0)
            {
                double t = (double)y / fb.Height; // 上ほど濃い空色
                c = Rgb(Lerp(0x8C, 0xE8, t), Lerp(0xB4, 0xEE, t), Lerp(0xDC, 0xF2, t));
            }
            Array.Fill(fb.Pixels, (int)c, y * fb.Width, fb.Width);
        }
    }

    // ---------------------------------------------------------------- 三角形
    static void DrawTriangle(FrameBuffer fb, View view, Tri t, RenderOptions opt, Vec3 sun, bool sunUp, ShadowMap? shadow, double alpha)
    {
        var poly = ClipNear(new[] { (view.ToView(t.A), t.A), (view.ToView(t.B), t.B), (view.ToView(t.C), t.C) });
        if (poly.Count < 3) return;

        uint baseColor = opt.ColorOverride?.Invoke(t) ?? t.Color;
        var n = t.Normal;
        // 裏から見ているときは法線を反転 (中庭側や X 線表示で裏面が見えても暗くならないように)
        var mid = (t.A + t.B + t.C) / 3;
        if (n.Dot(view.Pos - mid) < 0 && !view.Ortho) n = -n;
        if (view.Ortho && n.Dot(-view.F) < 0) n = -n;

        double ndl = sunUp ? Math.Max(0, n.Dot(sun)) : 0;
        double ambient = 0.42 + 0.14 * n.Z;
        double diffuse = 0.62 * ndl;
        if (opt.FlatColors) { ambient = 0.82 + 0.06 * n.Z; diffuse *= 0.2; }
        if (t.Kind == SurfaceKind.Window && !opt.FlatColors) ambient += 0.08 * (1 - Math.Abs(n.Z)); // 空の映り込み
        bool needShadow = shadow != null && ndl > 0;
        // 自分自身の影 (シャドウアクネ) を防ぐため、法線方向と光の方向に少しずらして判定する
        double texel = shadow?.Texel ?? 0.1;
        double bias = texel * 1.5 + 0.02;
        var normalOffset = n * (texel * (1.5 + 2.5 * (1 - ndl)));

        var sp = new (double X, double Y, double Key, double Q, Vec3 W)[poly.Count];
        for (int i = 0; i < poly.Count; i++)
        {
            var pr = view.Project(poly[i].View);
            sp[i] = (pr.X, pr.Y, pr.Key, pr.Q, poly[i].World);
        }

        for (int k = 1; k + 1 < sp.Length; k++)
            RasterTri(fb, sp[0], sp[k], sp[k + 1], baseColor, ambient, diffuse, needShadow ? shadow : null, bias, normalOffset, alpha);
    }

    static void RasterTri(FrameBuffer fb,
        (double X, double Y, double Key, double Q, Vec3 W) a,
        (double X, double Y, double Key, double Q, Vec3 W) b,
        (double X, double Y, double Key, double Q, Vec3 W) c,
        uint color, double ambient, double diffuse, ShadowMap? shadow, double bias, Vec3 normalOffset, double alpha)
    {
        double area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
        if (Math.Abs(area) < 1e-9) return;
        int xs = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X))));
        int xe = Math.Min(fb.Width - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
        int ys = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
        int ye = Math.Min(fb.Height - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
        if (xs > xe || ys > ye) return;
        double inv = 1 / area;

        int cr = (int)((color >> 16) & 0xFF), cg = (int)((color >> 8) & 0xFF), cb = (int)(color & 0xFF);
        uint litColor = Shade(cr, cg, cb, ambient + diffuse);
        uint darkColor = Shade(cr, cg, cb, ambient);
        bool blend = alpha < 1;

        for (int y = ys; y <= ye; y++)
        {
            double py = y + 0.5;
            for (int x = xs; x <= xe; x++)
            {
                double px = x + 0.5;
                double w0 = ((b.X - px) * (c.Y - py) - (c.X - px) * (b.Y - py)) * inv;
                double w1 = ((c.X - px) * (a.Y - py) - (a.X - px) * (c.Y - py)) * inv;
                double w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                int k = y * fb.Width + x;
                if (blend)
                {
                    fb.Pixels[k] = (int)Mix((uint)fb.Pixels[k], litColor, alpha);
                    continue;
                }
                float key = (float)(w0 * a.Key + w1 * b.Key + w2 * c.Key);
                if (key >= fb.Depth[k]) continue;
                fb.Depth[k] = key;
                uint col = litColor;
                if (shadow != null)
                {
                    // 透視補正した実座標で影を引く
                    double qa = w0 * a.Q, qb = w1 * b.Q, qc = w2 * c.Q, qs = qa + qb + qc;
                    var world = (a.W * qa + b.W * qb + c.W * qc) / qs;
                    if (!shadow.IsLit(world + normalOffset, bias)) col = darkColor;
                }
                fb.Pixels[k] = (int)col;
            }
        }
    }

    // ---------------------------------------------------------------- 線
    static void DrawEdge(FrameBuffer fb, View view, Edge e, bool depthTest, int ss)
    {
        var va = view.ToView(e.A); var vb = view.ToView(e.B);
        if (va.Z < Near && vb.Z < Near) return;
        if (va.Z < Near) va = Vec3.Lerp(va, vb, (Near - va.Z) / (vb.Z - va.Z));
        else if (vb.Z < Near) vb = Vec3.Lerp(vb, va, (Near - vb.Z) / (va.Z - vb.Z));
        var pa = view.Project(va); var pb = view.Project(vb);

        uint col; double alpha;
        switch (e.Kind)
        {
            case EdgeKind.Window: col = 0xFF2E4A63; alpha = 0.55; break;
            case EdgeKind.FloorLine: col = 0xFF404040; alpha = 0.45; break;
            case EdgeKind.Grid: col = 0xFF7F8C99; alpha = 0.35; break;
            default: col = 0xFF22262B; alpha = 0.85; break;
        }
        if (!depthTest && e.Kind != EdgeKind.Grid) { col = 0xFF1E3A5A; alpha = 0.9; }

        double dx = pb.X - pa.X, dy = pb.Y - pa.Y;
        int steps = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)));
        if (steps == 0) steps = 1;
        if (steps > 20000) return; // 画面外へ極端に伸びる線は描かない
        int thick = ss >= 2 && e.Kind == EdgeKind.Outline ? 2 : 1;
        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            int x = (int)(pa.X + dx * t), y = (int)(pa.Y + dy * t);
            double key = pa.Key + (pb.Key - pa.Key) * t;
            for (int o = 0; o < thick; o++)
            {
                int xx = x + (Math.Abs(dy) > Math.Abs(dx) ? o : 0), yy = y + (Math.Abs(dy) > Math.Abs(dx) ? 0 : o);
                if (xx < 0 || yy < 0 || xx >= fb.Width || yy >= fb.Height) continue;
                int k = yy * fb.Width + xx;
                if (depthTest)
                {
                    double tol = view.Ortho ? 0.12 : Math.Abs(key) * 0.0025;
                    if (key > fb.Depth[k] + tol) continue;
                }
                fb.Pixels[k] = (int)Mix((uint)fb.Pixels[k], col, alpha);
            }
        }
    }

    // ---------------------------------------------------------------- 陰線処理 (図面用)
    /// <summary>
    /// 平行投影カメラから見える線分だけを、画面の平面座標 (m、右=+x、上=+y) で返す。
    /// 立面図・DXF 書き出しに使う。
    /// </summary>
    public static List<(Vec2 A, Vec2 B, EdgeKind Kind)> VisibleEdges(Mesh mesh, Camera orthoCam, int resolution = 1400)
    {
        var cam = orthoCam.Clone();
        cam.Orthographic = true;
        var fb = new FrameBuffer(resolution, resolution);
        var view = new View(cam, resolution, resolution);
        var opt = new RenderOptions { Shadows = false, Background = 0xFFFFFFFF };
        foreach (var t in mesh.Tris)
            if (t.Kind != SurfaceKind.Ground) DrawTriangle(fb, view, t, opt, Vec3.UnitZ, true, null, 1);

        var result = new List<(Vec2, Vec2, EdgeKind)>();
        foreach (var e in mesh.Edges)
        {
            if (e.Kind == EdgeKind.Grid) continue;
            var va = view.ToView(e.A); var vb = view.ToView(e.B);
            var pa = view.Project(va); var pb = view.Project(vb);
            int samples = Math.Max(2, (int)(Math.Max(Math.Abs(pb.X - pa.X), Math.Abs(pb.Y - pa.Y)) / 2));
            int runStart = -1;
            for (int i = 0; i <= samples; i++)
            {
                double t = (double)i / samples;
                bool vis = IsVisible(fb, pa.X + (pb.X - pa.X) * t, pa.Y + (pb.Y - pa.Y) * t, pa.Key + (pb.Key - pa.Key) * t);
                if (vis && runStart < 0) runStart = i;
                if ((!vis || i == samples) && runStart >= 0)
                {
                    int end = vis ? i : i - 1;
                    if (end > runStart)
                    {
                        double t0 = (double)runStart / samples, t1 = (double)end / samples;
                        var a3 = Vec3.Lerp(va, vb, t0); var b3 = Vec3.Lerp(va, vb, t1);
                        result.Add((new Vec2(a3.X, a3.Y), new Vec2(b3.X, b3.Y), e.Kind));
                    }
                    runStart = -1;
                }
            }
        }
        return result;
    }

    static bool IsVisible(FrameBuffer fb, double x, double y, double key)
    {
        // 線の周囲 3x3 のどこかで手前に面が無ければ見えているとみなす (稜線の取りこぼし防止)
        int ix = (int)x, iy = (int)y;
        for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int xx = ix + ox, yy = iy + oy;
                if (xx < 0 || yy < 0 || xx >= fb.Width || yy >= fb.Height) return true;
                if (key <= fb.Depth[yy * fb.Width + xx] + 0.3) return true;
            }
        return false;
    }

    // ---------------------------------------------------------------- 補助
    static List<(Vec3 View, Vec3 World)> ClipNear((Vec3 View, Vec3 World)[] tri)
    {
        var o = new List<(Vec3, Vec3)>(4);
        for (int i = 0; i < tri.Length; i++)
        {
            var cur = tri[i]; var nxt = tri[(i + 1) % tri.Length];
            bool ci = cur.View.Z >= Near, ni = nxt.View.Z >= Near;
            if (ci) o.Add(cur);
            if (ci != ni)
            {
                double t = (Near - cur.View.Z) / (nxt.View.Z - cur.View.Z);
                o.Add((Vec3.Lerp(cur.View, nxt.View, t), Vec3.Lerp(cur.World, nxt.World, t)));
            }
        }
        return o;
    }

    static FrameBuffer Downsample(FrameBuffer src, int s)
    {
        var dst = new FrameBuffer(src.Width / s, src.Height / s);
        int n = s * s;
        for (int y = 0; y < dst.Height; y++)
            for (int x = 0; x < dst.Width; x++)
            {
                int r = 0, g = 0, b = 0;
                float d = float.MaxValue;
                for (int oy = 0; oy < s; oy++)
                    for (int ox = 0; ox < s; ox++)
                    {
                        int k = (y * s + oy) * src.Width + x * s + ox;
                        uint c = (uint)src.Pixels[k];
                        r += (int)((c >> 16) & 0xFF); g += (int)((c >> 8) & 0xFF); b += (int)(c & 0xFF);
                        d = Math.Min(d, src.Depth[k]);
                    }
                dst.Pixels[y * dst.Width + x] = (int)Rgb(r / n, g / n, b / n);
                dst.Depth[y * dst.Width + x] = d;
            }
        return dst;
    }

    static uint Shade(int r, int g, int b, double f) =>
        Rgb((int)Math.Min(255, r * f), (int)Math.Min(255, g * f), (int)Math.Min(255, b * f));

    public static uint Rgb(int r, int g, int b) =>
        0xFF000000u | ((uint)Math.Clamp(r, 0, 255) << 16) | ((uint)Math.Clamp(g, 0, 255) << 8) | (uint)Math.Clamp(b, 0, 255);

    static int Lerp(int a, int b, double t) => (int)(a + (b - a) * t);

    public static uint Mix(uint dst, uint src, double a)
    {
        int r = (int)(((dst >> 16) & 0xFF) * (1 - a) + ((src >> 16) & 0xFF) * a);
        int g = (int)(((dst >> 8) & 0xFF) * (1 - a) + ((src >> 8) & 0xFF) * a);
        int b = (int)((dst & 0xFF) * (1 - a) + (src & 0xFF) * a);
        return Rgb(r, g, b);
    }
}
