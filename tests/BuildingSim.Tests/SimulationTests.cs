using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;
using BuildingSim.Core.Simulation;

namespace BuildingSim.Tests;

public class SimulationTests
{
    const double TokyoLat = 35.6812, TokyoLon = 139.7671;

    [Fact]
    public void 東京の夏至の南中高度はおよそ78度()
    {
        double max = 0, azAtMax = 0;
        for (int m = 10 * 60; m <= 13 * 60; m++)
        {
            var s = SunPosition.Compute(new DateTime(2026, 6, 21).AddMinutes(m), TokyoLat, TokyoLon);
            if (s.AltitudeDeg > max) { max = s.AltitudeDeg; azAtMax = s.AzimuthDeg; }
        }
        Assert.InRange(max, 77.2, 78.3);             // 90 - 35.68 + 23.44 = 77.76
        Assert.InRange(azAtMax, 170, 190);           // 南中は真南付近
    }

    [Fact]
    public void 東京の冬至の南中高度はおよそ31度で南中時刻は11時40分前後()
    {
        var s = SunPosition.ComputeTrueSolar(new DateTime(2026, 12, 22), 12, TokyoLat);
        Assert.InRange(s.AltitudeDeg, 30.4, 31.4);   // 90 - 35.68 - 23.44 = 30.88
        Assert.Equal(180, s.AzimuthDeg, 1);
        // 真太陽時 12:00 = 標準時 12:00 - オフセット
        double offset = SunPosition.TrueSolarOffsetMinutes(new DateTime(2026, 12, 22), TokyoLon);
        Assert.InRange(12 * 60 - offset, 11 * 60 + 35, 11 * 60 + 45);
    }

    [Fact]
    public void 午前は東側_午後は西側に太陽がある()
    {
        var am = SunPosition.Compute(new DateTime(2026, 3, 20, 9, 0, 0), TokyoLat, TokyoLon);
        var pm = SunPosition.Compute(new DateTime(2026, 3, 20, 15, 0, 0), TokyoLat, TokyoLon);
        Assert.InRange(am.AzimuthDeg, 100, 150);
        Assert.InRange(pm.AzimuthDeg, 210, 260);
        Assert.True(am.Direction.X > 0 && pm.Direction.X < 0);
        Assert.Equal(1, am.Direction.Length, 9);
    }

    [Fact]
    public void 日の出日の入りは春分でおよそ12時間()
    {
        var r = SunPosition.SunriseSunset(new DateTime(2026, 3, 20), TokyoLat, TokyoLon)!.Value;
        Assert.InRange(r.Sunset - r.Sunrise, 12.0, 12.4);
        Assert.InRange(r.Sunrise, 5.5, 5.9);
    }

    static BuildingModel Tower(double h = 30) => BuildingGenerator.Generate(new BuildingParameters
    {
        Width = 10, Depth = 10, Floors = (int)(h / 3), FirstFloorHeight = 3, FloorHeight = 3, EaveDepth = 0, WindowRatio = 0.3,
        Span = 5, Latitude = TokyoLat, Longitude = TokyoLon, SiteWidth = 20, SiteDepth = 20,
    });

    [Fact]
    public void 日影は北側に伸びて南側には落ちない()
    {
        var r = ShadowStudy.Run(Tower(), new ShadowStudyOptions { PlaneHeight = 0, StepMinutes = 30 });
        double north = 0, south = 0;
        for (int iy = 0; iy < r.Ny; iy++)
            for (int ix = 0; ix < r.Nx; ix++)
            {
                var c = r.CellCenter(ix, iy);
                if (c.Y > 10) north += r.Hours[iy, ix];
                if (c.Y < -8) south += r.Hours[iy, ix];
            }
        Assert.True(north > 50);
        Assert.Equal(0, south);
        Assert.Equal(9, r.Hourly.Count); // 8〜16時
    }

    [Fact]
    public void 正午の影の長さは高さ割るtan高度()
    {
        var model = Tower(30);
        var o = new ShadowStudyOptions { PlaneHeight = 0, StartHour = 12, EndHour = 12, CellSize = 0.25 };
        var r = ShadowStudy.Run(model, o);
        var (hour, mask, sun) = r.Hourly.Single();
        double far = 0;
        for (int iy = 0; iy < r.Ny; iy++)
            for (int ix = 0; ix < r.Nx; ix++)
                if (mask[iy, ix]) far = Math.Max(far, r.CellCenter(ix, iy).Y);
        double expected = 5 + 30 / Math.Tan(sun.AltitudeDeg * Math.PI / 180); // 北面 y=5 から
        Assert.InRange(far, expected - 0.6, expected + 0.6);
    }

