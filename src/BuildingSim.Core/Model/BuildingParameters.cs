using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuildingSim.Core.Model;

public enum BuildingUse { House, Apartment, Office, Retail, School }
public enum StructureType { Wood, Steel, RC }
public enum FootprintShape { Rectangle, LShape, UShape, Courtyard, Ellipse }
public enum RoofType { Flat, Gable, Hip, Shed }
public enum InsulationGrade { None, Old1992, Standard2016, Zeh, Heat20G2 }
public enum GlazingType { Single, Double, LowEComposite, LowEResin, TripleLowE }
public enum SoilType { Type1, Type2, Type3 }

/// <summary>
/// 画面で選ぶパラメーター一式。学習用なので値の妥当性は「絵として破綻しない範囲」に丸めるだけで、
/// 法規・構造的な正しさは保証しない。
/// </summary>
public sealed class BuildingParameters
{
    // ---- 建物形状 ----
    public BuildingUse Use { get; set; } = BuildingUse.Office;
    public StructureType Structure { get; set; } = StructureType.Steel;
    public FootprintShape Shape { get; set; } = FootprintShape.Rectangle;
    /// <summary>間口 (m)。回転前のローカル x 方向 = 正面の幅。</summary>
    public double Width { get; set; } = 30;
    /// <summary>奥行 (m)。</summary>
    public double Depth { get; set; } = 18;
    /// <summary>L字・コの字・ロの字の翼の太さ (短辺に対する比率)。</summary>
    public double WingRatio { get; set; } = 0.4;
    public int Floors { get; set; } = 6;
    public double FirstFloorHeight { get; set; } = 4.5;
    public double FloorHeight { get; set; } = 3.8;
    public RoofType Roof { get; set; } = RoofType.Flat;
    /// <summary>屋根勾配 (寸 = 水平10に対する立ち上がり)。</summary>
    public double RoofPitch { get; set; } = 4;
    /// <summary>窓面積率 (外壁面積に対する窓の割合 0〜0.8)。</summary>
    public double WindowRatio { get; set; } = 0.35;
    /// <summary>庇・バルコニー・軒の出 (m)。</summary>
    public double EaveDepth { get; set; } = 0.6;
    /// <summary>柱スパン = 外壁を区切る間隔 (m)。日射ヒートマップのセルの大きさにもなる。</summary>
    public double Span { get; set; } = 6;
    /// <summary>正面の向き (方位角。0=北, 90=東, 180=南, 270=西)。</summary>
    public double FrontAzimuth { get; set; } = 180;

    // ---- 外皮 ----
    public InsulationGrade Insulation { get; set; } = InsulationGrade.Standard2016;
    public GlazingType Glazing { get; set; } = GlazingType.Double;

    // ---- 敷地 ----
    public string LocationName { get; set; } = "東京 (千代田区)";
    public double Latitude { get; set; } = 35.6812;
    public double Longitude { get; set; } = 139.7671;
    public double SiteWidth { get; set; } = 50;
    public double SiteDepth { get; set; } = 40;
    public double SeismicZ { get; set; } = 1.0;
    public SoilType Soil { get; set; } = SoilType.Type2;

    public double TotalHeightOfWalls => FirstFloorHeight + FloorHeight * Math.Max(0, Floors - 1);

    public BuildingParameters Clone() => (BuildingParameters)MemberwiseClone();

    /// <summary>範囲外の値を丸めたコピーを返し、丸めた内容を notes に積む。</summary>
    public BuildingParameters Normalized(List<string> notes)
    {
        var p = Clone();
        p.Width = Clamp(p.Width, 4, 200, "間口", notes);
        p.Depth = Clamp(p.Depth, 4, 200, "奥行", notes);
        p.WingRatio = Clamp(p.WingRatio, 0.2, 0.45, "翼幅比", notes);
        p.Floors = (int)Clamp(p.Floors, 1, 60, "階数", notes);
        p.FirstFloorHeight = Clamp(p.FirstFloorHeight, 2.4, 8, "1階階高", notes);
        p.FloorHeight = Clamp(p.FloorHeight, 2.4, 6, "基準階高", notes);
        p.RoofPitch = Clamp(p.RoofPitch, 0.5, 12, "屋根勾配", notes);
        p.WindowRatio = Clamp(p.WindowRatio, 0, 0.8, "窓面積率", notes);
        p.EaveDepth = Clamp(p.EaveDepth, 0, 3, "庇の出", notes);
        p.Span = Clamp(p.Span, 1.8, 15, "スパン", notes);
        p.FrontAzimuth = ((p.FrontAzimuth % 360) + 360) % 360;
        p.Latitude = Clamp(p.Latitude, -66, 66, "緯度", notes);
        p.Longitude = Clamp(p.Longitude, -180, 180, "経度", notes);
        p.SiteWidth = Math.Max(p.SiteWidth, 1);
        p.SiteDepth = Math.Max(p.SiteDepth, 1);
        if (p.Roof != RoofType.Flat && p.Shape != FootprintShape.Rectangle)
        {
            notes.Add("勾配屋根は矩形の平面形状のみ対応のため、陸屋根で生成しました。");
            p.Roof = RoofType.Flat;
        }
        return p;
    }

    static double Clamp(double v, double lo, double hi, string name, List<string> notes)
    {
        if (double.IsNaN(v)) { notes.Add($"{name}が数値でないため {lo} にしました。"); return lo; }
        if (v < lo) { notes.Add($"{name} {v:0.##} → {lo} に丸めました。"); return lo; }
        if (v > hi) { notes.Add($"{name} {v:0.##} → {hi} に丸めました。"); return hi; }
        return v;
    }

    // ---- 保存・読込 ----
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static BuildingParameters FromJson(string json) =>
        JsonSerializer.Deserialize<BuildingParameters>(json, JsonOptions) ?? new BuildingParameters();
}
