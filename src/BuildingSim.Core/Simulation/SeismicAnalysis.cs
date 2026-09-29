using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;

namespace BuildingSim.Core.Simulation;

public sealed class SeismicOptions
{
    /// <summary>標準せん断力係数 C0 (中地震 0.2 / 大地震 1.0)。</summary>
    public double C0 { get; set; } = 0.2;
    /// <summary>層剛性の倍率 (1 = 構造種別の目安値)。</summary>
    public double StiffnessScale { get; set; } = 1;
    /// <summary>揺れの方向 (建物ローカルの x = 間口方向 / y = 奥行方向)。</summary>
    public bool AlongWidth { get; set; } = true;
}

public sealed class StoryResult
{
    public int Story { get; init; }            // 1 始まり
    public double Level { get; init; }         // 床の高さ
    public double StoryHeight { get; init; }
    public double Weight { get; init; }        // その階が支える自重 (kN)
    public double WeightAbove { get; init; }   // その階より上の合計 ΣW (kN)
    public double Alpha { get; init; }         // αi = ΣW / W全体
    public double Ai { get; init; }
    public double Ci { get; init; }
    public double Shear { get; init; }         // 層せん断力 Qi (kN)
    public double Stiffness { get; init; }     // 層剛性 Ki (kN/mm)
    public double DriftMm { get; init; }       // 層間変位 (mm)
    public double DriftAngle => StoryHeight > 0 ? DriftMm / (StoryHeight * 1000) : 0;
    public bool Ok => DriftAngle <= 1.0 / 200 + 1e-12;
}

public sealed class SeismicResult
{
    public required List<StoryResult> Stories { get; init; }
    public double Height { get; init; }
    public double Period { get; init; }
    public double Rt { get; init; }
    public double Z { get; init; }
    public double C0 { get; init; }
    public double Tc { get; init; }
    public double TotalWeight => Stories.Sum(s => s.Weight);
    public double BaseShear => Stories.Count == 0 ? 0 : Stories[0].Shear;
    public double TopDisplacementMm => Stories.Sum(s => s.DriftMm);
    public double MaxDriftAngle => Stories.Count == 0 ? 0 : Stories.Max(s => s.DriftAngle);

    /// <summary>高さ z における水平変位 (mm)。階の間は直線補間。</summary>
    public double DisplacementAt(double z)
    {
        double acc = 0;
        foreach (var s in Stories)
        {
            if (z <= s.Level) return acc;
            if (z < s.Level + s.StoryHeight) return acc + s.DriftMm * (z - s.Level) / s.StoryHeight;
            acc += s.DriftMm;
        }
        return acc;
    }
}

/// <summary>
/// 建築基準法の「許容応力度計算」で使う地震層せん断力 (Ai 分布) の考え方を追う学習用の計算。
///   Ci = Z × Rt × Ai × C0 、 Qi = Ci × ΣWi
///   T  = h × (0.02 + 0.01α) (α は S造・木造部分の高さの割合)
///   Rt = 1 (T &lt; Tc)、1 - 0.2(T/Tc - 1)² (Tc ≦ T &lt; 2Tc)、1.6Tc/T (2Tc ≦ T)
///   Ai = 1 + (1/√αi - αi) × 2T / (1 + 3T)
/// 重量・剛性は構造種別ごとの目安値で、実際の部材から求めたものではない。
/// </summary>
public static class SeismicAnalysis
{
    public static SeismicResult Run(BuildingModel model, SeismicOptions? opt = null)
    {
        opt ??= new SeismicOptions();
        var p = model.Params;
        var st = Catalog.Structure(p.Structure);
        double H = model.WallTop;
        double alphaT = p.Structure == StructureType.RC ? 0 : 1;
        double T = H * (0.02 + 0.01 * alphaT);
        double tc = Catalog.SoilTc(p.Soil);
        double rt = T < tc ? 1 : T < 2 * tc ? 1 - 0.2 * Math.Pow(T / tc - 1, 2) : 1.6 * tc / T;

        int n = p.Floors;
        double area = model.BuildingArea;
        // 各階の重量: 床1枚分。最上階は屋根の分として 1.1 倍
        var w = Enumerable.Range(0, n).Select(i => st.UnitWeightKnPerM2 * area * (i == n - 1 ? 1.1 : 1.0)).ToArray();
        double total = w.Sum();
        var stories = new List<StoryResult>();
        for (int i = 0; i < n; i++)
        {
            double above = w.Skip(i).Sum();
            double alpha = above / total;
            double ai = 1 + (1 / Math.Sqrt(alpha) - alpha) * 2 * T / (1 + 3 * T);
            double ci = p.SeismicZ * rt * ai * opt.C0;
            double q = ci * above;
            // 剛性は床面積に比例。下の階ほど柱・壁が太い想定で少し硬くする
            double k = st.StiffnessKnPerMmPerM2 * area * opt.StiffnessScale * (1 + 0.5 * (n - i - 1) / Math.Max(1, n));
            double h = model.Levels[i + 1] - model.Levels[i];
            stories.Add(new StoryResult
            {
                Story = i + 1, Level = model.Levels[i], StoryHeight = h, Weight = w[i], WeightAbove = above,
                Alpha = alpha, Ai = ai, Ci = ci, Shear = q, Stiffness = k, DriftMm = q / k,
            });
        }
        return new SeismicResult { Stories = stories, Height = H, Period = T, Rt = rt, Z = p.SeismicZ, C0 = opt.C0, Tc = tc };
    }

    /// <summary>変形を誇張したメッシュ (揺れ方向に倍率 scale で変位させる)。</summary>
    public static Mesh DeformedMesh(BuildingModel model, SeismicResult r, double scale, bool alongWidth)
    {
        var dirLocal = alongWidth ? new Vec2(1, 0) : new Vec2(0, 1);
        var dir = model.ToWorld(dirLocal);
        return model.Mesh.Transform(v =>
        {
            double d = r.DisplacementAt(v.Z) / 1000 * scale;
            return new Vec3(v.X + dir.X * d, v.Y + dir.Y * d, v.Z);
        });
    }
}
