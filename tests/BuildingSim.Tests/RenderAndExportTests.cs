using System.Text;
using BuildingSim.Core.Export;
using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;
using BuildingSim.Core.Rendering;

namespace BuildingSim.Tests;

public class RenderAndExportTests
{
    static BuildingModel Model() => BuildingGenerator.Generate(Presets.All[2].Create());

    [Fact]
    public void 建物は画面中央に描かれ背景は空色()
    {
        var m = Model();
        var (min, max) = m.Mesh.Bounds();
        var cam = Camera.Preset("南東", min, max);
        var fb = SoftwareRenderer.Render(m.Mesh, cam, 320, 240, new RenderOptions());
        Assert.Equal(320, fb.Width);
        Assert.True(fb.Depth[120 * 320 + 160] < float.MaxValue);   // 中央は建物
        Assert.Equal(float.MaxValue, fb.Depth[2 * 320 + 2]);        // 隅は空
        uint sky = fb.Get(2, 2);
        Assert.True((sky & 0xFF) > ((sky >> 16) & 0xFF));            // 青 > 赤
    }

    [Fact]
    public void 手前の面が奥の面を隠す()
    {
        var mesh = new Mesh();
        // 奥 (y=+5) に赤、手前 (y=-5) に緑。カメラは南から
        mesh.AddQuad(new(-1, 5, 0), new(1, 5, 0), new(1, 5, 2), new(-1, 5, 2), 0xFFFF0000, SurfaceKind.Wall);
        mesh.AddQuad(new(-1, -5, 0), new(1, -5, 0), new(1, -5, 2), new(-1, -5, 2), 0xFF00FF00, SurfaceKind.Wall);
        var cam = new Camera { Target = new(0, 0, 1), Yaw = 180, Pitch = 0, Distance = 30 };
        var opt = new RenderOptions { Mode = RenderMode.Shaded, Shadows = false, FlatColors = true, Background = 0xFF000000 };
        var fb = SoftwareRenderer.Render(mesh, cam, 101, 101, opt);
        uint c = fb.Get(50, 50);
        Assert.True(((c >> 8) & 0xFF) > 150 && ((c >> 16) & 0xFF) < 50, $"{c:X8}");
    }

    [Fact]
    public void 影が落ちると地面が暗くなる()
    {
        var mesh = SceneBuilder.Ground(30, 10);
        var box = BuildingGenerator.Generate(new BuildingParameters { Width = 6, Depth = 6, Floors = 5, FloorHeight = 3, FirstFloorHeight = 3, EaveDepth = 0 });
        mesh.Append(box.Mesh);
        var cam = new Camera { Target = new(0, 0, 0), Yaw = 180, Pitch = 89.9, Distance = 80, Orthographic = true };
        var sun = new Vec3(0, -0.5, 0.8).Normalized(); // 南から → 影は北へ
        var opt = new RenderOptions { Mode = RenderMode.Shaded, SunDirection = sun };
        var fb = SoftwareRenderer.Render(mesh, cam, 200, 200, opt);
        // 真上から: 画面の上 = 北。建物のすぐ北 (画面の上側) と南を比べる
        double scale = 100 / cam.OrthoHalfHeight;
        int yNorth = (int)(100 - 8 * scale), ySouth = (int)(100 + 8 * scale);
        uint n = fb.Get(100, yNorth), s = fb.Get(100, ySouth);
        Assert.True(((n >> 8) & 0xFF) + 20 < ((s >> 8) & 0xFF), $"north {n:X8} south {s:X8}");
    }

    [Fact]
    public void 日の当たる壁に自分の影の縞模様が出ない()
    {
        // シャドウアクネ (自己影の縞) の再発防止: 遮るもののない南面は一様な明るさになるはず
        var box = BuildingGenerator.Generate(new BuildingParameters { Width = 30, Depth = 20, Floors = 10, FloorHeight = 3, FirstFloorHeight = 3, EaveDepth = 0, WindowRatio = 0 });
        var mesh = SceneBuilder.Ground(120, 10);
        mesh.Append(box.Mesh);
        var cam = new Camera { Target = new(0, 0, 15), Yaw = 200, Pitch = 10, Distance = 120 };
        var sun = new Vec3(0.3, -0.6, 0.6).Normalized();
        var fb = SoftwareRenderer.Render(mesh, cam, 400, 300, new RenderOptions { Mode = RenderMode.Shaded, SunDirection = sun });
        var greens = new List<int>();
        for (int y = 120; y < 180; y++)
            for (int x = 170; x < 230; x++) greens.Add((int)((fb.Get(x, y) >> 8) & 0xFF));
        Assert.True(greens.Max() - greens.Min() <= 6, $"min {greens.Min()} max {greens.Max()}");
    }

