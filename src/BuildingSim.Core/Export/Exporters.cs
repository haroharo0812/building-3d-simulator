using System.Globalization;
using System.Text;
using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.Rendering;

namespace BuildingSim.Core.Export;

/// <summary>
/// 3D CAD / 3D ビューア / 3D プリンタに渡すための書き出し。
/// OBJ は Blender・Windows の 3D Viewer などで開ける。STL は 3D プリンタ用 (1/100 などの縮尺は受け側で指定)。
/// DXF (R12 ASCII) は Jw_cad・AutoCAD 系などの 2D CAD で開ける。
/// </summary>
public static class Exporters
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string F(double v) => v.ToString("0.####", Inv);

    // ------------------------------------------------------------------ OBJ
    /// <summary>Wavefront OBJ と同名の MTL を書き出す。OBJ は y を上にする慣習なので (x, z, -y) に並べ替える。</summary>
    public static void WriteObj(Mesh mesh, string objPath)
    {
        var mtlName = Path.ChangeExtension(Path.GetFileName(objPath), ".mtl");
        var sb = new StringBuilder();
        sb.AppendLine("# BuildingSim 学習用 3D モデル (単位: m, Y-up)");
        sb.AppendLine($"mtllib {mtlName}");
        int vi = 1;
        foreach (var group in mesh.Tris.GroupBy(t => t.Kind))
        {
            sb.AppendLine($"o {group.Key}");
            sb.AppendLine($"usemtl {group.Key}");
            foreach (var t in group)
            {
                foreach (var v in new[] { t.A, t.B, t.C }) sb.AppendLine($"v {F(v.X)} {F(v.Z)} {F(-v.Y)}");
                var n = t.Normal;
                sb.AppendLine($"vn {F(n.X)} {F(n.Z)} {F(-n.Y)}");
                int ni = vi / 3 + 1;
                sb.AppendLine($"f {vi}//{ni} {vi + 1}//{ni} {vi + 2}//{ni}");
                vi += 3;
            }
        }
        File.WriteAllText(objPath, sb.ToString(), new UTF8Encoding(false));

        var mtl = new StringBuilder();
        foreach (var kind in mesh.Tris.Select(t => t.Kind).Distinct())
        {
            var c = mesh.Tris.First(t => t.Kind == kind).Color;
            mtl.AppendLine($"newmtl {kind}");
            mtl.AppendLine($"Kd {F(((c >> 16) & 0xFF) / 255.0)} {F(((c >> 8) & 0xFF) / 255.0)} {F((c & 0xFF) / 255.0)}");
            if (kind == SurfaceKind.Window) mtl.AppendLine("d 0.6");
            mtl.AppendLine();
        }
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(objPath) ?? ".", mtlName), mtl.ToString(), new UTF8Encoding(false));
    }

    // ------------------------------------------------------------------ STL
    /// <summary>バイナリ STL。scale = 1 で m 単位、1000 で mm 単位。</summary>
    public static void WriteStl(Mesh mesh, string path, double scale = 1000)
    {
        var tris = mesh.Tris.Where(t => t.Kind != SurfaceKind.Ground).ToList();
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        var header = new byte[80];
        Encoding.ASCII.GetBytes("BuildingSim learning model (mm)").CopyTo(header, 0);
        bw.Write(header);
        bw.Write((uint)tris.Count);
        foreach (var t in tris)
        {
            var n = t.Normal;
            bw.Write((float)n.X); bw.Write((float)n.Y); bw.Write((float)n.Z);
            foreach (var v in new[] { t.A, t.B, t.C })
            {
                bw.Write((float)(v.X * scale)); bw.Write((float)(v.Y * scale)); bw.Write((float)(v.Z * scale));
            }
            bw.Write((ushort)0);
        }
    }

    // ------------------------------------------------------------------ DXF
    /// <summary>
    /// 配置図 (敷地・建物外形・スパン割) と 4 面の立面図 (陰線処理済み) を 1 枚の DXF に並べる。単位は mm。
    /// </summary>
    public static void WriteDxf(BuildingModel model, string path)
    {
        var w = new DxfWriter();
        var p = model.Params;
        const double k = 1000; // m → mm

        // 配置図 (原点中心)
        double sw = p.SiteWidth / 2, sd = p.SiteDepth / 2;
        w.Polyline("SITE", new[] { new Vec2(-sw, -sd), new(sw, -sd), new(sw, sd), new(-sw, sd) }.Select(v => v * k).ToList(), true);
        foreach (var ring in model.WorldRings) w.Polyline("BUILDING", ring.Select(v => v * k).ToList(), true);
        w.Text("TEXT", new Vec2(-sw, -sd - 6) * k, 1200, $"配置図  {p.LocationName}  建築面積 {model.BuildingArea:0.0}m2  延床 {model.TotalFloorArea:0.0}m2  {p.Floors}階");
        w.Line("NORTH", new Vec2(sw + 4, sd - 6) * k, new Vec2(sw + 4, sd) * k);
        w.Text("NORTH", new Vec2(sw + 3.4, sd + 1) * k, 1500, "N");

        // 立面図 (ローカルの正面・右・背面・左)
        double gap = Math.Max(p.Width, p.Depth) + 15;
        double baseY = -sd - 25 - model.MaxHeight;
        var views = new[] { ("正面", 0.0), ("右側面", 90.0), ("背面", 180.0), ("左側面", 270.0) };
        for (int i = 0; i < views.Length; i++)
        {
            var (name, rel) = views[i];
            var cam = ElevationCamera(model, rel);
            var segs = SoftwareRenderer.VisibleEdges(model.Mesh, cam);
            var off = new Vec2(-sw + i * gap + gap / 2, baseY);
            foreach (var (a, b, kind) in segs)
                w.Line(kind == EdgeKind.Window ? "WINDOW" : "ELEVATION", (a + off) * k, (b + off) * k);
            // 画面座標の y は注視点の高さ基準なので、地盤面 (z=0) は y = -Target.Z
            w.Line("GL", (new Vec2(-gap / 2 + 2, -cam.Target.Z) + off) * k, (new Vec2(gap / 2 - 2, -cam.Target.Z) + off) * k);
            w.Text("TEXT", (off + new Vec2(-gap / 2 + 2, -cam.Target.Z - 4)) * k, 1000, $"{name}立面図 (向き {(p.FrontAzimuth + rel) % 360:0}°)");
        }
        File.WriteAllText(path, w.ToString(), DxfWriter.FileEncoding);
    }

    /// <summary>建物ローカルの向き relDeg (0 = 正面) から見る平行投影カメラ。</summary>
    public static Camera ElevationCamera(BuildingModel model, double relDeg)
    {
        var (min, max) = model.Mesh.Bounds();
        // 正面の外向き方位 + rel がカメラ位置の方位
        double yaw = (model.Params.FrontAzimuth + relDeg) % 360;
        var cam = new Camera { Yaw = yaw, Pitch = 0, Orthographic = true, FovDeg = 30 };
        cam.Frame(min, max);
        cam.Target = new Vec3(0, 0, (min.Z + max.Z) / 2);
        return cam;
    }

    // ------------------------------------------------------------------ CSV
    public static void WriteCsv(string path, IEnumerable<string> header, IEnumerable<IEnumerable<object>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", header.Select(Esc)));
        foreach (var r in rows) sb.AppendLine(string.Join(",", r.Select(v => Esc(v switch
        {
            double d => d.ToString("0.###", Inv),
            _ => v?.ToString() ?? "",
        }))));
        // Excel で文字化けしないよう BOM 付き UTF-8
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    static string Esc(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}

/// <summary>最小限の DXF R12 (ASCII) 書き出し。</summary>
public sealed class DxfWriter
{
    readonly StringBuilder ent = new();
    readonly HashSet<string> layers = new();
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>R12 の DXF は ANSI 文字コード。日本語 CAD (Jw_cad など) に合わせて Shift_JIS で書く。</summary>
    public static Encoding FileEncoding
    {
        get
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932);
        }
    }

    void G(int code, string v) => ent.Append(code).Append('\n').Append(v).Append('\n');
    void G(int code, double v) => G(code, v.ToString("0.###", Inv));

    public void Line(string layer, Vec2 a, Vec2 b)
    {
        layers.Add(layer);
        G(0, "LINE"); G(8, layer); G(10, a.X); G(20, a.Y); G(30, 0); G(11, b.X); G(21, b.Y); G(31, 0);
    }

    public void Polyline(string layer, IReadOnlyList<Vec2> pts, bool closed)
    {
        for (int i = 0; i < pts.Count - (closed ? 0 : 1); i++) Line(layer, pts[i], pts[(i + 1) % pts.Count]);
    }

    public void Text(string layer, Vec2 at, double height, string text)
    {
        layers.Add(layer);
        G(0, "TEXT"); G(8, layer); G(10, at.X); G(20, at.Y); G(30, 0); G(40, height); G(1, text);
    }

    public int EntityCount => ent.ToString().Split('\n').Count(l => l == "LINE" || l == "TEXT");

    public override string ToString()
    {
        var sb = new StringBuilder();
        void W(int c, string v) => sb.Append(c).Append('\n').Append(v).Append('\n');
        W(0, "SECTION"); W(2, "HEADER"); W(9, "$ACADVER"); W(1, "AC1009"); W(9, "$DWGCODEPAGE"); W(3, "ANSI_932"); W(9, "$INSUNITS"); W(70, "4"); W(0, "ENDSEC");
        W(0, "SECTION"); W(2, "TABLES");
        W(0, "TABLE"); W(2, "LAYER"); W(70, layers.Count.ToString(Inv));
        int color = 1;
        foreach (var l in layers)
        {
            W(0, "LAYER"); W(2, l); W(70, "0"); W(62, (color++ % 7 + 1).ToString(Inv)); W(6, "CONTINUOUS");
        }
        W(0, "ENDTAB"); W(0, "ENDSEC");
        W(0, "SECTION"); W(2, "ENTITIES");
        sb.Append(ent);
        W(0, "ENDSEC"); W(0, "EOF");
        return sb.ToString();
    }
}