    [Fact]
    public void 測定面を高くすると日影が短くなり規制判定ができる()
    {
        var model = Tower(30);
        var low = ShadowStudy.Run(model, new ShadowStudyOptions { PlaneHeight = 1.5, StepMinutes = 20, CellSize = 0.5 });
        var high = ShadowStudy.Run(model, new ShadowStudyOptions { PlaneHeight = 6.5, StepMinutes = 20, CellSize = 0.5 });
        Assert.True(low.MaxShadowLength > high.MaxShadowLength);
        Assert.True(low.MaxHoursNear >= high.MaxHoursNear);
        Assert.True(low.MaxHoursNear > 0);
        Assert.Equal(low.MaxHoursNear <= 4, low.PassesNear);
    }

    [Fact]
    public void 等値線は円形の場に閉じた線を作る()
    {
        int n = 41;
        var segs = Contour.Lines((x, y) => 10 - Math.Sqrt((x - 20) * (x - 20) + (y - 20) * (y - 20)), n, n, 0, 0, 1, 5);
        Assert.NotEmpty(segs);
        Assert.All(segs, s =>
        {
            double r = (s.A - new Vec2(20.5, 20.5)).Length;
            Assert.InRange(r, 4.5, 5.5);
        });
    }

    [Fact]
    public void 冬の日射は南面が北面より多く_夏は屋根が最大()
    {
        var model = Tower(15);
        var winter = SolarStudy.Run(model, new SolarStudyOptions { Period = SolarPeriod.WinterSolstice });
        var w = winter.ByOrientation(model.Cells).ToDictionary(x => x.Orientation, x => x.AvgKWh);
        Assert.True(w["南"] > w["北"] * 3);
        Assert.True(w["南"] > w["東"]);
        var summer = SolarStudy.Run(model, new SolarStudyOptions { Period = SolarPeriod.SummerSolstice });
        var s = summer.ByOrientation(model.Cells).ToDictionary(x => x.Orientation, x => x.AvgKWh);
        Assert.True(s["屋根"] > s["南"]);
        Assert.True(s["東"] > s["南"]); // 夏至は東西面の方が南面より多い
    }

    [Fact]
    public void 周辺の高い建物があると日射が減る()
    {
        var model = Tower(15);
        var o = new SolarStudyOptions { Period = SolarPeriod.WinterSolstice };
        var open = SolarStudy.Run(model, o);
        // 南側 10m に高さ 40m の壁
        var wall = new Mesh();
        wall.AddQuad(new(-30, -15, 0), new(30, -15, 0), new(30, -15, 40), new(-30, -15, 40), 0, SurfaceKind.Neighbor);
        wall.AddQuad(new(30, -15, 0), new(-30, -15, 0), new(-30, -15, 40), new(30, -15, 40), 0, SurfaceKind.Neighbor);
        var shaded = SolarStudy.Run(model, o, wall.Tris);
        double South(SolarStudyResult r) => r.ByOrientation(model.Cells).Single(x => x.Orientation == "南").AvgKWh;
        Assert.True(South(shaded) < South(open) * 0.6);
    }

    [Fact]
    public void 実測日射で補正すると年間値が実測に近づく()
    {
        var model = Tower(15);
        var climate = BuiltInClimate.Nearest(TokyoLat, TokyoLon);
        var r = SolarStudy.Run(model, new SolarStudyOptions { Period = SolarPeriod.Annual, Climate = climate });
        // 屋根 (水平面) の年間値 ≒ 月平均日射 × 日数 の合計
        double measured = Enumerable.Range(0, 12).Sum(m => climate.GhiKWhPerDay[m] * DateTime.DaysInMonth(2026, m + 1));
        double roof = r.ByOrientation(model.Cells).Single(x => x.Orientation == "屋根").AvgKWh;
        Assert.InRange(roof, measured * 0.85, measured * 1.1);
        Assert.Contains("実測", r.SkyModel);
        Assert.True(r.IsAnnual);
    }

    [Fact]
    public void 散乱日射比率のErbs式は晴天ほど小さい()
    {
        Assert.True(SolarStudy.ErbsDiffuseFraction(0.1) > SolarStudy.ErbsDiffuseFraction(0.5));
        Assert.True(SolarStudy.ErbsDiffuseFraction(0.5) > SolarStudy.ErbsDiffuseFraction(0.75));
        Assert.Equal(0.165, SolarStudy.ErbsDiffuseFraction(0.9));
        var cs = SolarStudy.ClearSky(60, 172);
        Assert.InRange(cs.Ghi, 700, 1000);
    }

