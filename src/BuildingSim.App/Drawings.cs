using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;
using BuildingSim.Core.Rendering;
using BuildingSim.Core.Simulation;

namespace BuildingSim.App;

/// <summary>実座標 (m、北が上) → 画面座標の変換。</summary>
sealed class WorldView
{
    public double Scale, Ox, Oy;

    public static WorldView Fit(double x0, double y0, double x1, double y1, RectangleF r)
    {
        double w = Math.Max(x1 - x0, 1e-3), h = Math.Max(y1 - y0, 1e-3);
        double s = Math.Min(r.Width / w, r.Height / h);
        return new WorldView
        {
            Scale = s,
            Ox = r.X + (r.Width - w * s) / 2 - x0 * s,
            Oy = r.Y + (r.Height - h * s) / 2 + y1 * s,
        };
    }

    public PointF P(double x, double y) => new((float)(Ox + x * Scale), (float)(Oy - y * Scale));
    public PointF P(Vec2 v) => P(v.X, v.Y);
    public float L(double m) => (float)(m * Scale);
    /// <summary>96dpi の画面上で 1/n 相当の縮尺。</summary>
    public double ScaleDenominator => 1000 / (Scale * 25.4 / 96);
}

static partial class Drawings
{
    public static readonly Font Small = new("Yu Gothic UI", 8f);
    public static readonly Font Normal = new("Yu Gothic UI", 9f);
    public static readonly Font Bold = new("Yu Gothic UI", 10f, FontStyle.Bold);
    public static readonly Font Title = new("Yu Gothic UI", 12f, FontStyle.Bold);

    static Color C(uint argb) => Color.FromArgb(unchecked((int)argb));

