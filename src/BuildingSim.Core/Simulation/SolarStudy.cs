using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;
using BuildingSim.Core.Rendering;

namespace BuildingSim.Core.Simulation;

public enum SolarPeriod { Day, SummerSolstice, WinterSolstice, Equinox, Annual }

public sealed class SolarStudyOptions
{
    public SolarPeriod Period { get; set; } = SolarPeriod.Annual;
    public DateTime Date { get; set; } = new(2026, 9, 24);
    /// <summary>月別の実測日射量。null なら晴天モデルだけで計算する。</summary>
    public ClimateData? Climate { get; set; }
    /// <summary>地面の反射率 (アルベド)。</summary>
    public double Albedo { get; set; } = 0.2;
    public int ShadowResolution { get; set; } = 640;
    /// <summary>計算時刻の刻み (時間)。年間計算では 1、1日計算では 0.5 が目安。</summary>
    public double StepHours { get; set; } = 0;
}

public sealed class SolarStudyResult
{
    /// <summary>期間中の日射量 (kWh/m²)。添字は SurfaceCell.Id。</summary>
    public required double[] CellKWhPerM2 { get; init; }
    /// <summary>月別 (kWh/m²/月)。[cell, month]。</summary>
    public required double[,] MonthlyKWhPerM2 { get; init; }
    /// <summary>日の当たった時間の割合 (0〜1、昼間に対する比率)。</summary>
    public required double[] SunlitFraction { get; init; }
    public required string Description { get; init; }
    public required string SkyModel { get; init; }
    public int SunPositions { get; init; }
    public double ElapsedMs { get; set; }
    public bool IsAnnual { get; init; }

    public double Max => CellKWhPerM2.Length == 0 ? 0 : CellKWhPerM2.Max();
    public double Min => CellKWhPerM2.Length == 0 ? 0 : CellKWhPerM2.Min();

    /// <summary>方位別の面積加重平均。</summary>
    public List<(string Orientation, double Area, double AvgKWh, double TotalKWh)> ByOrientation(IReadOnlyList<SurfaceCell> cells)
    {
        string[] order = { "屋根", "南", "南東", "東", "北東", "北", "北西", "西", "南西" };
        return cells.GroupBy(c => c.Orientation)
            .Select(g =>
            {
                double area = g.Sum(c => c.Area), total = g.Sum(c => c.Area * CellKWhPerM2[c.Id]);
                return (g.Key, area, area > 0 ? total / area : 0, total);
            })
            .OrderBy(x => Array.IndexOf(order, x.Key) < 0 ? 99 : Array.IndexOf(order, x.Key))
            .ToList();
    }
}

/// <summary>
/// 外壁・屋根の各区画が受ける日射量を計算する。
/// 1) 各時刻の太陽位置 → 2) 晴天モデル (または実測の月平均で補正) で直達・散乱日射を推定 →
/// 3) 影判定 (シャドウマップ) → 4) 面の傾きに応じて受ける量を合計、という流れ。
/// </summary>
public static class SolarStudy
{
    public const double SolarConstant = 1367;

