using BuildingSim.Core.Cost;
using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.Schedule;

namespace BuildingSim.Tests;

public class CostScheduleTests
{
    static (BuildingModel M, QuantityResult Q, EstimateResult E) Build(int preset, Action<BuildingParameters>? edit = null)
    {
        var p = Presets.All[preset].Create();
        edit?.Invoke(p);
        var m = BuildingGenerator.Generate(p);
        var q = QuantityTakeoff.Run(m);
        return (m, q, Estimator.Run(q, m.Params, new EstimateSettings()));
    }

    // ================================================================== 積算
    [Fact]
    public void 構造によって躯体の拾い項目が変わる()
    {
        var (_, rc, _) = Build(1);
        var (_, s, _) = Build(2);
        var (_, w, _) = Build(0);
        Assert.True(rc.Has("K01") && rc.Has("K02") && rc.Has("K03") && !rc.Has("K11"));
        Assert.True(s.Has("K11") && s.Has("K12") && s.Has("K14") && !s.Has("K01"));
        Assert.True(w.Has("K21") && !w.Has("K01") && !w.Has("K11"));
        Assert.Equal(rc.FloorArea * 0.85, rc.Qty("K01"), 1);
        Assert.Equal(rc.Qty("K01") * 0.12, rc.Qty("K02"), 1);
    }

    [Fact]
    public void 窓と外壁の数量はモデルの面積と一致する()
    {
        var (m, q, _) = Build(2);
        Assert.Equal(m.WindowArea, q.Qty("D01"), 1);
        Assert.Equal(m.OpaqueWallArea, q.Qty("X01"), 1);
        Assert.Equal(m.Cells.Count(c => c.WindowArea > 0), q.WindowCount);
    }

    [Fact]
    public void 足場は外周と高さから求める()
    {
        var (m, q, _) = Build(2); // 36×24 → 外周 120m
        Assert.Equal((120 + 8) * (m.MaxHeight + 1.5), q.Qty("T02"), 1);
        Assert.Equal(2 * (60 + 45), q.Qty("T01"), 6);
    }

    [Fact]
    public void 杭は4階以上か軟弱地盤で必要になる()
    {
        Assert.Equal(0, Build(0).Q.PileCount);                                    // 木造2階・第2種
        Assert.True(Build(0, p => p.Soil = SoilType.Type3).Q.PileCount > 0);        // 軟弱地盤
        var (m, q, _) = Build(1);                                                  // RC 8階
        Assert.Equal(Math.Ceiling(m.BuildingArea / 25), q.PileCount);
        Assert.Equal(q.PileCount * 20, q.Qty("P01"), 6);
    }

    [Fact]
    public void エレベーターと住宅設備は用途と階数で決まる()
    {
        Assert.Equal(0, Build(0).Q.ElevatorCount);
        Assert.Equal(4, Build(2).Q.ElevatorCount); // 10,368m² ÷ 3,000 → 4台
        Assert.Equal(1, Build(0).Q.Qty("I04"));
        Assert.True(Build(1).Q.Qty("I04") > 30);
        Assert.False(Build(2).Q.Has("I04"));
    }

    [Fact]
    public void 無断熱なら断熱工事を拾わない_勾配屋根なら屋根葺き()
    {
        var (_, q, _) = Build(0, p => p.Insulation = InsulationGrade.None);
        Assert.False(q.Has("N01"));
        Assert.True(q.Has("R02") && !q.Has("R01"));
        Assert.True(Build(2).Q.Has("R01"));
    }

