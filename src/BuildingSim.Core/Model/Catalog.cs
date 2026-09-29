namespace BuildingSim.Core.Model;

/// <summary>構造種別ごとの学習用概略値。</summary>
public sealed record StructureInfo(
    string Name,
    uint WallColor,
    double UnitWeightKnPerM2,      // 床面積あたりの建物重量 (kN/m²)
    double StiffnessKnPerMmPerM2,  // 床面積あたりの層剛性 (kN/mm/m²)
    double HeatCapacityKjPerM2K,   // 床面積あたりの有効熱容量 (kJ/m²K)
    double PeriodCoefficient);     // 固有周期 T = H × 係数

public sealed record InsulationInfo(string Name, double UWall, double URoof, double UFloor);
public sealed record GlazingInfo(string Name, double U, double Shgc);
public sealed record UseInfo(string Name, double InternalGainWPerM2, double AirChangesPerHour);

/// <summary>
/// パラメーター選択肢と概略値の一覧。
/// 数値はすべて公開資料で一般に紹介されている代表的な値を丸めた「学習用の目安」で、設計には使えない。
/// </summary>
public static class Catalog
{
    public static StructureInfo Structure(StructureType t) => t switch
    {
        StructureType.Wood => new("木造", 0xFFD9C3A0, 3.5, 0.15, 110, 0.03),
        StructureType.Steel => new("鉄骨造 (S造)", 0xFFC9CED4, 7.0, 0.40, 165, 0.03),
        _ => new("鉄筋コンクリート造 (RC造)", 0xFFE2DDD2, 12.0, 1.00, 260, 0.02),
    };

    public static InsulationInfo Insulation(InsulationGrade g) => g switch
    {
        InsulationGrade.None => new("無断熱 (昭和55年以前相当)", 2.00, 2.00, 1.50),
        InsulationGrade.Old1992 => new("平成4年基準相当", 0.90, 0.60, 0.80),
        InsulationGrade.Standard2016 => new("省エネ基準 (断熱等級4相当)", 0.53, 0.24, 0.48),
        InsulationGrade.Zeh => new("ZEH水準 (断熱等級5相当)", 0.40, 0.20, 0.40),
        _ => new("HEAT20 G2 (断熱等級6相当)", 0.30, 0.17, 0.30),
    };

    public static GlazingInfo Glazing(GlazingType g) => g switch
    {
        GlazingType.Single => new("単板ガラス (アルミ枠)", 6.51, 0.79),
        GlazingType.Double => new("複層ガラス (アルミ枠)", 4.65, 0.79),
        GlazingType.LowEComposite => new("Low-E複層 (アルミ樹脂複合枠)", 2.33, 0.62),
        GlazingType.LowEResin => new("Low-E複層 (樹脂枠)", 1.90, 0.52),
        _ => new("Low-Eトリプル (樹脂枠)", 1.30, 0.40),
    };

    public static UseInfo Use(BuildingUse u) => u switch
    {
        BuildingUse.House => new("戸建住宅", 4, 0.5),
        BuildingUse.Apartment => new("集合住宅", 5, 0.5),
        BuildingUse.Office => new("事務所", 12, 1.0),
        BuildingUse.Retail => new("店舗", 18, 1.5),
        _ => new("学校", 8, 1.2),
    };

    public static string ShapeName(FootprintShape s) => s switch
    {
        FootprintShape.Rectangle => "矩形",
        FootprintShape.LShape => "L字形",
        FootprintShape.UShape => "コの字形",
        FootprintShape.Courtyard => "ロの字形 (中庭)",
        _ => "楕円形",
    };

    public static string RoofName(RoofType r) => r switch
    {
        RoofType.Flat => "陸屋根 (フラット)",
        RoofType.Gable => "切妻",
        RoofType.Hip => "寄棟",
        _ => "片流れ",
    };

    public static string SoilName(SoilType s) => s switch
    {
        SoilType.Type1 => "第1種地盤 (硬質)",
        SoilType.Type2 => "第2種地盤 (普通)",
        _ => "第3種地盤 (軟弱)",
    };

    /// <summary>地盤種別ごとの振動特性係数 Rt の折れ点周期 Tc (s)。</summary>
    public static double SoilTc(SoilType s) => s switch { SoilType.Type1 => 0.4, SoilType.Type2 => 0.6, _ => 0.8 };

