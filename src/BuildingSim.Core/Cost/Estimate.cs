using BuildingSim.Core.Model;

namespace BuildingSim.Core.Cost;

public sealed class EstimateSettings
{
    /// <summary>地域・時期による補正 (1.0 = 基準)。</summary>
    public double RegionFactor { get; set; } = 1.0;
    /// <summary>共通仮設費 (直接工事費に対する率)。</summary>
    public double CommonTemporaryRate { get; set; } = 0.05;
    /// <summary>現場管理費 (直接工事費 + 共通仮設費 に対する率)。</summary>
    public double SiteManagementRate { get; set; } = 0.08;
    /// <summary>一般管理費等 (工事原価に対する率)。</summary>
    public double GeneralAdminRate { get; set; } = 0.07;
    public double TaxRate { get; set; } = 0.10;
    public EstimateSettings Clone() => (EstimateSettings)MemberwiseClone();
}

public sealed record EstimateLine(QuantityItem Item, double UnitPrice, bool Overridden)
{
    public double Amount => Math.Round(Item.Quantity * UnitPrice);
}

public sealed class EstimateResult
{
    public List<EstimateLine> Lines { get; } = new();
    public required EstimateSettings Settings { get; init; }
    public double FloorArea { get; init; }

    public double DirectCost => Lines.Sum(l => l.Amount);
    public double CommonTemporary => Math.Round(DirectCost * Settings.CommonTemporaryRate);
    public double SiteManagement => Math.Round((DirectCost + CommonTemporary) * Settings.SiteManagementRate);
    public double ConstructionCost => DirectCost + CommonTemporary + SiteManagement;   // 工事原価
    public double GeneralAdmin => Math.Round(ConstructionCost * Settings.GeneralAdminRate);
    public double Subtotal => ConstructionCost + GeneralAdmin;                         // 工事価格 (税抜)
    public double Tax => Math.Floor(Subtotal * Settings.TaxRate);
    public double Total => Subtotal + Tax;
    public double PerM2 => FloorArea > 0 ? Subtotal / FloorArea : 0;
    public double PerTsubo => PerM2 * 3.30579;

    /// <summary>工種別の小計 (工種の並び順どおり)。</summary>
    public List<(string Category, double Amount)> ByCategory() =>
        Lines.GroupBy(l => l.Item.Category)
             .Select(g => (g.Key, g.Sum(l => l.Amount)))
             .OrderBy(x => Array.IndexOf(QuantityResult.CategoryOrder, x.Key))
             .ToList();
}

/// <summary>
/// 数量 × 単価 で見積金額を出す。単価は「材料費 + 労務費 (材工共)」の学習用の概略値で、
/// 画面から上書きできる。諸経費は公共建築工事の積算で使われる「共通仮設費・現場管理費・一般管理費等」の
/// 3 区分の考え方にならい、率で計上する。
/// </summary>
public static class Estimator
{
    public static EstimateResult Run(QuantityResult q, BuildingParameters p, EstimateSettings s, IReadOnlyDictionary<string, double>? overrides = null)
    {
        var r = new EstimateResult { Settings = s.Clone(), FloorArea = q.FloorArea };
        foreach (var item in q.Items)
        {
            bool ov = overrides != null && overrides.TryGetValue(item.Code, out _);
            double price = ov ? overrides![item.Code] : DefaultUnitPrice(item.Code, p, q) * s.RegionFactor;
            r.Lines.Add(new EstimateLine(item, Math.Round(price), ov));
        }
        return r;
    }

    /// <summary>既定の単価 (円/単位、材工共)。学習用の概略値。</summary>
    public static double DefaultUnitPrice(string code, BuildingParameters p, QuantityResult q) => code switch
    {
        "T01" => 12_000,
        "T02" => 2_500,
        "T03" => 400,
        "T04" => 1_500,
        "E01" => 3_000,
        "E02" => 2_500,
        "E03" => 6_000,
        "P01" => 50_000,
        "F01" => 25_000,
        "F02" => 180_000,
        "F03" => 6_500,
        "K01" => 30_000,
        "K02" => 200_000,
        "K03" => 8_500,
        "K11" => 450_000,
        "K12" => 5_500,
        "K13" => 25_000,
        "K14" => 3_500,
        "K21" => 180_000,
        "K22" => 3_500,
        "K23" => 2_000,
        "R01" => 9_000,
        "R02" => 8_000,
        "R03" => 5_000,
        "X01" => p.Structure switch { StructureType.Wood => 7_000, StructureType.Steel => 18_000, _ => 4_500 },
        "X02" => 25_000,
        "D01" => p.Glazing switch { GlazingType.Single or GlazingType.Double => 40_000, GlazingType.LowEComposite => 55_000, _ => 65_000 },
        "D02" => p.Glazing switch
        {
            GlazingType.Single => 8_000, GlazingType.Double => 15_000, GlazingType.TripleLowE => 32_000, _ => 20_000,
        },
        "D03" => 80_000,
        "N01" => p.Insulation switch { InsulationGrade.Old1992 => 2_000, InsulationGrade.Standard2016 => 3_500, InsulationGrade.Zeh => 4_500, _ => 6_500 },
        "N02" => p.Insulation switch { InsulationGrade.Old1992 => 1_600, InsulationGrade.Standard2016 => 2_800, InsulationGrade.Zeh => 3_600, _ => 5_200 },
        "I01" => p.Use == BuildingUse.Office ? 12_000 : 7_000,
        "I02" => 4_500,
        "I03" => 7_000,
        "I04" => p.Use == BuildingUse.House ? 3_000_000 : 2_000_000,
        "M01" => p.Use switch { BuildingUse.House => 15_000, BuildingUse.Apartment => 25_000, BuildingUse.School => 30_000, _ => 35_000 },
        "M02" => p.Use switch { BuildingUse.House => 15_000, BuildingUse.Apartment => 25_000, BuildingUse.Retail => 20_000, _ => 15_000 },
        "M03" => p.Use switch { BuildingUse.House => 8_000, BuildingUse.Apartment => 12_000, BuildingUse.School => 30_000, BuildingUse.Retail => 45_000, _ => 40_000 },
        "M04" => 15_000_000 + 400_000 * p.Floors,
        "G01" => 8_000,
        _ => 0,
    };

    /// <summary>比較用の目安: 国土交通省「建築着工統計」の構造別 工事費予定額 (円/m²) を丸めた概略値。</summary>
    public static double StatisticsReferencePerM2(StructureType t) => t switch
    {
        StructureType.Wood => 200_000,
        StructureType.Steel => 300_000,
        _ => 350_000,
    };

    public const string StatisticsNote =
        "比較の目安は国土交通省「建築着工統計調査」の構造別 工事費予定額 (床面積あたり) を丸めた概略値です。最新値は e-Stat で確認してください。";
}