    [Fact]
    public void 断熱を良くすると暖房負荷とUA値が下がる()
    {
        var climate = BuiltInClimate.Nearest(43.06, 141.35); // 札幌
        double? prevUa = null, prevHeat = null;
        foreach (var g in new[] { InsulationGrade.None, InsulationGrade.Standard2016, InsulationGrade.Heat20G2 })
        {
            var m = BuildingGenerator.Generate(ModelTests.Clone(Presets.All[0].Create(), p => { p.Insulation = g; p.Latitude = 43.06; p.Longitude = 141.35; }));
            var solar = SolarStudy.Run(m, new SolarStudyOptions { Period = SolarPeriod.Annual, Climate = climate, ShadowResolution = 256 });
            var t = ThermalLoad.Run(m, climate, solar);
            if (prevUa != null) { Assert.True(t.UaValue < prevUa); Assert.True(t.AnnualHeating < prevHeat); }
            prevUa = t.UaValue; prevHeat = t.AnnualHeating;
            Assert.True(t.HeatingKWh[0] > t.HeatingKWh[6]); // 1月 > 7月
        }
    }

    [Fact]
    public void 省エネ基準相当の戸建のUA値はおよそ基準値付近()
    {
        var m = BuildingGenerator.Generate(Presets.All[0].Create());
        var climate = BuiltInClimate.Nearest(35.68, 139.77);
        var solar = SolarStudy.Run(m, new SolarStudyOptions { Period = SolarPeriod.Annual, Climate = climate, ShadowResolution = 256 });
        var t = ThermalLoad.Run(m, climate, solar);
        Assert.InRange(t.UaValue, 0.5, 1.0); // 6地域の基準 0.87 前後
        Assert.True(t.CoolingKWh[7] > t.CoolingKWh[0]); // 8月の冷房 > 1月
        Assert.Equal(4, t.Envelope.Count);
    }

    [Fact]
    public void 地震のAi分布は1階が1で上階ほど大きい()
    {
        var m = BuildingGenerator.Generate(Presets.All[2].Create()); // S造 12 階
        var r = SeismicAnalysis.Run(m);
        Assert.Equal(1, r.Stories[0].Ai, 9);
        for (int i = 1; i < r.Stories.Count; i++)
        {
            Assert.True(r.Stories[i].Ai > r.Stories[i - 1].Ai);
            Assert.True(r.Stories[i].Shear < r.Stories[i - 1].Shear); // せん断力は下ほど大きい
        }
        Assert.Equal(0.03 * m.WallTop, r.Period, 9);
        Assert.Equal(r.Z * r.Rt * r.C0 * r.TotalWeight, r.BaseShear, 6);
    }

    [Theory]
    [InlineData(0.3, SoilType.Type2, 1.0)]
    [InlineData(0.9, SoilType.Type2, 1 - 0.2 * 0.25)]   // Tc=0.6, T/Tc=1.5
    [InlineData(2.0, SoilType.Type1, 1.6 * 0.4 / 2.0)]
    public void 振動特性係数Rtは告示の式どおり(double T, SoilType soil, double expected)
    {
        // T = 0.02 H (RC) から逆算した高さの建物を作る
        double h = T / 0.02; // 5m の階を積み上げてちょうどの高さにする
        var m = BuildingGenerator.Generate(new BuildingParameters
        {
            Structure = StructureType.RC, Soil = soil, Floors = (int)Math.Round(h / 5), FirstFloorHeight = 5, FloorHeight = 5, Width = 10, Depth = 10,
        });
        var r = SeismicAnalysis.Run(m);
        Assert.Equal(T, r.Period, 9);
        Assert.Equal(expected, r.Rt, 6);
    }

    [Fact]
    public void 変形図は上ほど大きくずれる()
    {
        var m = BuildingGenerator.Generate(Presets.All[1].Create());
        var r = SeismicAnalysis.Run(m);
        Assert.Equal(0, r.DisplacementAt(0));
        Assert.Equal(r.TopDisplacementMm, r.DisplacementAt(m.WallTop + 5), 9);
        var d = SeismicAnalysis.DeformedMesh(m, r, 100, true);
        Assert.Equal(m.Mesh.Tris.Count, d.Tris.Count);
        var top0 = m.Mesh.Tris.Max(t => t.A.Z);
        var shift = d.Tris.Zip(m.Mesh.Tris).Where(z => z.Second.A.Z >= top0 - 1e-6).Max(z => (z.First.A - z.Second.A).Length);
        Assert.Equal(r.TopDisplacementMm / 1000 * 100, shift, 6);
    }
}