    // ================================================================== 見積
    [Fact]
    public void 見積は数量x単価と諸経費と消費税の積み上げ()
    {
        var (_, _, e) = Build(1);
        Assert.Equal(e.Lines.Sum(l => Math.Round(l.Item.Quantity * l.UnitPrice)), e.DirectCost);
        Assert.Equal(Math.Round(e.DirectCost * 0.05), e.CommonTemporary);
        Assert.Equal(Math.Round((e.DirectCost + e.CommonTemporary) * 0.08), e.SiteManagement);
        Assert.Equal(e.ConstructionCost + e.GeneralAdmin, e.Subtotal);
        Assert.Equal(Math.Floor(e.Subtotal * 0.1), e.Tax);
        Assert.Equal(e.DirectCost, e.ByCategory().Sum(c => c.Amount));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void 床面積あたりの金額が統計の目安の範囲に入る(int preset)
    {
        var (m, _, e) = Build(preset);
        double refPrice = Estimator.StatisticsReferencePerM2(m.Params.Structure);
        Assert.InRange(e.PerM2, refPrice * 0.6, refPrice * 1.5);
    }

    [Fact]
    public void 単価の上書きと地域係数が金額に反映される()
    {
        var (m, q, e0) = Build(1);
        var e1 = Estimator.Run(q, m.Params, new EstimateSettings(), new Dictionary<string, double> { ["K01"] = 50_000 });
        var line = e1.Lines.Single(l => l.Item.Code == "K01");
        Assert.True(line.Overridden);
        Assert.Equal(50_000, line.UnitPrice);
        Assert.True(e1.DirectCost > e0.DirectCost);
        var e2 = Estimator.Run(q, m.Params, new EstimateSettings { RegionFactor = 1.1 });
        Assert.InRange(e2.DirectCost / e0.DirectCost, 1.099, 1.101);
    }

    [Fact]
    public void 断熱やガラスの等級を上げると単価が上がる()
    {
        var lo = Build(0, p => { p.Insulation = InsulationGrade.Old1992; p.Glazing = GlazingType.Double; }).E;
        var hi = Build(0, p => { p.Insulation = InsulationGrade.Heat20G2; p.Glazing = GlazingType.TripleLowE; }).E;
        Assert.True(hi.DirectCost > lo.DirectCost);
    }

    // ================================================================== 工程
    [Fact]
    public void 稼働日カレンダーは土日と年末年始を飛ばす()
    {
        var cal = new WorkCalendar(new DateTime(2026, 12, 26), HolidayMode.TwoDaysOff); // 土曜
        Assert.Equal(new DateTime(2026, 12, 28), cal.Start);                            // 月曜
        Assert.Equal(new DateTime(2027, 1, 4), cal.DateOf(1));                           // 12/29〜1/3 は休み
        Assert.Equal(0, cal.ElapsedAt(new DateTime(2026, 12, 27)));
        Assert.Equal(1, cal.ElapsedAt(new DateTime(2027, 1, 3)));
        var sun = new WorkCalendar(new DateTime(2026, 11, 7), HolidayMode.SundayOnly);  // 土曜も稼働
        Assert.Equal(new DateTime(2026, 11, 7), sun.Start);
        Assert.Equal(new DateTime(2026, 11, 9), sun.DateOf(1));
    }

    [Fact]
    public void CPMで前後関係と余裕日数を求める()
    {
        var tasks = new List<ScheduleTask>
        {
            new() { Id = "A", Name = "A", Group = "g", Duration = 5 },
            new() { Id = "B", Name = "B", Group = "g", Duration = 3, Preds = { new Link("A") } },
            new() { Id = "C", Name = "C", Group = "g", Duration = 10, Preds = { new Link("A", LinkType.SS, 2) } },
            new() { Id = "D", Name = "D", Group = "g", Duration = 2, Preds = { new Link("B"), new Link("C") } },
            new() { Id = "E", Name = "E", Group = "g", Duration = 4, Preds = { new Link("C", LinkType.FF, 1) } },
        };
        Scheduler.Cpm(tasks);
        var t = tasks.ToDictionary(x => x.Id);
        Assert.Equal(5, t["B"].ES);
        Assert.Equal(2, t["C"].ES);
        Assert.Equal(12, t["D"].ES);          // C の完了 (2+10) が遅い
        Assert.Equal(9, t["E"].ES);           // C 完了 12 + 1 − 4
        Assert.Equal(14, tasks.Max(x => x.EF));
        Assert.True(t["A"].Critical && t["C"].Critical && t["D"].Critical);
        Assert.Equal(4, t["B"].Float);        // 8 まで終われば良い → 12 − 8
        Assert.Equal(1, t["E"].Float);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void 工程表は基礎の後に躯体_最後に引渡しでクリティカルパスがつながる(int preset)
    {
        var (m, q, e) = Build(preset);
        var s = Scheduler.Build(m, q, e, new ScheduleSettings());
        var t = s.Tasks.ToDictionary(x => x.Id);
        Assert.True(t["FND"].ES >= t["DIG"].EF);
        Assert.Equal(s.TotalWorkdays, t["INSP"].EF);
        Assert.True(t["INSP"].Critical && t["PRE"].Critical);
        Assert.All(s.Tasks, x => Assert.True(x.Float >= 0, x.Id));
        for (int i = 2; i <= m.Params.Floors && t.ContainsKey($"K{i}"); i++) Assert.True(t[$"K{i}"].ES >= t[$"K{i - 1}"].EF);
        Assert.Equal(e.DirectCost, s.TotalCost, 1.0); // 直接工事費はすべてどこかの作業に割り当てられている
        Assert.True(s.FinishDate > s.StartDate);
    }

    [Fact]
    public void 階数を増やすと工期が延び_作業員を増やすと縮む()
    {
        var a = Build(1); var b = Build(1, p => p.Floors = 12);
        var sa = Scheduler.Build(a.M, a.Q, a.E, new ScheduleSettings());
        var sb = Scheduler.Build(b.M, b.Q, b.E, new ScheduleSettings());
        var sc = Scheduler.Build(a.M, a.Q, a.E, new ScheduleSettings { CrewFactor = 1.5 });
        var sd = Scheduler.Build(a.M, a.Q, a.E, new ScheduleSettings { Holidays = HolidayMode.SundayOnly });
        Assert.True(sb.TotalWorkdays > sa.TotalWorkdays);
        Assert.True(sc.TotalWorkdays < sa.TotalWorkdays);
        Assert.Equal(sa.TotalWorkdays, sd.TotalWorkdays);
        Assert.True(sd.FinishDate < sa.FinishDate); // 土曜も働くと暦の上で早く終わる
    }

    [Fact]
    public void 予定出来高のSカーブは0から1へ単調に増える()
    {
        var (m, q, e) = Build(2);
        var s = Scheduler.Build(m, q, e, new ScheduleSettings());
        var c = s.PlannedCurve();
        Assert.Equal(0, c[0].Value);
        Assert.Equal(1, c[^1].Value, 6);
        for (int i = 1; i < c.Count; i++) Assert.True(c[i].Value >= c[i - 1].Value - 1e-12);
        Assert.Equal(0.5, s.PlannedValueAt(s.StartDate.AddDays(s.CalendarDays / 2)), 0.35);
    }

    [Fact]
    public void 実績進捗から遅れと出来高を判定する()
    {
        var (m, q, e) = Build(1);
        var probe = Scheduler.Build(m, q, e, new ScheduleSettings());
        var fnd = probe["FND"]!;
        // 基礎の予定期間のちょうど真ん中を基準日にする
        var status = probe.Calendar.DateOf(fnd.ES + fnd.Duration / 2 - 1);
        var progress = new Dictionary<string, double> { ["PRE"] = 1, ["PILE"] = 1, ["DIG"] = 1, ["FND"] = 0.1 };
        var s = Scheduler.Build(m, q, e, new ScheduleSettings { StatusDate = status }, progress);
        Assert.True(s.DelayDays(s["FND"]!) > 5);
        Assert.StartsWith("遅れ", s.StatusOf(s["FND"]!));
        Assert.Equal("完了", s.StatusOf(s["PRE"]!));
        Assert.True(s.ForecastDelay > 5);
        Assert.True(s.EarnedValue > 0 && s.EarnedValue < s.PlannedValueAt(status));
    }

    [Fact]
    public void 施工ステップ図は着工時は空で竣工時は元のモデルになる()
    {
        var (m, q, e) = Build(1);
        var s = Scheduler.Build(m, q, e, new ScheduleSettings());
        var start = ConstructionStage.StateAt(m, s, s.StartDate, false);
        Assert.Equal(0, start.FrameHeight);
        Assert.DoesNotContain(ConstructionStage.BuildMesh(m, start).Tris, t => t.Kind == SurfaceKind.Wall);

        var mid = ConstructionStage.StateAt(m, s, s["K4"]!.Finish, false);
        Assert.Equal(m.Levels[4], mid.FrameHeight, 6);
        Assert.True(mid.ScaffoldHeight > mid.FrameHeight);
        var midMesh = ConstructionStage.BuildMesh(m, mid);
        Assert.True(midMesh.Tris.Where(t => t.Kind == SurfaceKind.Wall).Max(t => t.A.Z) <= m.Levels[4] + 1e-6);

        var end = ConstructionStage.StateAt(m, s, s.FinishDate, false);
        Assert.True(end.FrameComplete);
        Assert.Equal(0, end.ScaffoldHeight);
        var endMesh = ConstructionStage.BuildMesh(m, end);
        Assert.Equal(m.Mesh.Tris.Count, endMesh.Tris.Count);
        Assert.Equal(m.Mesh.Tris.Select(t => t.Color), endMesh.Tris.Select(t => t.Color));
        Assert.Equal(1, end.Progress, 6);
    }

    [Fact]
    public void 保存ファイルは往復でき旧形式も読める()
    {
        var f = new ProjectFile { Parameters = Presets.All[1].Create() };
        f.UnitPriceOverrides["K01"] = 33_000;
        f.Progress["FND"] = 0.5;
        f.Schedule.Holidays = HolidayMode.SundayOnly;
        var g = ProjectFile.FromJson(f.ToJson());
        Assert.Equal(33_000, g.UnitPriceOverrides["K01"]);
        Assert.Equal(0.5, g.Progress["FND"]);
        Assert.Equal(HolidayMode.SundayOnly, g.Schedule.Holidays);
        Assert.Equal(StructureType.RC, g.Parameters.Structure);

        var legacy = ProjectFile.FromJson(Presets.All[0].Create().ToJson());
        Assert.Equal(StructureType.Wood, legacy.Parameters.Structure);
        Assert.Empty(legacy.Progress);
    }
}