    public const uint GlassColor = 0xFF5F87AA;
    public const uint PitchedRoofColor = 0xFF5B6068;
    public const uint FlatRoofColor = 0xFFB9B9B4;
    public const uint SlabColor = 0xFFA8A8A8;
    public const uint EaveColor = 0xFFF0F0EC;
    public const uint GroundColor = 0xFFA9BF94;
    public const uint NeighborColor = 0xFFB4B6BE;

    /// <summary>数値の出典の考え方 (画面の解説欄に表示する)。</summary>
    public const string SourceNote =
        "U値・日射熱取得率・重量・剛性などは、国土交通省の省エネ基準解説や建築研究所の公開資料、" +
        "建築基準法施行令第88条・昭和55年建設省告示第1793号などで一般に紹介されている代表値を丸めた学習用の目安です。" +
        "実際の設計・確認申請には使えません。";
}

/// <summary>画面の「プリセット」。</summary>
public static class Presets
{
    public static IReadOnlyList<(string Name, Func<BuildingParameters> Create)> All { get; } = new List<(string, Func<BuildingParameters>)>
    {
        ("戸建住宅 (木造2階・切妻)", () => new BuildingParameters
        {
            Use = BuildingUse.House, Structure = StructureType.Wood, Shape = FootprintShape.Rectangle,
            Width = 10, Depth = 8, Floors = 2, FirstFloorHeight = 2.9, FloorHeight = 2.8,
            Roof = RoofType.Gable, RoofPitch = 4, WindowRatio = 0.25, EaveDepth = 0.6, Span = 1.82,
            Insulation = InsulationGrade.Standard2016, Glazing = GlazingType.LowEComposite,
            SiteWidth = 16, SiteDepth = 14,
        }),
        ("中層マンション (RC 8階)", () => new BuildingParameters
        {
            Use = BuildingUse.Apartment, Structure = StructureType.RC, Shape = FootprintShape.Rectangle,
            Width = 42, Depth = 12, Floors = 8, FirstFloorHeight = 3.2, FloorHeight = 3.0,
            Roof = RoofType.Flat, WindowRatio = 0.4, EaveDepth = 1.5, Span = 6,
            Insulation = InsulationGrade.Standard2016, Glazing = GlazingType.Double,
            SiteWidth = 60, SiteDepth = 30,
        }),
        ("オフィスビル (S造 12階)", () => new BuildingParameters
        {
            Use = BuildingUse.Office, Structure = StructureType.Steel, Shape = FootprintShape.Rectangle,
            Width = 36, Depth = 24, Floors = 12, FirstFloorHeight = 5, FloorHeight = 4,
            Roof = RoofType.Flat, WindowRatio = 0.55, EaveDepth = 0.5, Span = 7.2,
            Insulation = InsulationGrade.Standard2016, Glazing = GlazingType.LowEComposite,
            SiteWidth = 60, SiteDepth = 45,
        }),
        ("学校 (RC 4階・L字)", () => new BuildingParameters
        {
            Use = BuildingUse.School, Structure = StructureType.RC, Shape = FootprintShape.LShape,
            Width = 60, Depth = 40, WingRatio = 0.3, Floors = 4, FirstFloorHeight = 3.8, FloorHeight = 3.6,
            Roof = RoofType.Flat, WindowRatio = 0.45, EaveDepth = 1.0, Span = 8,
            SiteWidth = 90, SiteDepth = 70,
        }),
        ("中庭型商業施設 (S造 3階・ロの字)", () => new BuildingParameters
        {
            Use = BuildingUse.Retail, Structure = StructureType.Steel, Shape = FootprintShape.Courtyard,
            Width = 50, Depth = 40, WingRatio = 0.3, Floors = 3, FirstFloorHeight = 5.5, FloorHeight = 4.5,
            Roof = RoofType.Flat, WindowRatio = 0.3, EaveDepth = 2.0, Span = 9,
            SiteWidth = 80, SiteDepth = 70,
        }),
        ("円形タワー (RC 20階)", () => new BuildingParameters
        {
            Use = BuildingUse.Apartment, Structure = StructureType.RC, Shape = FootprintShape.Ellipse,
            Width = 30, Depth = 30, Floors = 20, FirstFloorHeight = 4.5, FloorHeight = 3.2,
            Roof = RoofType.Flat, WindowRatio = 0.45, EaveDepth = 1.2, Span = 4.5,
            SiteWidth = 70, SiteDepth = 70,
        }),
    };
}
