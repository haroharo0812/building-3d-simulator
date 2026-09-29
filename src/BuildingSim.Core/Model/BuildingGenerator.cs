using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.Model;

/// <summary>
/// パラメーターから建物の3Dモデル (三角形メッシュ + CAD 線 + 日射集計用の区画) を作る。
/// ローカル座標 (正面 = -y) で組み立て、最後に「正面の方位」に合わせて z 軸まわりに回転する。
/// </summary>
public sealed class BuildingGenerator
{
    readonly BuildingParameters p;
    readonly Mesh mesh = new();
    readonly List<SurfaceCell> cells = new();
    readonly double[] levels;
    readonly uint wallColor;

    BuildingGenerator(BuildingParameters p)
    {
        this.p = p;
        levels = new double[p.Floors + 1];
        for (int i = 1; i <= p.Floors; i++)
            levels[i] = levels[i - 1] + (i == 1 ? p.FirstFloorHeight : p.FloorHeight);
        wallColor = Catalog.Structure(p.Structure).WallColor;
    }

    public static BuildingModel Generate(BuildingParameters input)
    {
        var notes = new List<string>();
        var p = input.Normalized(notes);
        var g = new BuildingGenerator(p);
        var fp = Footprint.Create(p);

        foreach (var ring in fp.Rings) g.EmitWalls(ring);
        g.EmitSlabs(fp);
        if (p.Roof == RoofType.Flat) g.EmitFlatRoof(fp);
        else g.EmitPitchedRoof();
        if (p.EaveDepth >= 0.1) foreach (var ring in fp.Rings) g.EmitEaves(ring);

        double rot = 180 - p.FrontAzimuth;
        Vec3 R(Vec3 v) { var q = v.XY.Rotate(rot); return new Vec3(q.X, q.Y, v.Z); }
        var mesh = g.mesh.Transform(R);
        var cells = g.cells.Select(c => new SurfaceCell
        {
            Id = c.Id, Kind = c.Kind, Floor = c.Floor, Area = c.Area, WindowArea = c.WindowArea,
            Center = R(c.Center), Normal = R(c.Normal), Samples = c.Samples.Select(R).ToArray(),
        }).ToList();

        return new BuildingModel
        {
            Params = p,
            Mesh = mesh,
            Cells = cells,
            LocalFootprint = fp,
            WorldRings = fp.Rings.Select(r => r.Select(v => v.Rotate(rot)).ToList()).ToList(),
            Levels = g.levels,
            RotationDegrees = rot,
            Notes = notes,
        };
    }

    // ------------------------------------------------------------------ 外壁
    void EmitWalls(List<Vec2> ring)
    {
        double top = levels[^1];
        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i]; var b = ring[(i + 1) % ring.Count];
            var len = (b - a).Length;
            if (len < 1e-6) continue;
            var dir = (b - a) * (1 / len);
            var nrm = new Vec3(dir.Y, -dir.X, 0); // 反時計回りの外周では右手側が外

