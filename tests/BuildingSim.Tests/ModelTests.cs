using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;

namespace BuildingSim.Tests;

public class ModelTests
{
    static BuildingParameters Box(FootprintShape shape = FootprintShape.Rectangle, RoofType roof = RoofType.Flat) => new()
    {
        Shape = shape, Roof = roof, Width = 20, Depth = 10, Floors = 3, FirstFloorHeight = 4, FloorHeight = 3,
        WindowRatio = 0.3, EaveDepth = 0, Span = 5, FrontAzimuth = 180, WingRatio = 0.4,
    };

    [Theory]
    [InlineData(FootprintShape.Rectangle, 200)]
    [InlineData(FootprintShape.LShape, 20 * 4 + 4 * 6)]            // 翼幅 t = 0.4×10 = 4
    [InlineData(FootprintShape.UShape, 20 * 4 + 2 * 4 * 6)]
    [InlineData(FootprintShape.Courtyard, 200 - 12 * 2)]          // 穴 (20-8)×(10-8)
    public void 平面形状の面積が幾何学どおり(FootprintShape shape, double expected)
    {
        var fp = Footprint.Create(Box(shape));
        Assert.Equal(expected, fp.Area, 6);
        Assert.Equal(expected, fp.Parts.Sum(Polygon2.SignedArea), 6); // 床の分割も同じ面積
    }

    [Fact]
    public void 楕円の面積はπabに近い()
    {
        var fp = Footprint.Create(Box(FootprintShape.Ellipse));
        Assert.InRange(fp.Area, Math.PI * 10 * 5 * 0.97, Math.PI * 10 * 5);
    }

    [Theory]
    [InlineData(FootprintShape.Rectangle)]
    [InlineData(FootprintShape.LShape)]
    [InlineData(FootprintShape.UShape)]
    [InlineData(FootprintShape.Courtyard)]
    [InlineData(FootprintShape.Ellipse)]
    public void 陸屋根の外皮は閉じた立体で体積が面積x高さ(FootprintShape shape)
    {
        var m = BuildingGenerator.Generate(Box(shape));
        // 外壁 + 窓 + 屋根 + 最下階床 だけで閉じた立体になるはず
        var v = m.Mesh.SignedVolume(t => t.Kind is SurfaceKind.Wall or SurfaceKind.Window or SurfaceKind.Roof ||
                                          (t.Kind == SurfaceKind.Slab && t.Normal.Z < -0.9));
        Assert.Equal(m.BuildingArea * 10, v, 3);
        Assert.Equal(10, m.WallTop, 9);
    }

    [Fact]
    public void 窓面積率がパラメーターに一致する()
    {
        var m = BuildingGenerator.Generate(Box());
        Assert.Equal(0.3, m.WindowToWallRatio, 2);
        var none = BuildingGenerator.Generate(Clone(Box(), p => p.WindowRatio = 0));
        Assert.Equal(0, none.WindowArea);
        Assert.DoesNotContain(none.Mesh.Tris, t => t.Kind == SurfaceKind.Window);
    }

    [Fact]
    public void 外壁の区画はスパンと階数で割り付けられる()
    {
        var m = BuildingGenerator.Generate(Box());
        // 周長 60m / スパン5m = 12 区画 × 3 階
        Assert.Equal(36, m.Cells.Count(c => c.Kind == SurfaceKind.Wall));
        Assert.Equal(2 * (20 + 10) * 10, m.WallArea, 6);
        Assert.All(m.Cells, c => Assert.Equal(m.Cells.IndexOf(c), c.Id));
    }

    [Theory]
    [InlineData(0, "北")]
    [InlineData(90, "東")]
    [InlineData(180, "南")]
    [InlineData(225, "南西")]
    public void 正面の方位に合わせて回転する(double az, string expected)
    {
        var m = BuildingGenerator.Generate(Clone(Box(), p => p.FrontAzimuth = az));
        // ローカルの正面 (-y) 側の最下階の区画
        var front = m.Cells.Where(c => c.Kind == SurfaceKind.Wall && c.Floor == 0)
                           .OrderByDescending(c => c.Normal.Dot(Dir(az))).First();
        Assert.Equal(expected, front.Orientation);
    }

