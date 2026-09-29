using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;

namespace BuildingSim.Core.Cost;

/// <summary>積算 (数量拾い) の1行。</summary>
public sealed record QuantityItem(
    string Code,        // 単価表と工程を結び付けるキー (例 "K01")
    string Category,    // 工種
    string Name,        // 項目
    string Spec,        // 仕様
    double Quantity,
    string Unit,
    string Basis);      // 算出根拠 (式)

/// <summary>積算の結果。</summary>
public sealed class QuantityResult
{
    public List<QuantityItem> Items { get; } = new();
    public double FloorArea { get; init; }
    public double BuildingArea { get; init; }
    public double Perimeter { get; init; }
    public double Height { get; init; }
    public int PileCount { get; init; }
    public double PileLength { get; init; }
    public int WindowCount { get; init; }
    public int ElevatorCount { get; init; }

    public double Qty(string code) => Items.FirstOrDefault(i => i.Code == code)?.Quantity ?? 0;
    public bool Has(string code) => Items.Any(i => i.Code == code && i.Quantity > 0);

    /// <summary>工種の並び順 (見積書・工程と共通)。</summary>
    public static readonly string[] CategoryOrder =
    {
        "仮設工事", "土工事", "杭・地業工事", "基礎工事", "躯体工事", "屋根・防水工事", "外装工事", "建具工事",
        "断熱工事", "内装工事", "電気設備工事", "給排水衛生設備工事", "空調換気設備工事", "昇降機設備工事", "外構工事",
    };
}