    // =====================================================================================
    // 配置図・平面図
    // =====================================================================================
    public static void PaintPlan(Graphics g, Rectangle r, BuildingModel m, IReadOnlyList<NeighborBuilding> neighbors, bool showNeighbors)
    {
        var p = m.Params;
        double sw = p.SiteWidth / 2, sd = p.SiteDepth / 2;
        var pts = m.WorldRings.SelectMany(x => x).ToList();
        double x0 = Math.Min(-sw, pts.Min(v => v.X)) - 8, x1 = Math.Max(sw, pts.Max(v => v.X)) + 8;
        double y0 = Math.Min(-sd, pts.Min(v => v.Y)) - 8, y1 = Math.Max(sd, pts.Max(v => v.Y)) + 8;
        var area = new RectangleF(r.X + 20, r.Y + 44, r.Width - 40, r.Height - 110);
        var wv = WorldView.Fit(x0, y0, x1, y1, area);

        var clip = g.Clip;
        g.SetClip(area);
        DrawGrid(g, wv, x0, y0, x1, y1, 5);

        if (showNeighbors)
            foreach (var nb in neighbors)
            {
                if (SceneBuilder.OverlapsSite(nb, m)) continue;
                var poly = nb.Footprint.Select(wv.P).ToArray();
                if (poly.Length < 3) continue;
                using var br = new SolidBrush(Color.FromArgb(70, 120, 125, 140));
                g.FillPolygon(br, poly);
                g.DrawPolygon(Pens.SlateGray, poly);
                var c = new Vec2(nb.Footprint.Average(v => v.X), nb.Footprint.Average(v => v.Y));
                if (nb.Area > 60) DrawCentered(g, $"{nb.Height:0}m", Small, Brushes.DimGray, wv.P(c));
            }

        // 敷地境界 (一点鎖線)
        using (var pen = new Pen(Color.FromArgb(200, 40, 40), 1.5f) { DashStyle = DashStyle.DashDot })
            g.DrawRectangle(pen, Rect(wv, -sw, -sd, sw, sd));

        // 庇の出 (破線)
        if (p.EaveDepth >= 0.1)
            using (var pen = new Pen(Color.Gray, 1f) { DashStyle = DashStyle.Dash })
                foreach (var ring in m.WorldRings) g.DrawPolygon(pen, Offset(ring, p.EaveDepth).Select(wv.P).ToArray());

        // 建物 (中庭は交互塗りで抜く)
        using (var path = new GraphicsPath(FillMode.Alternate))
        {
            foreach (var ring in m.WorldRings) path.AddPolygon(ring.Select(wv.P).ToArray());
            using var fill = new SolidBrush(Color.FromArgb(0xF3, 0xEF, 0xE6));
            g.FillPath(fill, path);
            using var wall = new Pen(Color.FromArgb(40, 40, 40), Math.Max(2f, wv.L(0.25))) { LineJoin = LineJoin.Miter };
            g.DrawPath(wall, path);
        }

        // 1階の窓 (外壁上の水色の線)
        using (var winPen = new Pen(Color.FromArgb(40, 140, 220), Math.Max(2.5f, wv.L(0.18))))
            foreach (var e in m.Mesh.Edges)
                if (e.Kind == EdgeKind.Window && Math.Abs(e.A.Z - e.B.Z) < 1e-6 && e.A.Z > 0 && e.A.Z < m.Levels[1])
                    g.DrawLine(winPen, wv.P(e.A.XY), wv.P(e.B.XY));

        // 柱 (スパンの区切り)
        double col = p.Structure switch { StructureType.RC => 0.8, StructureType.Steel => 0.5, _ => 0.15 };
        using (var colBrush = new SolidBrush(Color.FromArgb(60, 60, 60)))
            foreach (var ring in m.WorldRings)
                for (int i = 0; i < ring.Count; i++)
                {
                    var a = ring[i]; var b = ring[(i + 1) % ring.Count];
                    double len = (b - a).Length;
                    if (len < 1e-6) continue;
                    var dir = (b - a) * (1 / len);
                    var inn = new Vec2(-dir.Y, dir.X);
                    int bays = Math.Max(1, (int)Math.Round(len / p.Span));
                    if (p.Shape == FootprintShape.Ellipse && bays == 1) { if (i % 2 == 1) continue; }
                    for (int k = 0; k < bays; k++)
                    {
                        var c = a + dir * (len * k / bays);
                        var q = new[] { c, c + dir * col, c + dir * col + inn * col, c + inn * col };
                        if (k > 0) q = q.Select(v => v - dir * (col / 2)).ToArray();
                        g.FillPolygon(colBrush, q.Select(wv.P).ToArray());
                    }
                }

        // 寸法 (外形の東西・南北の幅)
        double bx0 = pts.Min(v => v.X), bx1 = pts.Max(v => v.X), by0 = pts.Min(v => v.Y), by1 = pts.Max(v => v.Y);
        DimensionH(g, wv, bx0, bx1, by0 - 3.5, $"{bx1 - bx0:0.00} m");
        DimensionV(g, wv, by0, by1, bx1 + 3.5, $"{by1 - by0:0.00} m");
        // 正面の矢印
        var front = m.ToWorld(new Vec2(0, -p.Depth / 2 - 2.5));
        var frontTip = m.ToWorld(new Vec2(0, -p.Depth / 2 - 0.5));
        using (var arrow = new Pen(Color.FromArgb(200, 120, 0), 2f) { CustomEndCap = new AdjustableArrowCap(4, 5) })
            g.DrawLine(arrow, wv.P(front), wv.P(frontTip));
        var frontLabel = wv.P(front);
        g.DrawString("正面", Small, Brushes.DarkOrange, frontLabel.X + 6, frontLabel.Y - 8);

        g.Clip = clip;
        g.DrawRectangle(Pens.Silver, Rectangle.Round(area));
        NorthArrow(g, new PointF(area.Right - 30, area.Top + 36), 0);
        ScaleBar(g, wv, new PointF(area.Left + 12, area.Bottom - 16));
        TitleBlock(g, r, $"配置図・1階平面図   {p.LocationName}",
            $"{Catalog.Use(p.Use).Name} / {Catalog.Structure(p.Structure).Name} / 地上{p.Floors}階 / {Catalog.ShapeName(p.Shape)}   " +
            $"建築面積 {m.BuildingArea:#,0.0} m²   延床面積 {m.TotalFloorArea:#,0.0} m²   敷地 {p.SiteWidth:0.#}×{p.SiteDepth:0.#} m   " +
            $"画面上 約1/{Nice(wv.ScaleDenominator)}");
    }

    // =====================================================================================
    // 立面図
    // =====================================================================================
    public static void PaintElevation(Graphics g, Rectangle r, BuildingModel m, List<(Vec2 A, Vec2 B, EdgeKind Kind)> segs, Camera cam, string name, double relDeg)
    {
        var p = m.Params;
        if (segs.Count == 0) return;
        double gl = -cam.Target.Z;
        double x0 = segs.Min(s => Math.Min(s.A.X, s.B.X)) - 6, x1 = segs.Max(s => Math.Max(s.A.X, s.B.X)) + 12;
        double y0 = gl - 3, y1 = segs.Max(s => Math.Max(s.A.Y, s.B.Y)) + 3;
        var area = new RectangleF(r.X + 20, r.Y + 44, r.Width - 40, r.Height - 110);
        var wv = WorldView.Fit(x0, y0, x1, y1, area);

        // 地盤 (斜線)
        var glL = wv.P(x0 + 2, gl); var glR = wv.P(x1 - 2, gl);
        using (var hatch = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.Silver, Color.White))
            g.FillRectangle(hatch, glL.X, glL.Y, glR.X - glL.X, wv.L(1.2));
        using (var glPen = new Pen(Color.Black, 2.5f)) g.DrawLine(glPen, glL, glR);