            int bays = Math.Max(1, (int)Math.Round(len / p.Span));
            for (int f = 0; f < p.Floors; f++)
            {
                double z0 = levels[f], z1 = levels[f + 1];
                for (int k = 0; k < bays; k++)
                    EmitPanel(a, dir, nrm, len * k / bays, len * (k + 1) / bays, z0, z1, f);
                if (f > 0) mesh.AddEdge(a.At(z0), b.At(z0), EdgeKind.FloorLine);
            }
            mesh.AddEdge(a.At(0), a.At(top));
            mesh.AddEdge(a.At(0), b.At(0));
            mesh.AddEdge(a.At(top), b.At(top));
        }
    }

    void EmitPanel(Vec2 a, Vec2 dir, Vec3 nrm, double u0, double u1, double z0, double z1, int floor)
    {
        double w = u1 - u0, h = z1 - z0;
        Vec3 P(double u, double v) { var q = a + dir * (u0 + u); return new Vec3(q.X, q.Y, z0 + v); }
        int id = cells.Count;

        // 窓の大きさ: 面積 = 窓面積率 × パネル面積 になるよう、まず高さを決めて幅を合わせる
        double winW = 0, winH = 0;
        if (p.WindowRatio > 0.01 && w >= 0.9 && h >= 2.0)
        {
            double target = p.WindowRatio * w * h;
            winH = Math.Min(h - 0.5, Math.Max(1.1, h * 0.55));
            winW = target / winH;
            if (winW > w * 0.92) { winW = w * 0.92; winH = Math.Min(h * 0.9, target / winW); }
        }

        if (winW > 0.05 && winH > 0.05)
        {
            double wu0 = (w - winW) / 2, wu1 = wu0 + winW;
            double wv0 = Math.Max(0.05, (h - winH) * 0.45), wv1 = wv0 + winH;
            Rect(P, 0, 0, w, wv0, wallColor, SurfaceKind.Wall, id);
            Rect(P, 0, wv1, w, h, wallColor, SurfaceKind.Wall, id);
            Rect(P, 0, wv0, wu0, wv1, wallColor, SurfaceKind.Wall, id);
            Rect(P, wu1, wv0, w, wv1, wallColor, SurfaceKind.Wall, id);
            Rect(P, wu0, wv0, wu1, wv1, Catalog.GlassColor, SurfaceKind.Window, id);
            mesh.AddLoop(new[] { P(wu0, wv0), P(wu1, wv0), P(wu1, wv1), P(wu0, wv1) }, EdgeKind.Window);
        }
        else
        {
            winW = winH = 0;
            Rect(P, 0, 0, w, h, wallColor, SurfaceKind.Wall, id);
        }

        cells.Add(new SurfaceCell
        {
            Id = id, Kind = SurfaceKind.Wall, Floor = floor, Normal = nrm,
            Center = P(w / 2, h / 2), Area = w * h, WindowArea = winW * winH,
            Samples = new[] { P(w * .5, h * .5), P(w * .2, h * .2), P(w * .8, h * .2), P(w * .2, h * .8), P(w * .8, h * .8) },
        });
    }

    void Rect(Func<double, double, Vec3> P, double u0, double v0, double u1, double v1, uint color, SurfaceKind kind, int cell)
    {
        if (u1 - u0 < 1e-6 || v1 - v0 < 1e-6) return;
        mesh.AddQuad(P(u0, v0), P(u1, v0), P(u1, v1), P(u0, v1), color, kind, cell);
    }

    // ------------------------------------------------------------------ 床
    void EmitSlabs(Footprint fp)
    {
        // 最下階の床 (下向き) と中間階の床。最上階の天井は屋根側で扱う。
        int last = p.Roof == RoofType.Flat ? p.Floors - 1 : p.Floors;
        for (int i = 0; i <= last; i++)
        {
            double z = levels[i];
            foreach (var part in fp.Parts)
            {
                for (int k = 1; k + 1 < part.Count; k++)
                {
                    if (i == 0) mesh.AddTri(part[0].At(z), part[k + 1].At(z), part[k].At(z), Catalog.SlabColor, SurfaceKind.Slab);
                    else mesh.AddTri(part[0].At(z), part[k].At(z), part[k + 1].At(z), Catalog.SlabColor, SurfaceKind.Slab);
                }
            }
        }
    }

    // ------------------------------------------------------------------ 屋根
    void EmitFlatRoof(Footprint fp)
    {
        double z = levels[^1];
        foreach (var part in fp.Parts)
        {
            if (Footprint.IsAxisRect(part))
            {
                var c0 = part[0]; var c2 = part[2];
                int nx = Math.Max(1, (int)Math.Round((c2.X - c0.X) / p.Span));
                int ny = Math.Max(1, (int)Math.Round((c2.Y - c0.Y) / p.Span));
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < ny; j++)
                    {
                        double x0 = c0.X + (c2.X - c0.X) * i / nx, x1 = c0.X + (c2.X - c0.X) * (i + 1) / nx;
                        double y0 = c0.Y + (c2.Y - c0.Y) * j / ny, y1 = c0.Y + (c2.Y - c0.Y) * (j + 1) / ny;
                        RoofCell(new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z), Catalog.FlatRoofColor);
                    }
            }
            else
            {
                // 楕円などは重心から扇形に分割し、1枚ずつを区画にする
                var cx = new Vec2(part.Average(v => v.X), part.Average(v => v.Y));
                for (int k = 0; k < part.Count; k++)
                {
                    var a = part[k]; var b = part[(k + 1) % part.Count];
                    RoofCell(cx.At(z), a.At(z), b.At(z), b.At(z), Catalog.FlatRoofColor);
                }
            }
        }
    }

    void EmitPitchedRoof()
    {
        double H = levels[^1], s = p.RoofPitch / 10, e = Math.Max(0.3, p.EaveDepth);
        bool swap = p.Roof != RoofType.Shed && p.Depth > p.Width;
        double RW = swap ? p.Depth : p.Width, RD = swap ? p.Width : p.Depth;
        // 屋根座標 (棟が x 方向) → ローカル座標
        Vec3 F(double x, double y, double z) => swap ? new Vec3(-y, x, z) : new Vec3(x, y, z);

        double X0 = -RW / 2 - e, X1 = RW / 2 + e, Y0 = -RD / 2 - e, Y1 = RD / 2 + e;
        double hw = RW / 2, hd = RD / 2;
        uint rc = Catalog.PitchedRoofColor;

        switch (p.Roof)
        {
            case RoofType.Gable:
            {
                double zE = H - e * s, zR = H + hd * s;
                RoofPlane(F(X0, Y0, zE), F(X1, Y0, zE), F(X1, 0, zR), F(X0, 0, zR), rc);
                RoofPlane(F(X1, Y1, zE), F(X0, Y1, zE), F(X0, 0, zR), F(X1, 0, zR), rc);
                WallExtension(new[] { F(hw, -hd, H), F(hw, hd, H), F(hw, 0, zR) });
                WallExtension(new[] { F(-hw, hd, H), F(-hw, -hd, H), F(-hw, 0, zR) });
                break;
            }
            case RoofType.Hip:
            {
                double zE = H - e * s, zR = H + hd * s, r = (RW - RD) / 2;
                Vec3 R1 = F(-r, 0, zR), R2 = F(r, 0, zR);
                Vec3 SW = F(X0, Y0, zE), SE = F(X1, Y0, zE), NE = F(X1, Y1, zE), NW = F(X0, Y1, zE);
                RoofPlane(SW, SE, R2, R1, rc);
                RoofPlane(NE, NW, R1, R2, rc);
                RoofPlane(SE, NE, R2, R2, rc);
                RoofPlane(NW, SW, R1, R1, rc);
                break;
            }
            case RoofType.Shed:
            {
                double zLow = H - e * s, zHigh = H + (RD + e) * s, Htop = H + RD * s;
                RoofPlane(F(X0, Y0, zLow), F(X1, Y0, zLow), F(X1, Y1, zHigh), F(X0, Y1, zHigh), rc);
                WallExtension(new[] { F(hw, hd, H), F(-hw, hd, H), F(-hw, hd, Htop), F(hw, hd, Htop) });
                WallExtension(new[] { F(hw, -hd, H), F(hw, hd, H), F(hw, hd, Htop) });
                WallExtension(new[] { F(-hw, hd, H), F(-hw, -hd, H), F(-hw, hd, Htop) });
                break;
            }
        }
    }

    /// <summary>四辺形 (三角形なら c==d) の屋根面をスパン程度の区画に分けて張る。</summary>
    void RoofPlane(Vec3 a, Vec3 b, Vec3 c, Vec3 d, uint color)
    {
        int nu = Math.Max(1, (int)Math.Round(Math.Max((b - a).Length, (c - d).Length) / p.Span));
        int nv = Math.Max(1, (int)Math.Round(Math.Max((d - a).Length, (c - b).Length) / p.Span));
        Vec3 B(double u, double v) => Vec3.Lerp(Vec3.Lerp(a, b, u), Vec3.Lerp(d, c, u), v);
        for (int i = 0; i < nu; i++)
            for (int j = 0; j < nv; j++)
            {
                double u0 = (double)i / nu, u1 = (double)(i + 1) / nu, v0 = (double)j / nv, v1 = (double)(j + 1) / nv;
                RoofCell(B(u0, v0), B(u1, v0), B(u1, v1), B(u0, v1), color, addEdges: false);
            }
        mesh.AddLoop(c.Equals(d) ? new[] { a, b, c } : new[] { a, b, c, d });
    }

    void RoofCell(Vec3 a, Vec3 b, Vec3 c, Vec3 d, uint color, bool addEdges = false)
    {
        int id = cells.Count;
        mesh.AddQuad(a, b, c, d, color, SurfaceKind.Roof, id);
        double area = (b - a).Cross(c - a).Length / 2 + (c - a).Cross(d - a).Length / 2;
        if (area < 1e-6) return;
        var n = ((b - a).Cross(c - a).Length > 1e-9 ? (b - a).Cross(c - a) : (c - a).Cross(d - a)).Normalized();
        var center = (a + b + c + d) / 4;
        cells.Add(new SurfaceCell
        {
            Id = id, Kind = SurfaceKind.Roof, Floor = p.Floors - 1, Normal = n, Center = center, Area = area,
            Samples = new[] { center, Vec3.Lerp(center, a, .6), Vec3.Lerp(center, b, .6), Vec3.Lerp(center, c, .6), Vec3.Lerp(center, d, .6) },
        });
        if (addEdges) mesh.AddLoop(new[] { a, b, c, d });
    }

    /// <summary>切妻の妻壁や片流れの立ち上がり壁 (窓なし)。</summary>
    void WallExtension(Vec3[] pts)
    {
        int id = cells.Count;
        for (int k = 1; k + 1 < pts.Length; k++) mesh.AddTri(pts[0], pts[k], pts[k + 1], wallColor, SurfaceKind.Wall, id);
        double area = 0;
        for (int k = 1; k + 1 < pts.Length; k++) area += (pts[k] - pts[0]).Cross(pts[k + 1] - pts[0]).Length / 2;
        var n = (pts[1] - pts[0]).Cross(pts[2] - pts[0]).Normalized();
        var center = pts.Aggregate(Vec3.Zero, (acc, v) => acc + v) / pts.Length;
        cells.Add(new SurfaceCell
        {
            Id = id, Kind = SurfaceKind.Wall, Floor = p.Floors - 1, Normal = n, Center = center, Area = area,
            Samples = new[] { center }.Concat(pts.Select(v => Vec3.Lerp(center, v, .5))).ToArray(),
        });
        mesh.AddLoop(pts);
    }

    // ------------------------------------------------------------------ 庇・バルコニー
    void EmitEaves(List<Vec2> ring)
    {
        const double thick = 0.15;
        double e = p.EaveDepth;
        int lastLevel = p.Roof == RoofType.Flat ? p.Floors : p.Floors - 1; // 勾配屋根の最上部は軒の出で表現
        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i]; var b = ring[(i + 1) % ring.Count];
            var len = (b - a).Length;
            if (len < 1e-6) continue;
            var dir = (b - a) * (1 / len);
            var out2 = new Vec2(dir.Y, -dir.X);
            var a0 = a - dir * e; var b0 = b + dir * e;          // 出隅で隣と重なるよう両端を延ばす
            var a1 = a0 + out2 * e; var b1 = b0 + out2 * e;
            for (int lv = 1; lv <= lastLevel; lv++)
            {
                double zt = levels[lv], zb = zt - thick;
                uint c = Catalog.EaveColor;
                mesh.AddQuad(a0.At(zt), a1.At(zt), b1.At(zt), b0.At(zt), c, SurfaceKind.Eave);   // 上面
                mesh.AddQuad(a0.At(zb), b0.At(zb), b1.At(zb), a1.At(zb), c, SurfaceKind.Eave);   // 下面
                mesh.AddQuad(a1.At(zb), b1.At(zb), b1.At(zt), a1.At(zt), c, SurfaceKind.Eave);   // 鼻先
                mesh.AddQuad(b1.At(zb), b0.At(zb), b0.At(zt), b1.At(zt), c, SurfaceKind.Eave);   // 端部
                mesh.AddQuad(a0.At(zb), a1.At(zb), a1.At(zt), a0.At(zt), c, SurfaceKind.Eave);
                mesh.AddEdge(a1.At(zt), b1.At(zt));
                mesh.AddEdge(a1.At(zb), b1.At(zb));
            }
        }
    }
}