    static Vec3 Dir(double az) => new(Math.Sin(az * Math.PI / 180), Math.Cos(az * Math.PI / 180), 0);

    [Theory]
    [InlineData(RoofType.Gable)]
    [InlineData(RoofType.Hip)]
    [InlineData(RoofType.Shed)]
    public void 勾配屋根は壁より高くなり屋根の区画ができる(RoofType roof)
    {
        var m = BuildingGenerator.Generate(Box(roof: roof));
        Assert.True(m.MaxHeight > m.WallTop + 0.5);
        Assert.Contains(m.Cells, c => c.Kind == SurfaceKind.Roof && c.Normal.Z > 0.2);
        Assert.All(m.Cells.Where(c => c.Kind == SurfaceKind.Roof), c => Assert.True(c.Normal.Z > 0));
    }

    [Fact]
    public void 寄棟の屋根の高さは短辺の半分x勾配()
    {
        var m = BuildingGenerator.Generate(Clone(Box(roof: RoofType.Hip), p => p.RoofPitch = 5));
        Assert.Equal(10 + 5 * 0.5, m.MaxHeight, 6);
    }

    [Fact]
    public void 矩形以外の勾配屋根は陸屋根に丸めて注記する()
    {
        var m = BuildingGenerator.Generate(Box(FootprintShape.LShape, RoofType.Gable));
        Assert.Equal(RoofType.Flat, m.Params.Roof);
        Assert.Contains(m.Notes, n => n.Contains("陸屋根"));
    }

    [Fact]
    public void 範囲外の値は丸めて注記する()
    {
        var notes = new List<string>();
        var p = Clone(Box(), x => { x.Floors = 999; x.WindowRatio = 2; x.FrontAzimuth = -90; }).Normalized(notes);
        Assert.Equal(60, p.Floors);
        Assert.Equal(0.8, p.WindowRatio);
        Assert.Equal(270, p.FrontAzimuth);
        Assert.Equal(2, notes.Count);
    }

    [Fact]
    public void 庇は外に張り出す()
    {
        var m = BuildingGenerator.Generate(Clone(Box(), p => p.EaveDepth = 1.0));
        var (min, max) = m.Mesh.Bounds();
        Assert.Equal(-11, min.X, 6); // 20m の半分 + 1m
        Assert.Contains(m.Mesh.Tris, t => t.Kind == SurfaceKind.Eave);
    }

    [Fact]
    public void パラメーターはJSONで往復できる()
    {
        var p = Presets.All[3].Create();
        var q = BuildingParameters.FromJson(p.ToJson());
        Assert.Equal(p.ToJson(), q.ToJson());
        Assert.Contains("\"LShape\"", p.ToJson());
    }

    [Fact]
    public void すべてのプリセットが生成できる()
    {
        foreach (var (name, create) in Presets.All)
        {
            var m = BuildingGenerator.Generate(create());
            Assert.True(m.Mesh.Tris.Count > 20, name);
            Assert.True(m.Cells.Count > 4, name);
            Assert.Empty(m.Notes);
        }
    }

    [Fact]
    public void 耳切り法で凹多角形を分割できる()
    {
        var l = new List<Vec2> { new(0, 0), new(4, 0), new(4, 1), new(1, 1), new(1, 3), new(0, 3) };
        var tris = Polygon2.Triangulate(l);
        Assert.Equal(4, tris.Count);
        Assert.Equal(6, tris.Sum(t => Math.Abs(Polygon2.SignedArea(new[] { l[t.A], l[t.B], l[t.C] }))), 9);
    }

    internal static BuildingParameters Clone(BuildingParameters p, Action<BuildingParameters> edit)
    {
        var c = p.Clone(); edit(c); return c;
    }
}