        using var outline = new Pen(Color.FromArgb(30, 30, 30), 1.3f);
        using var win = new Pen(Color.FromArgb(40, 120, 200), 1f);
        using var fl = new Pen(Color.FromArgb(150, 150, 150), 0.8f);
        foreach (var (a, b, kind) in segs)
            g.DrawLine(kind == EdgeKind.Window ? win : kind == EdgeKind.FloorLine ? fl : outline, wv.P(a), wv.P(b));

        // 各階の床レベル
        double right = segs.Max(s => Math.Max(s.A.X, s.B.X));
        using var lvPen = new Pen(Color.FromArgb(120, 200, 60, 60), 1f) { DashStyle = DashStyle.Dash };
        for (int i = 0; i <= p.Floors; i++)
        {
            double z = m.Levels[i];
            var a = wv.P(right + 1, gl + z); var b = wv.P(right + 9, gl + z);
            g.DrawLine(lvPen, a, b);
            string label = i == p.Floors ? $"RFL +{z * 1000:#,0}" : i == 0 ? "1FL ±0" : $"{i + 1}FL +{z * 1000:#,0}";
            g.DrawString(label, Small, Brushes.Firebrick, b.X - 70, b.Y - 13);
        }
        DimensionV(g, wv, gl, gl + m.MaxHeight, x0 + 3, $"最高高さ {m.MaxHeight:0.00} m");