    public static SolarStudyResult Run(BuildingModel model, SolarStudyOptions o, IEnumerable<Tri>? extraCasters = null,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var p = model.Params;
        var cells = model.Cells;
        var casters = model.Mesh.Tris.Where(t => t.Kind != SurfaceKind.Slab).Concat(extraCasters ?? Enumerable.Empty<Tri>()).ToList();
        var (bmin, bmax) = model.Mesh.Bounds();

        // 計算する日 (日付, 重み = その日を何日分として数えるか)
        var days = new List<(DateTime Date, double Weight)>();
        int year = o.Date.Year;
        string desc;
        switch (o.Period)
        {
            case SolarPeriod.Annual:
                for (int m = 1; m <= 12; m++) days.Add((new DateTime(year, m, 15), DateTime.DaysInMonth(year, m)));
                desc = $"{year}年 年間 (各月15日で代表)";
                break;
            case SolarPeriod.SummerSolstice: days.Add((new DateTime(year, 6, 21), 1)); desc = "夏至 (6/21) の1日"; break;
            case SolarPeriod.WinterSolstice: days.Add((new DateTime(year, 12, 22), 1)); desc = "冬至 (12/22) の1日"; break;
            case SolarPeriod.Equinox: days.Add((new DateTime(year, 3, 20), 1)); desc = "春分 (3/20) の1日"; break;
            default: days.Add((o.Date.Date, 1)); desc = $"{o.Date:yyyy/M/d} の1日"; break;
        }
        double step = o.StepHours > 0 ? o.StepHours : (o.Period == SolarPeriod.Annual ? 1.0 : 0.5);

        // (日, 時刻, 太陽, 直達法線面, 水平散乱, 水平全天, 重み×時間)
        var jobs = new List<(int Month, SunAngles Sun, double Dni, double Dhi, double Ghi, double Wh)>();
        bool measured = o.Climate?.HasSolar == true;
        foreach (var (date, weight) in days)
        {
            var hourly = new List<(double H, SunAngles S)>();
            for (double h = step / 2; h < 24; h += step)
            {
                var s = SunPosition.Compute(date.AddHours(h), p.Latitude, p.Longitude);
                if (s.AltitudeDeg > 0.5) hourly.Add((h, s));
            }
            // 晴天時の1日の水平面日射量 (Wh/m²)
            double csDay = hourly.Sum(x => ClearSky(x.S.AltitudeDeg, date.DayOfYear).Ghi * step);
            double scale = 1;
            if (measured && csDay > 0)
                scale = Math.Clamp(o.Climate!.GhiKWhPerDay[date.Month - 1] * 1000 / csDay, 0.1, 1.1);
            foreach (var (h, s) in hourly)
            {
                var cs = ClearSky(s.AltitudeDeg, date.DayOfYear);
                double ghi = cs.Ghi * scale, dni = cs.Dni, dhi = cs.Dhi;
                if (measured)
                {
                    double sinAlt = Math.Sin(s.AltitudeDeg * Math.PI / 180);
                    double e0 = Extraterrestrial(date.DayOfYear) * sinAlt;
                    double kt = Math.Clamp(ghi / e0, 0, 1);
                    dhi = ErbsDiffuseFraction(kt) * ghi;
                    dni = Math.Min(cs.Dni * 1.05, Math.Max(0, (ghi - dhi) / sinAlt));
                }
                jobs.Add((date.Month - 1, s, dni, dhi, ghi, weight * step));
            }
        }

        int nCells = cells.Count, workers = Math.Max(1, Math.Min(Environment.ProcessorCount, 4));
        var partial = Enumerable.Range(0, workers).Select(_ => (Year: new double[nCells], Month: new double[nCells, 12], Lit: new double[nCells], Day: new double[1])).ToArray();
        int done = 0;
        Parallel.For(0, workers, new ParallelOptions { CancellationToken = ct }, w =>
        {
            var acc = partial[w];
            for (int j = w; j < jobs.Count; j += workers)
            {
                ct.ThrowIfCancellationRequested();
                var job = jobs[j];
                var sunDir = job.Sun.Direction;
                var map = ShadowMap.Build(casters, sunDir, bmin, bmax, o.ShadowResolution);
                acc.Day[0] += job.Wh;
                for (int c = 0; c < nCells; c++)
                {
                    var cell = cells[c];
                    var n = cell.Normal;
                    double cos = n.Dot(sunDir);
                    double litFrac = 0;
                    if (cos > 0)
                    {
                        int lit = 0;
                        foreach (var s in cell.Samples) if (map.IsLit(s + n * 0.15, 0.1)) lit++;
                        litFrac = (double)lit / cell.Samples.Length;
                    }
                    double irr = job.Dni * Math.Max(0, cos) * litFrac + job.Dhi * (1 + n.Z) / 2 + job.Ghi * o.Albedo * (1 - n.Z) / 2;
                    double kwh = irr * job.Wh / 1000;
                    acc.Year[c] += kwh;
                    acc.Month[c, job.Month] += kwh;
                    acc.Lit[c] += litFrac * job.Wh;
                }
                int d = Interlocked.Increment(ref done);
                progress?.Report((double)d / jobs.Count);
            }
        });

        var year1 = new double[nCells]; var month = new double[nCells, 12]; var litf = new double[nCells];
        double dayTotal = partial.Sum(x => x.Day[0]);
        foreach (var acc in partial)
            for (int c = 0; c < nCells; c++)
            {
                year1[c] += acc.Year[c];
                litf[c] += acc.Lit[c];
                for (int m = 0; m < 12; m++) month[c, m] += acc.Month[c, m];
            }
        for (int c = 0; c < nCells; c++) litf[c] = dayTotal > 0 ? litf[c] / dayTotal : 0;

        return new SolarStudyResult
        {
            CellKWhPerM2 = year1,
            MonthlyKWhPerM2 = month,
            SunlitFraction = litf,
            Description = desc,
            SkyModel = measured ? $"晴天モデルを実測の月平均日射量で補正 ({o.Climate!.Source})" : "晴天モデル (Meinel式、雲なし)",
            SunPositions = jobs.Count,
            ElapsedMs = sw.Elapsed.TotalMilliseconds,
            IsAnnual = o.Period == SolarPeriod.Annual,
        };
    }

    public static double Extraterrestrial(int dayOfYear) => SolarConstant * (1 + 0.033 * Math.Cos(2 * Math.PI * dayOfYear / 365));

    /// <summary>晴天時の直達法線面日射・水平面散乱日射・水平面全天日射 (W/m²)。</summary>
    public static (double Dni, double Dhi, double Ghi) ClearSky(double altitudeDeg, int dayOfYear)
    {
        if (altitudeDeg <= 0) return (0, 0, 0);
        double alt = altitudeDeg * Math.PI / 180;
        double am = 1 / (Math.Sin(alt) + 0.50572 * Math.Pow(altitudeDeg + 6.07995, -1.6364)); // Kasten-Young のエアマス
        double dni = Extraterrestrial(dayOfYear) * Math.Pow(0.7, Math.Pow(am, 0.678));        // Meinel の式
        double dhi = 0.12 * dni * Math.Max(0.2, Math.Sin(alt)) + 20 * Math.Sin(alt);
        return (dni, dhi, dni * Math.Sin(alt) + dhi);
    }

    /// <summary>Erbs らの式: 晴天指数 kt から全天日射のうち散乱の割合を推定する。</summary>
    public static double ErbsDiffuseFraction(double kt)
    {
        if (kt <= 0.22) return 1 - 0.09 * kt;
        if (kt <= 0.80) return 0.9511 - 0.1604 * kt + 4.388 * kt * kt - 16.638 * Math.Pow(kt, 3) + 12.336 * Math.Pow(kt, 4);
        return 0.165;
    }
}
