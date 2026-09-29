using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.Model;

/// <summary>
/// 日射・熱負荷の集計単位となる外皮の区画 (外壁1スパン×1階分、または屋根の1区画)。
/// </summary>
public sealed class SurfaceCell
{
    public int Id { get; init; }
    public SurfaceKind Kind { get; init; }       // Wall または Roof
    public int Floor { get; init; }              // 0 始まり
    public Vec3 Center { get; init; }
    public Vec3 Normal { get; init; }
    public double Area { get; init; }            // 区画の全面積 (窓を含む)
    public double WindowArea { get; init; }
    public Vec3[] Samples { get; init; } = Array.Empty<Vec3>();

    public double OpaqueArea => Area - WindowArea;

    /// <summary>法線の方位 (8方位 + 屋根)。</summary>
    public string Orientation => OrientationOf(Normal);

    public static string OrientationOf(Vec3 n)
    {
        if (n.Z > 0.7) return "屋根";
        if (n.Z < -0.7) return "床下";
        var az = (Math.Atan2(n.X, n.Y) * 180 / Math.PI + 360) % 360;
        string[] names = { "北", "北東", "東", "南東", "南", "南西", "西", "北西" };
        return names[(int)Math.Round(az / 45) % 8];
    }
}

/// <summary>生成済みの建物。</summary>
public sealed class BuildingModel
{
    public required BuildingParameters Params { get; init; }
    public required Mesh Mesh { get; init; }
    public required List<SurfaceCell> Cells { get; init; }
    /// <summary>回転後 (実座標) の平面形状。Rings[0] が外周。</summary>
    public required List<List<Vec2>> WorldRings { get; init; }
    public required Footprint LocalFootprint { get; init; }
    /// <summary>各階の床レベル (Floors+1 個。最後は最上階の天井 = 外壁の頂部)。</summary>
    public required double[] Levels { get; init; }
    public required double RotationDegrees { get; init; }
    public List<string> Notes { get; init; } = new();

    public double BuildingArea => LocalFootprint.Area;
    public double TotalFloorArea => BuildingArea * Params.Floors;
    public double WallTop => Levels[^1];
    public double MaxHeight => Mesh.Bounds().Max.Z;
    public double Volume => BuildingArea * WallTop;
    public double WallArea => Cells.Where(c => c.Kind == SurfaceKind.Wall).Sum(c => c.Area);
    public double WindowArea => Cells.Sum(c => c.WindowArea);
    public double OpaqueWallArea => WallArea - WindowArea;
    public double WindowToWallRatio => WallArea > 0 ? WindowArea / WallArea : 0;

    /// <summary>ローカル座標 → 実座標 (建物の向きで回転)。</summary>
    public Vec2 ToWorld(Vec2 local) => local.Rotate(RotationDegrees);
    public Vec2 ToLocal(Vec2 world) => world.Rotate(-RotationDegrees);
}