    [Fact]
    public void 高画質モードは同じ大きさで返る()
    {
        var m = Model();
        var (min, max) = m.Mesh.Bounds();
        var fb = SoftwareRenderer.Render(m.Mesh, Camera.Preset("鳥瞰", min, max), 200, 150, new RenderOptions { Supersample = 2 });
        Assert.Equal(200, fb.Width);
        Assert.Equal(150, fb.Height);
        Assert.True(fb.ElapsedMs > 0);
    }

    [Theory]
    [InlineData(RenderMode.Wireframe)]
    [InlineData(RenderMode.XRay)]
    [InlineData(RenderMode.Shaded)]
    public void すべての表示モードで描ける(RenderMode mode)
    {
        var m = Model();
        var (min, max) = m.Mesh.Bounds();
        var fb = SoftwareRenderer.Render(m.Mesh, Camera.Preset("北西", min, max), 160, 120, new RenderOptions { Mode = mode, Background = 0xFFFFFFFF });
        Assert.Contains(fb.Pixels, px => (uint)px != 0xFFFFFFFF);
    }

    [Fact]
    public void 立面図の陰線処理で裏側の線は消える()
    {
        var m = BuildingGenerator.Generate(new BuildingParameters { Width = 20, Depth = 10, Floors = 2, EaveDepth = 0, WindowRatio = 0.3, Span = 5 });
        var front = SoftwareRenderer.VisibleEdges(m.Mesh, Exporters.ElevationCamera(m, 0));
        // 側面の窓は真横から見ると外形線に重なるので、外形線の内側にある窓枠だけ数える
        int windowsFront = front.Count(s => s.Kind == EdgeKind.Window && Math.Abs(s.A.X) < 9.9 && Math.Abs(s.B.X) < 9.9);
        // 正面から見える窓は正面の 4 スパン × 2 階 = 8 枚 (窓枠1枚=4本)。裏の窓は見えない
        Assert.InRange(windowsFront, 8 * 4, 8 * 4 + 4);
        Assert.All(front, s => Assert.InRange(s.A.X, -10.2, 10.2));
    }

    [Fact]
    public void OBJとMTLを書き出せる()
    {
        var m = Model();
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "b.obj");
        Exporters.WriteObj(m.Mesh, path);
        var lines = File.ReadAllLines(path);
        Assert.Equal(m.Mesh.Tris.Count * 3, lines.Count(l => l.StartsWith("v ")));
        Assert.Equal(m.Mesh.Tris.Count, lines.Count(l => l.StartsWith("f ")));
        Assert.Contains("newmtl Window", File.ReadAllText(Path.Combine(dir, "b.mtl")));
    }

    [Fact]
    public void バイナリSTLのサイズは三角形数どおり()
    {
        var m = Model();
        var path = Path.GetTempFileName();
        Exporters.WriteStl(m.Mesh, path);
        Assert.Equal(84 + 50L * m.Mesh.Tris.Count, new FileInfo(path).Length);
    }

    [Fact]
    public void DXFに配置図と立面図が入る()
    {
        var m = Model();
        var path = Path.GetTempFileName();
        Exporters.WriteDxf(m, path);
        var text = File.ReadAllText(path, DxfWriter.FileEncoding);
        Assert.StartsWith("0\nSECTION", text);
        Assert.EndsWith("0\nEOF\n", text);
        Assert.Contains("\nBUILDING\n", text);
        Assert.Contains("\nELEVATION\n", text);
        Assert.Contains("正面立面図", text);
    }

    [Fact]
    public void CSVはBOM付きでカンマを含む値を囲む()
    {
        var path = Path.GetTempFileName();
        Exporters.WriteCsv(path, new[] { "名前", "値" }, new[] { new object[] { "a,b", 1.23456 } });
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Contains("\"a,b\",1.235", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void 周辺建物は押し出され計画地に重なるものは除かれる()
    {
        var m = Model();
        var list = new List<NeighborBuilding>
        {
            new() { Footprint = new() { new(40, 40), new(50, 40), new(50, 50), new(40, 50) }, Height = 20 },
            new() { Footprint = new() { new(-5, -5), new(5, -5), new(5, 5), new(-5, 5) }, Height = 9 }, // 計画地の真上
        };
        var mesh = SceneBuilder.Neighbors(list, m, out int excluded);
        Assert.Equal(1, excluded);
        Assert.Equal(20, mesh.Bounds().Max.Z, 9);
        Assert.Equal(4 * 2 + 2, mesh.Tris.Count);
    }

    [Fact]
    public void ヒートマップの色は青から赤へ()
    {
        uint lo = ColorMaps.Heat(0), hi = ColorMaps.Heat(1);
        Assert.True((lo & 0xFF) > ((lo >> 16) & 0xFF));
        Assert.True(((hi >> 16) & 0xFF) > (hi & 0xFF));
        Assert.Equal(ColorMaps.Heat(1), ColorMaps.Heat(5));
    }
}
