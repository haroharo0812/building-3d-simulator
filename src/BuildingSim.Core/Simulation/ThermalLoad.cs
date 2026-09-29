using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;

namespace BuildingSim.Core.Simulation;

public sealed class ThermalOptions
{
    public double HeatingSetpoint { get; set; } = 20;
    public double CoolingSetpoint { get; set; } = 26;
    /// <summary>庇・カーテン等を含めた窓の日射低減係数 (枠の分も含む)。</summary>
    public double WindowShadingFactor { get; set; } = 0.7;
    /// <summary>換気回数 (回/h)。0 なら用途の既定値。</summary>
    public double AirChanges { get; set; }
}

public sealed record EnvelopeItem(string Name, double U, double Area, double Ua);

public sealed class ThermalResult
{
    public double[] HeatingKWh { get; } = new double[12];
    public double[] CoolingKWh { get; } = new double[12];
    public double[] OutdoorTemp { get; } = new double[12];
    public double[] SolarGainKWh { get; } = new double[12];
    public double[] InternalGainKWh { get; } = new double[12];
    public double[] LossHeatingKWh { get; } = new double[12];
    public List<EnvelopeItem> Envelope { get; } = new();
    public double Htr { get; set; }
    public double Hve { get; set; }
    public double EnvelopeArea { get; set; }
    public double UaValue => EnvelopeArea > 0 ? Htr / EnvelopeArea : 0;
    public double FloorArea { get; set; }
    public double TimeConstantHours { get; set; }
    public string ClimateSource { get; set; } = "";
    public string SolarSource { get; set; } = "";
    public double AnnualHeating => HeatingKWh.Sum();
    public double AnnualCooling => CoolingKWh.Sum();
    public double HeatingPerM2 => FloorArea > 0 ? AnnualHeating / FloorArea : 0;
    public double CoolingPerM2 => FloorArea > 0 ? AnnualCooling / FloorArea : 0;
}

/// <summary>
/// 月別の簡易熱負荷計算 (ISO 13790 / JIS A 2205 系の「月別計算法」の考え方を簡略化)。
/// 熱損失 = (貫流 + 換気) × 室内外温度差 × 時間、取得熱 = 日射 + 内部発熱。
/// 取得熱が暖房にどれだけ役立つかを「利用効率」η で見積もる。
/// </summary>
public static class ThermalLoad
{
    public static ThermalResult Run(BuildingModel model, ClimateData climate, SolarStudyResult annualSolar, ThermalOptions? opt = null)
    {
        opt ??= new ThermalOptions();
        var p = model.Params;
        var ins = Catalog.Insulation(p.Insulation);
        var gl = Catalog.Glazing(p.Glazing);
        var st = Catalog.Structure(p.Structure);
        var use = Catalog.Use(p.Use);
        // 無断熱の RC 造は壁の熱が逃げやすい (コンクリートの熱伝導が大きい) ので少し悪くする
        double uWall = p.Structure == StructureType.RC && p.Insulation == InsulationGrade.None ? 3.0 : ins.UWall;

        var r = new ThermalResult { FloorArea = model.TotalFloorArea, ClimateSource = climate.Source, SolarSource = annualSolar.SkyModel };
        double wallOpaque = model.Cells.Where(c => c.Kind == SurfaceKind.Wall).Sum(c => c.OpaqueArea);
        double window = model.WindowArea;
        double roof = model.BuildingArea;   // 屋根は水平投影面積 (天井断熱の考え方)
        double floor = model.BuildingArea;
        const double groundFactor = 0.7;    // 地盤に接する床は外気より温度差が小さい
        r.Envelope.Add(new("外壁", uWall, wallOpaque, uWall * wallOpaque));
        r.Envelope.Add(new("窓", gl.U, window, gl.U * window));
        r.Envelope.Add(new("屋根・天井", ins.URoof, roof, ins.URoof * roof));
        r.Envelope.Add(new("最下階の床 (×0.7)", ins.UFloor, floor, ins.UFloor * floor * groundFactor));
        r.Htr = r.Envelope.Sum(e => e.Ua);
        r.EnvelopeArea = wallOpaque + window + roof + floor;
        double ach = opt.AirChanges > 0 ? opt.AirChanges : use.AirChangesPerHour;
        r.Hve = 0.34 * ach * model.Volume * 0.8; // 0.8 = 内部の壁・床の分を除いた実質の空気量の目安
        double H = r.Htr + r.Hve;

        double cm = st.HeatCapacityKjPerM2K * 1000 / 3600 * model.TotalFloorArea; // Wh/K
        r.TimeConstantHours = cm / H;
        double a = 1 + r.TimeConstantHours / 15;

        for (int m = 0; m < 12; m++)
        {
            int days = DateTime.DaysInMonth(2001, m + 1);
            double hours = days * 24;
            double te = climate.MeanTemp[m];
            r.OutdoorTemp[m] = te;

            double solar = 0;
            foreach (var c in model.Cells)
            {
                double irr = annualSolar.MonthlyKWhPerM2[c.Id, m];
                solar += irr * c.WindowArea * gl.Shgc * opt.WindowShadingFactor;
                // 不透明部: 吸収率 0.7 × 外表面熱抵抗 0.04 × U × 面積 × 日射
                double u = c.Kind == SurfaceKind.Roof ? ins.URoof : uWall;
                solar += 0.7 * 0.04 * u * c.OpaqueArea * irr;
            }
            double internalGain = use.InternalGainWPerM2 * model.TotalFloorArea * hours / 1000;
            double gains = solar + internalGain;
            r.SolarGainKWh[m] = solar;
            r.InternalGainKWh[m] = internalGain;

            // 暖房
            double lossH = H * (opt.HeatingSetpoint - te) * hours / 1000;
            r.LossHeatingKWh[m] = lossH;
            if (lossH > 0)
            {
                double g = gains / lossH;
                double eta = Math.Abs(g - 1) < 1e-6 ? a / (a + 1) : (1 - Math.Pow(g, a)) / (1 - Math.Pow(g, a + 1));
                r.HeatingKWh[m] = Math.Max(0, lossH - eta * gains);
            }
            // 冷房
            double lossC = H * (opt.CoolingSetpoint - te) * hours / 1000;
            if (gains > 0)
            {
                double lam = lossC / gains;
                double etaL = lam <= 0 ? 1 : Math.Abs(lam - 1) < 1e-6 ? a / (a + 1) : (1 - Math.Pow(lam, a)) / (1 - Math.Pow(lam, a + 1));
                r.CoolingKWh[m] = Math.Max(0, gains - etaL * lossC);
            }
        }
        return r;
    }
}