        g.DrawRectangle(Pens.Silver, Rectangle.Round(area));
        ScaleBar(g, wv, new PointF(area.Left + 12, area.Bottom - 16));
        double facing = (p.FrontAzimuth + relDeg) % 360;
        TitleBlock(g, r, $"{name}立面図 (この面は {SurfaceCell.OrientationOf(new Vec3(Math.Sin(facing * Math.PI / 180), Math.Cos(facing * Math.PI / 180), 0))} 向き)",
            $"陰線処理済み (ソフトウェアレンダラーの深度で判定)   窓 {m.WindowArea:#,0} m² / 外壁 {m.WallArea:#,0} m² = 窓面積率 {m.WindowToWallRatio:P0}   画面上 約1/{Nice(wv.ScaleDenominator)}");
    }

    // =====================================================================================
    // 日影図
    // =====================================================================================
    public static readonly (double Min, Color Color, string Label)[] ShadowBands =
    {
        (0.0001, Color.FromArgb(0xEE, 0xF1, 0xF8), "1時間未満"),
        (1, Color.FromArgb(0xD5, 0xDE, 0xF0), "1〜2時間"),
        (2, Color.FromArgb(0xB3, 0xC3, 0xE6), "2〜3時間"),
        (3, Color.FromArgb(0x8F, 0xA5, 0xD8), "3〜4時間"),
        (4, Color.FromArgb(0x74, 0x84, 0xC6), "4〜5時間"),
        (5, Color.FromArgb(0x5A, 0x5C, 0xA8), "5時間以上"),
    };

    public static void PaintShadow(Graphics g, Rectangle r, BuildingModel m, ShadowStudyResult res, IReadOnlyList<NeighborBuilding>? neighbors)
    {
        var p = m.Params;
        var o = res.Options;
        // 影のある範囲 + 敷地 + 10m ライン
        double x0 = -p.SiteWidth / 2 - 12, x1 = p.SiteWidth / 2 + 12, y0 = -p.SiteDepth / 2 - 12, y1 = p.SiteDepth / 2 + 12;
        for (int iy = 0; iy < res.Ny; iy++)
            for (int ix = 0; ix < res.Nx; ix++)
                if (res.Hours[iy, ix] > 0)
                {
                    var c = res.CellCenter(ix, iy);
                    x0 = Math.Min(x0, c.X); x1 = Math.Max(x1, c.X); y0 = Math.Min(y0, c.Y); y1 = Math.Max(y1, c.Y);
                }
        var area = new RectangleF(r.X + 20, r.Y + 44, r.Width - 190, r.Height - 110);
        var wv = WorldView.Fit(x0 - 3, y0 - 3, x1 + 3, y1 + 3, area);
        var clip = g.Clip;
        g.SetClip(area);

        // 日影時間の塗り分け
        var fb = new FrameBuffer(res.Nx, res.Ny);
        for (int iy = 0; iy < res.Ny; iy++)
            for (int ix = 0; ix < res.Nx; ix++)
            {
                double h = res.Hours[iy, ix];
                int col = 0;
                foreach (var band in ShadowBands) if (h >= band.Min) col = band.Color.ToArgb();
                fb.Pixels[(res.Ny - 1 - iy) * res.Nx + ix] = col;
            }
        using (var bmp = Controls.ViewportControl.ToBitmap(fb))
        {
            var tl = wv.P(res.X0, res.Y0 + res.Ny * res.Cell);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(bmp, new RectangleF(tl.X, tl.Y, wv.L(res.Nx * res.Cell), wv.L(res.Ny * res.Cell)));
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.InterpolationMode = InterpolationMode.Bilinear;
        }
        DrawGrid(g, wv, x0 - 3, y0 - 3, x1 + 3, y1 + 3, 10, 40);

        // 時刻日影線 (毎正時の影の輪郭)
        using (var hourPen = new Pen(Color.FromArgb(150, 90, 90, 90), 1f))
            foreach (var (hour, mask, sun) in res.Hourly)
            {
                var segs = Contour.Lines((x, y) => mask[y, x] ? 1 : 0, res.Nx, res.Ny, res.X0, res.Y0, res.Cell, 0.5);
                foreach (var (a, b) in segs) g.DrawLine(hourPen, wv.P(a), wv.P(b));
                // 影の先端 (建物から一番遠い点) に時刻を書く
                double best = -1; Vec2 tip = default;
                for (int iy = 0; iy < res.Ny; iy += 2)
                    for (int ix = 0; ix < res.Nx; ix += 2)
                        if (mask[iy, ix]) { var c = res.CellCenter(ix, iy); if (c.Length > best) { best = c.Length; tip = c; } }
                if (best > 0) DrawCentered(g, $"{hour:0}時", Small, Brushes.DimGray, wv.P(tip * 1.02 + tip.Normalized() * 1.5));
            }

        // 等時間日影線 (規制時間は太線)
        foreach (var lv in new[] { 1.0, 2, 3, 4, 5, 6 })
        {
            bool near = Math.Abs(lv - o.Limit.Near) < 1e-9, far = Math.Abs(lv - o.Limit.Far) < 1e-9;
            using var pen = new Pen(near ? Color.Crimson : far ? Color.DarkOrange : Color.FromArgb(110, 60, 60, 140), near || far ? 2.2f : 0.8f);
            foreach (var (a, b) in Contour.Lines((x, y) => res.Hours[y, x], res.Nx, res.Ny, res.X0, res.Y0, res.Cell, lv))
                g.DrawLine(pen, wv.P(a), wv.P(b));
        }
        if (Math.Abs(o.Limit.Far % 1) > 1e-9) // 2.5 時間など整数でない規制値
            using (var pen = new Pen(Color.DarkOrange, 2.2f))
                foreach (var (a, b) in Contour.Lines((x, y) => res.Hours[y, x], res.Nx, res.Ny, res.X0, res.Y0, res.Cell, o.Limit.Far))
                    g.DrawLine(pen, wv.P(a), wv.P(b));

        // 周辺建物・敷地・測定線・建物
        if (neighbors != null)
            foreach (var nb in neighbors)
                if (nb.Footprint.Count >= 3 && !SceneBuilder.OverlapsSite(nb, m)) g.DrawPolygon(Pens.Gray, nb.Footprint.Select(wv.P).ToArray());
        double sw = p.SiteWidth / 2, sd = p.SiteDepth / 2;
        using (var pen = new Pen(Color.FromArgb(200, 40, 40), 1.5f) { DashStyle = DashStyle.DashDot })
            g.DrawRectangle(pen, Rect(wv, -sw, -sd, sw, sd));
        using (var pen5 = new Pen(Color.Crimson, 1.2f) { DashStyle = DashStyle.Dash })
            g.DrawPath(pen5, RoundedOffset(wv, sw, sd, 5));
        using (var pen10 = new Pen(Color.DarkOrange, 1.2f) { DashStyle = DashStyle.Dash })
            g.DrawPath(pen10, RoundedOffset(wv, sw, sd, 10));
        g.DrawString("5mライン", Small, Brushes.Crimson, wv.P(sw + 5.3, 0));
        g.DrawString("10mライン", Small, Brushes.DarkOrange, wv.P(sw + 10.3, -3));
        using (var path = new GraphicsPath(FillMode.Alternate))
        {
            foreach (var ring in m.WorldRings) path.AddPolygon(ring.Select(wv.P).ToArray());
            using var br = new SolidBrush(Color.FromArgb(70, 70, 70));
            g.FillPath(br, path);
        }
        g.Clip = clip;
        g.DrawRectangle(Pens.Silver, Rectangle.Round(area));
        NorthArrow(g, new PointF(area.Right - 30, area.Top + 36), 0);
        ScaleBar(g, wv, new PointF(area.Left + 12, area.Bottom - 16));

        // 凡例と判定
        float lx = area.Right + 12, ly = area.Top;
        g.DrawString("日影時間", Bold, Brushes.Black, lx, ly); ly += 22;
        foreach (var band in ShadowBands)
        {
            using var br = new SolidBrush(band.Color);
            g.FillRectangle(br, lx, ly, 22, 14); g.DrawRectangle(Pens.Gray, lx, ly, 22, 14);
            g.DrawString(band.Label, Small, Brushes.Black, lx + 28, ly - 1); ly += 19;
        }
        ly += 8;
        DrawLegendLine(g, lx, ly, Color.Crimson, 2.2f, $"{o.Limit.Near:0.#}時間の線"); ly += 18;
        DrawLegendLine(g, lx, ly, Color.DarkOrange, 2.2f, $"{o.Limit.Far:0.#}時間の線"); ly += 18;
        DrawLegendLine(g, lx, ly, Color.Gray, 1f, "時刻日影線"); ly += 30;

        g.DrawString("判定 (学習用)", Bold, Brushes.Black, lx, ly); ly += 22;
        ly = Verdict(g, lx, ly, "5〜10m", res.MaxHoursNear, o.Limit.Near, res.PassesNear);
        ly = Verdict(g, lx, ly, "10m超", res.MaxHoursFar, o.Limit.Far, res.PassesFar);
        g.DrawString("※道路・水面の緩和、\n  用途地域の指定、\n  複数建物の扱いは\n  考慮していません", Small, Brushes.DimGray, lx, ly + 6);

        string when = o.TrueSolarTime ? "真太陽時" : "日本標準時";
        TitleBlock(g, r, $"日影図  {o.Date:M月d日}  {when} {o.StartHour:0}〜{o.EndHour:0}時  測定面 GL+{o.PlaneHeight:0.0}m",
            $"{p.LocationName} (北緯{p.Latitude:0.00}°)   {o.StepMinutes}分刻み   格子 {res.Nx}×{res.Ny} ({res.Cell:0.00} m)   最長の影 {res.MaxShadowLength:0} m   計算 {res.ElapsedMs:0} ms");
    }

    static float Verdict(Graphics g, float x, float y, string label, double hours, double limit, bool ok)
    {
        g.DrawString($"{label}: 最大 {hours:0.0} 時間", Normal, Brushes.Black, x, y);
        g.DrawString(ok ? $"  規制 {limit:0.#}h 以内 ○" : $"  規制 {limit:0.#}h 超過 ×", Normal, ok ? Brushes.SeaGreen : Brushes.Crimson, x, y + 17);
        return y + 40;
    }

    static GraphicsPath RoundedOffset(WorldView wv, double sw, double sd, double d)
    {
        var path = new GraphicsPath();
        var tl = wv.P(-sw - d, sd + d); var br = wv.P(sw + d, -sd - d);
        float rr = wv.L(d) * 2;
        var rect = new RectangleF(tl.X, tl.Y, br.X - tl.X, br.Y - tl.Y);
        path.AddArc(rect.X, rect.Y, rr, rr, 180, 90);
        path.AddArc(rect.Right - rr, rect.Y, rr, rr, 270, 90);
        path.AddArc(rect.Right - rr, rect.Bottom - rr, rr, rr, 0, 90);
        path.AddArc(rect.X, rect.Bottom - rr, rr, rr, 90, 90);
        path.CloseFigure();
        return path;
    }

    // =====================================================================================
    // 熱負荷グラフ
    // =====================================================================================
    public static void PaintThermal(Graphics g, Rectangle r, BuildingModel m, ThermalResult t)
    {
        var area = new RectangleF(r.X + 70, r.Y + 70, r.Width - 150, r.Height - 150);
        double max = Math.Max(1, Math.Max(t.HeatingKWh.Max(), t.CoolingKWh.Max()));
        max = NiceCeil(max);
        double tMin = Math.Floor(Math.Min(0, t.OutdoorTemp.Min()) / 5) * 5, tMax = Math.Ceiling(Math.Max(30, t.OutdoorTemp.Max()) / 5) * 5;

        // 軸・目盛
        for (int i = 0; i <= 5; i++)
        {
            float y = area.Bottom - area.Height * i / 5;
            g.DrawLine(Pens.Gainsboro, area.Left, y, area.Right, y);
            g.DrawString($"{max * i / 5:#,0}", Small, Brushes.DimGray, area.Left - 60, y - 7);
            g.DrawString($"{tMin + (tMax - tMin) * i / 5:0}℃", Small, Brushes.DarkGreen, area.Right + 6, y - 7);
        }
        g.DrawString("kWh/月", Small, Brushes.DimGray, area.Left - 60, area.Top - 22);
        float bw = area.Width / 12;
        using var heat = new SolidBrush(Color.FromArgb(0xE0, 0x5A, 0x47));
        using var cool = new SolidBrush(Color.FromArgb(0x3C, 0x8D, 0xD0));
        var tempPts = new List<PointF>();
        for (int mth = 0; mth < 12; mth++)
        {
            float x = area.Left + bw * mth;
            float hh = (float)(area.Height * t.HeatingKWh[mth] / max), hc = (float)(area.Height * t.CoolingKWh[mth] / max);
            g.FillRectangle(heat, x + bw * 0.12f, area.Bottom - hh, bw * 0.36f, hh);
            g.FillRectangle(cool, x + bw * 0.52f, area.Bottom - hc, bw * 0.36f, hc);
            DrawCentered(g, $"{mth + 1}月", Small, Brushes.Black, new PointF(x + bw / 2, area.Bottom + 10));
            tempPts.Add(new PointF(x + bw / 2, (float)(area.Bottom - area.Height * (t.OutdoorTemp[mth] - tMin) / (tMax - tMin))));
        }
        using (var tp = new Pen(Color.ForestGreen, 2f)) g.DrawLines(tp, tempPts.ToArray());
        foreach (var pt in tempPts) g.FillEllipse(Brushes.ForestGreen, pt.X - 3, pt.Y - 3, 6, 6);
        g.DrawRectangle(Pens.Gray, Rectangle.Round(area));

        float lx = area.Left + 8, ly = area.Top + 6;
        g.FillRectangle(heat, lx, ly + 3, 14, 10); g.DrawString("暖房負荷", Small, Brushes.Black, lx + 18, ly);
        g.FillRectangle(cool, lx + 90, ly + 3, 14, 10); g.DrawString("冷房負荷", Small, Brushes.Black, lx + 108, ly);
        DrawLegendLine(g, lx + 180, ly + 8, Color.ForestGreen, 2f, "外気温 (月平均)");

        var p = m.Params;
        TitleBlock(g, r, "月別 暖冷房負荷 (簡易計算)",
            $"UA値 {t.UaValue:0.00} W/m²K  {Catalog.Insulation(p.Insulation).Name} / {Catalog.Glazing(p.Glazing).Name}   延床 {t.FloorArea:#,0} m²\n気象: {t.ClimateSource}");
        g.DrawString($"年間 暖房 {t.AnnualHeating:#,0} kWh ({t.HeatingPerM2:0.0} kWh/m²)   冷房 {t.AnnualCooling:#,0} kWh ({t.CoolingPerM2:0.0} kWh/m²)",
            Bold, Brushes.Black, r.X + 18, r.Y + 36);
    }

    // =====================================================================================
    // 地震 (層せん断力・層間変形角)
    // =====================================================================================
    public static void PaintSeismic(Graphics g, Rectangle r, SeismicResult s)
    {
        int n = s.Stories.Count;
        float half = (r.Width - 60) / 2f;
        var a1 = new RectangleF(r.X + 60, r.Y + 50, half - 60, r.Height - 110);
        var a2 = new RectangleF(r.X + 60 + half + 20, r.Y + 50, half - 60, r.Height - 110);
        float rowH = a1.Height / n;

        double qMax = NiceCeil(s.Stories.Max(x => x.Shear));
        double dMax = Math.Max(1.0 / 150, s.MaxDriftAngle * 1.15);
        using var qBrush = new SolidBrush(Color.FromArgb(0x4E, 0x79, 0xA7));
        for (int i = 0; i < n; i++)
        {
            var st = s.Stories[i];
            float y = a1.Bottom - rowH * (i + 1);
            g.DrawString($"{st.Story}階", Small, Brushes.Black, a1.Left - 40, y + rowH / 2 - 7);
            float w1 = (float)(a1.Width * st.Shear / qMax);
            g.FillRectangle(qBrush, a1.Left, y + rowH * 0.15f, w1, rowH * 0.7f);
            if (rowH > 11) g.DrawString($"{st.Shear:#,0}", Small, Brushes.Black, a1.Left + w1 + 3, y + rowH / 2 - 7);

            float w2 = (float)(a2.Width * st.DriftAngle / dMax);
            using var b2 = new SolidBrush(st.Ok ? Color.FromArgb(0x59, 0xA1, 0x4F) : Color.FromArgb(0xE1, 0x57, 0x59));
            g.FillRectangle(b2, a2.Left, y + rowH * 0.15f, w2, rowH * 0.7f);
            if (rowH > 11) g.DrawString($"1/{1 / Math.Max(st.DriftAngle, 1e-9):0}", Small, Brushes.Black, a2.Left + w2 + 3, y + rowH / 2 - 7);
        }
        float lim = (float)(a2.Left + a2.Width * (1.0 / 200) / dMax);
        using (var limPen = new Pen(Color.Crimson, 1.5f) { DashStyle = DashStyle.Dash }) g.DrawLine(limPen, lim, a2.Top, lim, a2.Bottom);
        g.DrawString("1/200 (目安)", Small, Brushes.Crimson, lim + 2, a2.Top - 16);
        g.DrawRectangle(Pens.Gray, Rectangle.Round(a1));
        g.DrawRectangle(Pens.Gray, Rectangle.Round(a2));
        g.DrawString("層せん断力 Qi (kN)", Bold, Brushes.Black, a1.Left, a1.Top - 22);
        g.DrawString("層間変形角", Bold, Brushes.Black, a2.Left + 80, a2.Top - 22);
        TitleBlock(g, r, $"地震層せん断力 (Ai分布)  ベースシア {s.BaseShear:#,0} kN  = 建物重量 {s.TotalWeight:#,0} kN × {s.BaseShear / s.TotalWeight:0.000}",
            $"T = {s.Period:0.00} s  Rt = {s.Rt:0.000} (Tc = {s.Tc} s)  Z = {s.Z}  C0 = {s.C0}  頂部変位 {s.TopDisplacementMm:0.0} mm  最大層間変形角 1/{1 / Math.Max(s.MaxDriftAngle, 1e-9):0}");
    }

    // =====================================================================================
    // 3D 上の重ね描き
    // =====================================================================================
    public static void HeatLegend(Graphics g, Rectangle r, double min, double max, string unit, string title)
    {
        var box = new RectangleF(r.Right - 250, r.Bottom - 78, 236, 66);
        using (var bg = new SolidBrush(Color.FromArgb(215, 255, 255, 255))) g.FillRectangle(bg, box);
        g.DrawRectangle(Pens.Silver, Rectangle.Round(box));
        g.DrawString(title, Normal, Brushes.Black, box.X + 8, box.Y + 4);
        var bar = new RectangleF(box.X + 10, box.Y + 26, box.Width - 20, 14);
        for (int i = 0; i < (int)bar.Width; i++)
        {
            using var pen = new Pen(C(ColorMaps.Heat(i / bar.Width)));
            g.DrawLine(pen, bar.X + i, bar.Y, bar.X + i, bar.Bottom);
        }
        g.DrawString($"{min:#,0.#}", Small, Brushes.Black, bar.X - 2, bar.Bottom + 2);
        var s = $"{max:#,0.#} {unit}";
        g.DrawString(s, Small, Brushes.Black, bar.Right - g.MeasureString(s, Small).Width + 2, bar.Bottom + 2);
    }

    /// <summary>画面上での北の向きを示す方位記号 (カメラの向きから計算)。</summary>
    public static void Compass(Graphics g, Rectangle r, Camera cam)
    {
        var (right, up, _) = cam.Basis();
        var north = new Vec3(0, 1, 0);
        double sx = north.Dot(right), sy = north.Dot(up);
        double ang = Math.Atan2(sx, sy) * 180 / Math.PI;
        NorthArrow(g, new PointF(r.Right - 36, r.Top + 40), ang);
    }

    public static void InfoBox(Graphics g, Rectangle r, IEnumerable<string> lines)
    {
        var list = lines.ToList();
        float h = 8 + list.Count * 17, w = list.Max(l => g.MeasureString(l, Normal).Width) + 16;
        using (var bg = new SolidBrush(Color.FromArgb(205, 255, 255, 255))) g.FillRectangle(bg, r.X + 8, r.Y + 8, w, h);
        for (int i = 0; i < list.Count; i++) g.DrawString(list[i], Normal, Brushes.Black, r.X + 14, r.Y + 12 + i * 17);
    }

    // =====================================================================================
    // 共通部品
    // =====================================================================================
    static void DrawGrid(Graphics g, WorldView wv, double x0, double y0, double x1, double y1, double step, int alpha = 70)
    {
        using var pen = new Pen(Color.FromArgb(alpha, 150, 170, 190), 1f);
        for (double x = Math.Floor(x0 / step) * step; x <= x1; x += step) g.DrawLine(pen, wv.P(x, y0), wv.P(x, y1));
        for (double y = Math.Floor(y0 / step) * step; y <= y1; y += step) g.DrawLine(pen, wv.P(x0, y), wv.P(x1, y));
    }

    static RectangleF Rect(WorldView wv, double x0, double y0, double x1, double y1)
    {
        var a = wv.P(x0, y1); var b = wv.P(x1, y0);
        return new RectangleF(a.X, a.Y, b.X - a.X, b.Y - a.Y);
    }

    static List<Vec2> Offset(List<Vec2> ring, double d)
    {
        // 各辺を外へ d ずらし、隣り合う辺の交点を新しい頂点にする
        var o = new List<Vec2>();
        int n = ring.Count;
        for (int i = 0; i < n; i++)
        {
            var p0 = ring[(i + n - 1) % n]; var p1 = ring[i]; var p2 = ring[(i + 1) % n];
            var d1 = (p1 - p0).Normalized(); var d2 = (p2 - p1).Normalized();
            var n1 = new Vec2(d1.Y, -d1.X); var n2 = new Vec2(d2.Y, -d2.X);
            var bis = (n1 + n2).Normalized();
            double cos = bis.Dot(n1);
            o.Add(p1 + bis * (d / Math.Max(cos, 0.3)));
        }
        return o;
    }

    static void DimensionH(Graphics g, WorldView wv, double x0, double x1, double y, string text)
    {
        using var pen = new Pen(Color.FromArgb(60, 60, 60), 1f) { CustomStartCap = new AdjustableArrowCap(3, 4), CustomEndCap = new AdjustableArrowCap(3, 4) };
        g.DrawLine(pen, wv.P(x0, y), wv.P(x1, y));
        DrawCentered(g, text, Small, Brushes.Black, wv.P((x0 + x1) / 2, y) + new SizeF(0, 9));
    }

    static void DimensionV(Graphics g, WorldView wv, double y0, double y1, double x, string text)
    {
        using var pen = new Pen(Color.FromArgb(60, 60, 60), 1f) { CustomStartCap = new AdjustableArrowCap(3, 4), CustomEndCap = new AdjustableArrowCap(3, 4) };
        g.DrawLine(pen, wv.P(x, y0), wv.P(x, y1));
        var mid = wv.P(x, (y0 + y1) / 2);
        var st = g.Save();
        g.TranslateTransform(mid.X + 12, mid.Y);
        g.RotateTransform(-90);
        DrawCentered(g, text, Small, Brushes.Black, PointF.Empty);
        g.Restore(st);
    }

    static void NorthArrow(Graphics g, PointF c, double angleDeg)
    {
        var st = g.Save();
        g.TranslateTransform(c.X, c.Y);
        using (var bg = new SolidBrush(Color.FromArgb(200, 255, 255, 255))) g.FillEllipse(bg, -22, -22, 44, 44);
        g.DrawEllipse(Pens.Gray, -22, -22, 44, 44);
        g.RotateTransform((float)angleDeg);
        g.FillPolygon(Brushes.Black, new PointF[] { new(0, -19), new(7, 10), new(0, 5) });
        g.FillPolygon(Brushes.White, new PointF[] { new(0, -19), new(-7, 10), new(0, 5) });
        g.DrawPolygon(Pens.Black, new PointF[] { new(0, -19), new(7, 10), new(0, 5), new(-7, 10) });
        g.Restore(st);
        DrawCentered(g, "N", Bold, Brushes.Black, new PointF(c.X, c.Y - 32));
    }

    static void ScaleBar(Graphics g, WorldView wv, PointF at)
    {
        double[] cands = { 1, 2, 5, 10, 20, 50, 100, 200, 500 };
        double len = cands.FirstOrDefault(c => wv.L(c) > 60, 500);
        float px = wv.L(len);
        g.FillRectangle(Brushes.Black, at.X, at.Y, px / 2, 4);
        g.FillRectangle(Brushes.White, at.X + px / 2, at.Y, px / 2, 4);
        g.DrawRectangle(Pens.Black, at.X, at.Y, px, 4);
        g.DrawString("0", Small, Brushes.Black, at.X - 4, at.Y - 15);
        g.DrawString($"{len:0} m", Small, Brushes.Black, at.X + px - 8, at.Y - 15);
    }

    static void TitleBlock(Graphics g, Rectangle r, string title, string sub)
    {
        g.DrawString(title, Title, Brushes.Black, r.X + 18, r.Y + 10);
        g.DrawString(sub, Small, Brushes.DimGray, new RectangleF(r.X + 18, r.Bottom - 56, r.Width - 36, 50));
    }

    static void DrawLegendLine(Graphics g, float x, float y, Color c, float w, string label)
    {
        using var pen = new Pen(c, w);
        g.DrawLine(pen, x, y + 7, x + 22, y + 7);
        g.DrawString(label, Small, Brushes.Black, x + 28, y);
    }

    public static void DrawCentered(Graphics g, string s, Font f, Brush b, PointF at)
    {
        var sz = g.MeasureString(s, f);
        g.DrawString(s, f, b, at.X - sz.Width / 2, at.Y - sz.Height / 2);
    }

    static double NiceCeil(double v)
    {
        if (v <= 0) return 1;
        double e = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var k in new[] { 1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 }) if (k * e >= v) return k * e;
        return 10 * e;
    }

    static string Nice(double v) => v < 1000 ? $"{Math.Round(v / 10) * 10:0}" : $"{Math.Round(v / 100) * 100:#,0}";
}