/// <summary>
/// 3D モデルの寸法から工事数量を概算する (学習用の「概算積算」)。
/// 実務の積算 (公共建築数量積算基準など) は図面の部材ごとに拾うが、ここでは
/// 「延床面積あたりのコンクリート量」のような公開資料でよく紹介される歩掛り係数で近似する。
/// </summary>
public static class QuantityTakeoff
{
    public static QuantityResult Run(BuildingModel m)
    {
        var p = m.Params;
        double A = m.BuildingArea, F = m.TotalFloorArea, H = m.MaxHeight;
        double perim = m.WorldRings.Sum(r => RingLength(r));
        double outerPerim = RingLength(m.WorldRings[0]);
        double siteArea = p.SiteWidth * p.SiteDepth, sitePerim = 2 * (p.SiteWidth + p.SiteDepth);
        double floorArea1 = A;
        int n = p.Floors;

        // 杭: 4階以上か軟弱地盤なら杭基礎とする (1本 / 25m²、長さは地盤で変える)
        bool piles = n >= 4 || p.Soil == SoilType.Type3;
        int pileCount = piles ? Math.Max(4, (int)Math.Ceiling(A / 25)) : 0;
        double pileLen = p.Soil switch { SoilType.Type1 => 8, SoilType.Type2 => 20, _ => 35 };
        int windows = m.Cells.Count(c => c.WindowArea > 0);
        int evs = (n >= 4 || (n >= 3 && p.Use != BuildingUse.House)) ? Math.Max(1, (int)Math.Ceiling(F / 3000)) : 0;

        var r = new QuantityResult
        {
            FloorArea = F, BuildingArea = A, Perimeter = perim, Height = H,
            PileCount = pileCount, PileLength = piles ? pileLen : 0, WindowCount = windows, ElevatorCount = evs,
        };
        void Add(string code, string cat, string name, string spec, double q, string unit, string basis)
        {
            if (q > 0) r.Items.Add(new QuantityItem(code, cat, name, spec, Math.Round(q, 2), unit, basis));
        }

        // ---- 仮設
        Add("T01", "仮設工事", "仮囲い", "鋼板 H=3m", sitePerim, "m", $"敷地の周長 2×({p.SiteWidth:0.#}+{p.SiteDepth:0.#})");
        double scaffold = (outerPerim + 8) * (H + 1.5);
        Add("T02", "仮設工事", "外部足場", "枠組足場", scaffold, "m²", $"(外周 {outerPerim:0.0}m + 8m) × (最高高さ {H:0.0}m + 1.5m)");
        Add("T03", "仮設工事", "養生シート", "メッシュシート", scaffold, "m²", "外部足場と同じ面積");
        Add("T04", "仮設工事", "仮設電気・給排水", "工事用", F, "m²", "延床面積");

        // ---- 土工事
        double depth = p.Structure switch { StructureType.Wood => 0.6, StructureType.Steel => 1.8, _ => 2.2 } + 0.1 * Math.Max(0, n - 5);
        double dig = (A + outerPerim * 1.0 + 4) * depth;
        Add("E01", "土工事", "根切り", $"深さ {depth:0.0}m", dig, "m³", $"(建築面積 {A:0} + 外周×1m の余掘り + 4) × 深さ {depth:0.0}m");
        Add("E02", "土工事", "埋戻し", "発生土", dig * 0.4, "m³", "根切り量 × 0.4");
        Add("E03", "土工事", "残土処分", "場外搬出", dig * 0.6, "m³", "根切り量 − 埋戻し量");

        // ---- 杭・基礎
        if (piles)
            Add("P01", "杭・地業工事", "既製コンクリート杭", $"L={pileLen:0}m × {pileCount}本", pileCount * pileLen, "m",
                $"{(n >= 4 ? "4階以上" : "軟弱地盤")}のため杭基礎: 建築面積 {A:0}m² ÷ 25m²/本 = {pileCount}本 × 長さ {pileLen:0}m ({Catalog.SoilName(p.Soil)})");
        double fcRate = p.Structure switch { StructureType.Wood => 0.25, StructureType.Steel => 0.6, _ => 0.8 } + 0.02 * n;
        double fc = A * fcRate;
        Add("F01", "基礎工事", "基礎コンクリート", p.Structure == StructureType.Wood ? "べた基礎 Fc21" : "Fc24", fc, "m³", $"建築面積 × {fcRate:0.00} m³/m²");
        Add("F02", "基礎工事", "基礎鉄筋", "SD295/SD345", fc * 0.10, "t", "基礎コンクリート × 0.10 t/m³");
        Add("F03", "基礎工事", "基礎型枠", "合板型枠", fc * 3.0, "m²", "基礎コンクリート × 3.0 m²/m³");

        // ---- 躯体
        switch (p.Structure)
        {
            case StructureType.RC:
                double c = F * 0.85;
                Add("K01", "躯体工事", "躯体コンクリート", "Fc24〜30", c, "m³", $"延床面積 {F:0} × 0.85 m³/m²");
                Add("K02", "躯体工事", "躯体鉄筋", "SD345", c * 0.12, "t", "コンクリート × 0.12 t/m³");
                Add("K03", "躯体工事", "躯体型枠", "合板型枠", c * 7.0, "m²", "コンクリート × 7.0 m²/m³");
                break;
            case StructureType.Steel:
                double st = F * (0.10 + 0.004 * n);
                Add("K11", "躯体工事", "鉄骨 (製作・建方)", "SN490 他", st, "t", $"延床面積 × (0.10 + 0.004 × {n}階) t/m²");
                Add("K12", "躯体工事", "デッキプレート", "合成スラブ用", F, "m²", "延床面積");
                Add("K13", "躯体工事", "床コンクリート", "Fc21", F * 0.13, "m³", "延床面積 × 0.13 m³/m²");
                if (n >= 3) Add("K14", "躯体工事", "耐火被覆", "吹付ロックウール", st * 25, "m²", "鉄骨量 × 25 m²/t (3階以上)");
                break;
            default:
                Add("K21", "躯体工事", "構造材 (プレカット)", "集成材・製材", F * 0.18, "m³", "延床面積 × 0.18 m³/m²");
                Add("K22", "躯体工事", "構造用合板", "24mm 床・9mm 壁", F * 1.2, "m²", "延床面積 × 1.2");
                Add("K23", "躯体工事", "接合金物", "一式", F, "m²", "延床面積");
                break;
        }

        // ---- 屋根
        double roofArea = m.Cells.Where(c => c.Kind == SurfaceKind.Roof).Sum(c => c.Area);
        if (p.Roof == RoofType.Flat)
            Add("R01", "屋根・防水工事", "屋上防水", "改質アスファルトシート", roofArea, "m²", "屋根区画の面積");
        else
        {
            Add("R02", "屋根・防水工事", "屋根葺き", "ガルバリウム鋼板", roofArea, "m²", "勾配なりの屋根面積 (軒の出を含む)");
            Add("R03", "屋根・防水工事", "軒樋・竪樋", "塩ビ", outerPerim + 4 * H, "m", "外周 + 竪樋 4本 × 高さ");
        }

        // ---- 外装・建具
        double opaque = m.Cells.Where(c => c.Kind == SurfaceKind.Wall).Sum(c => c.OpaqueArea);
        string finish = p.Structure switch { StructureType.Wood => "窯業系サイディング", StructureType.Steel => "押出成形セメント板", _ => "吹付タイル" };
        Add("X01", "外装工事", "外壁仕上げ", finish, opaque, "m²", "外壁面積 − 窓面積");
        if (p.EaveDepth >= 0.1)
        {
            int levels = p.Roof == RoofType.Flat ? n : n - 1;
            Add("X02", "外装工事", "庇・バルコニー", $"出 {p.EaveDepth:0.0}m", perim * levels, "m", $"外周 {perim:0.0}m × {levels} 段");
        }
        var gl = Catalog.Glazing(p.Glazing);
        Add("D01", "建具工事", "外部サッシ", gl.Name.Split('(', ')')[1], m.WindowArea, "m²", $"窓面積 (窓 {windows} 箇所)");
        Add("D02", "建具工事", "ガラス", gl.Name.Split(' ')[0], m.WindowArea, "m²", "窓面積");
        Add("D03", "建具工事", "内部建具", "扉", Math.Ceiling(F / 30), "箇所", "延床面積 ÷ 30m²");

        // ---- 断熱
        if (p.Insulation != InsulationGrade.None)
        {
            Add("N01", "断熱工事", "外壁断熱", Catalog.Insulation(p.Insulation).Name, opaque, "m²", "外壁面積 − 窓面積");
            Add("N02", "断熱工事", "屋根・天井断熱", Catalog.Insulation(p.Insulation).Name, A, "m²", "建築面積");
        }

        // ---- 内装
        Add("I01", "内装工事", "床仕上げ", p.Use == BuildingUse.Office ? "OAフロア+タイルカーペット" : "フローリング・長尺シート", F * 0.9, "m²", "延床面積 × 0.9 (壁・シャフト分を除く)");
        Add("I02", "内装工事", "壁仕上げ", "石膏ボード+クロス", F * 2.0, "m²", "延床面積 × 2.0 m²/m²");
        Add("I03", "内装工事", "天井仕上げ", "石膏ボード・岩綿吸音板", F * 0.9, "m²", "延床面積 × 0.9");
        if (p.Use == BuildingUse.House)
            Add("I04", "内装工事", "住宅設備機器", "キッチン・浴室・洗面・トイレ", 1, "戸", "戸建 1戸");
        else if (p.Use == BuildingUse.Apartment)
            Add("I04", "内装工事", "住宅設備機器", "キッチン・浴室・洗面・トイレ", Math.Floor(F * 0.8 / 70), "戸", "延床面積 × 0.8 (共用部を除く) ÷ 70m²/戸");

        // ---- 設備・外構
        Add("M01", "電気設備工事", "電気設備", Catalog.Use(p.Use).Name + "用", F, "m²", "延床面積");
        Add("M02", "給排水衛生設備工事", "給排水衛生設備", Catalog.Use(p.Use).Name + "用", F, "m²", "延床面積");
        Add("M03", "空調換気設備工事", "空調換気設備", Catalog.Use(p.Use).Name + "用", F, "m²", "延床面積");
        if (evs > 0) Add("M04", "昇降機設備工事", "エレベーター", $"{n}停止", evs, "台", $"延床面積 ÷ 3,000m² (切上げ)");
        Add("G01", "外構工事", "外構", "舗装・植栽", Math.Max(0, siteArea - floorArea1), "m²", "敷地面積 − 建築面積");
        return r;
    }

    public static double RingLength(IReadOnlyList<Vec2> ring)
    {
        double s = 0;
        for (int i = 0; i < ring.Count; i++) s += (ring[(i + 1) % ring.Count] - ring[i]).Length;
        return s;
    }
}
