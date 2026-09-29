using BuildingSim.Core.Cost;
using BuildingSim.Core.Model;

namespace BuildingSim.Core.Schedule;

public enum HolidayMode { TwoDaysOff, SundayOnly }
public enum LinkType { FS, SS, FF }

public sealed record Link(string From, LinkType Type = LinkType.FS, int Lag = 0);

public sealed class ScheduleSettings
{
    public DateTime StartDate { get; set; } = new(2026, 11, 2);
    public HolidayMode Holidays { get; set; } = HolidayMode.TwoDaysOff;
    /// <summary>作業員・重機の多さ (1.0 = 標準。大きいほど工期が短い)。</summary>
    public double CrewFactor { get; set; } = 1.0;
    /// <summary>進捗を評価する基準日 (出来高・遅れの判定に使う)。</summary>
    public DateTime StatusDate { get; set; } = new(2026, 11, 2);
    public ScheduleSettings Clone() => (ScheduleSettings)MemberwiseClone();
}

/// <summary>
/// 稼働日カレンダー。土日 (または日曜) と、年末年始 (12/29〜1/3)・お盆 (8/13〜8/16) を休みとする。
/// 工程は「着工日から数えて何稼働日目か」の整数で計算し、表示のときだけ日付に直す。
/// </summary>
public sealed class WorkCalendar
{
    readonly List<DateTime> days = new();
    public DateTime Start { get; }
    public HolidayMode Mode { get; }

    public WorkCalendar(DateTime start, HolidayMode mode)
    {
        Mode = mode;
        var d = start.Date;
        while (!IsWorkday(d)) d = d.AddDays(1);
        Start = d;
    }

    public bool IsWorkday(DateTime d)
    {
        if (d.DayOfWeek == DayOfWeek.Sunday) return false;
        if (Mode == HolidayMode.TwoDaysOff && d.DayOfWeek == DayOfWeek.Saturday) return false;
        if ((d.Month == 12 && d.Day >= 29) || (d.Month == 1 && d.Day <= 3)) return false;
        if (d.Month == 8 && d.Day >= 13 && d.Day <= 16) return false;
        return true;
    }

    /// <summary>index 稼働日目 (0 始まり) の日付。</summary>
    public DateTime DateOf(int index)
    {
        if (index < 0) return Start.AddDays(index);
        if (days.Count == 0) days.Add(Start);
        while (days.Count <= index)
        {
            var d = days[^1].AddDays(1);
            while (!IsWorkday(d)) d = d.AddDays(1);
            days.Add(d);
        }
        return days[index];
    }

    /// <summary>date の終わりまでに経過した稼働日数。</summary>
    public int ElapsedAt(DateTime date)
    {
        if (date.Date < Start) return 0;
        int i = 0;
        while (DateOf(i) <= date.Date) i++;
        return i;
    }
}

public sealed class ScheduleTask
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Group { get; init; }          // 表示色のための区分
    public int Duration { get; set; }                    // 稼働日
    public List<Link> Preds { get; } = new();
    public string[] CostCodes { get; init; } = Array.Empty<string>();
    public double CostShare { get; init; } = 1;          // 同じコードを複数の作業で分けるときの割合
    public int Floor { get; init; } = -1;                // 躯体の階 (0 始まり)。それ以外は -1

    // CPM (稼働日インデックス)
    public int ES, EF, LS, LF;
    public int Float => LS - ES;
    public bool Critical => Float == 0;
    public DateTime Start { get; set; }
    public DateTime Finish { get; set; }
    public double Cost { get; set; }                     // 出来高の重み (円)
    public double Actual { get; set; }                   // 実績進捗 0〜1

    public double PlannedAt(int elapsed) => Duration <= 0 ? (elapsed >= ES ? 1 : 0) : Math.Clamp((double)(elapsed - ES) / Duration, 0, 1);
}

public sealed class ScheduleResult
{
    public required List<ScheduleTask> Tasks { get; init; }
    public required WorkCalendar Calendar { get; init; }
    public required ScheduleSettings Settings { get; init; }
    public int TotalWorkdays => Tasks.Max(t => t.EF);
    public DateTime StartDate => Calendar.Start;
    public DateTime FinishDate => Calendar.DateOf(TotalWorkdays - 1);
    public int CalendarDays => (FinishDate - StartDate).Days + 1;
    public double TotalCost => Tasks.Sum(t => t.Cost);

    public ScheduleTask? this[string id] => Tasks.FirstOrDefault(t => t.Id == id);

    /// <summary>その日の終わりの予定出来高 (0〜1)。</summary>
    public double PlannedValueAt(DateTime date)
    {
        int e = Calendar.ElapsedAt(date);
        return TotalCost <= 0 ? 0 : Tasks.Sum(t => t.Cost * t.PlannedAt(e)) / TotalCost;
    }

    /// <summary>実績出来高 (0〜1)。</summary>
    public double EarnedValue => TotalCost <= 0 ? 0 : Tasks.Sum(t => t.Cost * t.Actual) / TotalCost;

    /// <summary>基準日時点の遅れ (稼働日)。予定より進んでいれば負。</summary>
    public double DelayDays(ScheduleTask t)
    {
        int e = Calendar.ElapsedAt(Settings.StatusDate);
        return (t.PlannedAt(e) - t.Actual) * t.Duration;
    }

    /// <summary>クリティカルパス上の遅れの最大 = 竣工の遅れの見込み (稼働日)。</summary>
    public double ForecastDelay => Math.Max(0, Tasks.Where(t => t.Critical).Select(DelayDays).DefaultIfEmpty(0).Max());

    public string StatusOf(ScheduleTask t)
    {
        double d = DelayDays(t);
        if (t.Actual >= 1) return "完了";
        if (d > 0.5) return $"遅れ {d:0.#}日";
        if (t.Actual > 0) return d < -0.5 ? $"先行 {-d:0.#}日" : "進行中";
        int e = Calendar.ElapsedAt(Settings.StatusDate);
        return e >= t.ES ? "未着手" : "予定前";
    }

    /// <summary>予定出来高曲線 (S カーブ)。稼働日ごとの (日付, 累計割合)。</summary>
    public List<(DateTime Date, double Value)> PlannedCurve()
    {
        var list = new List<(DateTime, double)> { (StartDate.AddDays(-1), 0) };
        for (int d = 1; d <= TotalWorkdays; d++)
            list.Add((Calendar.DateOf(d - 1), TotalCost <= 0 ? 0 : Tasks.Sum(t => t.Cost * t.PlannedAt(d)) / TotalCost));
        return list;
    }

    /// <summary>その日に予定で作業中の工事。</summary>
    public IEnumerable<ScheduleTask> ActiveAt(DateTime date)
    {
        int e = Calendar.ElapsedAt(date);
        return Tasks.Where(t => t.ES < e && e <= t.EF && t.Duration > 0);
    }
}

/// <summary>
/// 数量から各工事の日数を見積もり (歩掛り = 1日あたりの施工量)、前後関係をつないで
/// クリティカルパス法 (CPM) で着手日・完了日・余裕日数を求める。
/// </summary>
public static class Scheduler
{
    public static ScheduleResult Build(BuildingModel m, QuantityResult q, EstimateResult? est, ScheduleSettings s, IReadOnlyDictionary<string, double>? progress = null)
    {
        var p = m.Params;
        int n = p.Floors;
        double crew = Math.Clamp(s.CrewFactor, 0.3, 3);
        int D(double days, int min = 1) => Math.Max(min, (int)Math.Ceiling(days / crew));
        var tasks = new List<ScheduleTask>();
        ScheduleTask T(string id, string name, string group, int dur, string[] codes, params Link[] preds)
        {
            var t = new ScheduleTask { Id = id, Name = name, Group = group, Duration = dur, CostCodes = codes };
            t.Preds.AddRange(preds);
            tasks.Add(t);
            return t;
        }

        bool small = q.FloorArea < 500;
        T("PRE", "準備工事・仮囲い", "仮設", small ? 5 : 10, new[] { "T01", "T04" });
        string afterPrep = "PRE";
        if (q.PileCount > 0)
        {
            T("PILE", $"杭工事 ({q.PileCount}本)", "杭・基礎", D(q.PileCount / 4.0 + 3, 3), new[] { "P01" }, new Link("PRE"));
            afterPrep = "PILE";
        }
        T("DIG", "山留め・根切り", "土工事", D(q.Qty("E01") / 200.0, 2), new[] { "E01", "E02", "E03" }, new Link(afterPrep));
        T("FND", "基礎工事", "杭・基礎", D(Math.Max(small ? 15 : 10, q.Qty("F01") / 20.0 + 7), 5), new[] { "F01", "F02", "F03" }, new Link("DIG"));

        // ---- 躯体
        string firstFrame, lastFrame;
        switch (p.Structure)
        {
            case StructureType.RC:
            {
                double baseDur = Math.Clamp(8 + m.BuildingArea / 80, 10, 30);
                // 3階より上は同じ作業の繰り返し (基準階サイクル) で慣れて速くなる。高層ほど効果が大きい
                double cycle = n > 10 ? 0.6 : 0.85;
                for (int i = 0; i < n; i++)
                    tasks.Add(new ScheduleTask
                    {
                        Id = $"K{i + 1}", Name = $"躯体 {i + 1}階 (配筋・型枠・打設)", Group = "躯体", Floor = i,
                        Duration = D(i < 3 ? baseDur : baseDur * cycle, 5),
                        CostCodes = new[] { "K01", "K02", "K03" }, CostShare = 1.0 / n,
                        Preds = { new Link(i == 0 ? "FND" : $"K{i}") },
                    });
                firstFrame = "K1"; lastFrame = $"K{n}";
                break;
            }
            case StructureType.Steel:
            {
                T("STL", "鉄骨建方", "躯体", D(Math.Max(5, q.Qty("K11") / 20.0), 3), new[] { "K11" }, new Link("FND"));
                int dur = D(Math.Max(3, 4 + m.BuildingArea / 250), 2);
                for (int i = 0; i < n; i++)
                    tasks.Add(new ScheduleTask
                    {
                        Id = $"K{i + 1}", Name = $"デッキ・床コン {i + 1}階", Group = "躯体", Duration = dur, Floor = i,
                        CostCodes = new[] { "K12", "K13" }, CostShare = 1.0 / n,
                        Preds = { i == 0 ? new Link("STL", LinkType.SS, Math.Max(1, tasks.Single(t => t.Id == "STL").Duration / 3)) : new Link($"K{i}") },
                    });
                tasks.Single(t => t.Id == $"K{n}").Preds.Add(new Link("STL"));
                firstFrame = "STL"; lastFrame = $"K{n}";
                // 耐火被覆は建方が進んだ階から追いかけて吹き付ける
                if (q.Has("K14"))
                    T("FIRE", "耐火被覆", "躯体", D(Math.Max(10, q.Qty("K14") / 800.0), 5), new[] { "K14" },
                        new Link("K2", LinkType.SS), new Link(lastFrame, LinkType.FF, 10));
                break;
            }
            default:
                T("KW", "建方・上棟", "躯体", D(2 + n, 2), new[] { "K21", "K22", "K23" }, new Link("FND"));
                firstFrame = lastFrame = "KW";
                break;
        }

        double scaffoldArea = q.Qty("T02");
        if (p.Structure == StructureType.Wood)
            T("SCF", "外部足場 組立", "仮設", D(Math.Max(2, scaffoldArea / 300.0)), new[] { "T02", "T03" }, new Link(lastFrame));
        else
            T("SCF", "外部足場 組立 (躯体に追従)", "仮設", 1, new[] { "T02", "T03" }, new Link(firstFrame, LinkType.SS), new Link(lastFrame, LinkType.FF, 3));

        T("ROOF", "屋根・防水", "屋根・外装", D(Math.Max(3, (q.Qty("R01") + q.Qty("R02")) / 80.0 + (p.Roof == RoofType.Flat ? 3 : 0)), 2),
            new[] { "R01", "R02", "R03", "N02" }, new Link(lastFrame));
        string extPred = p.Structure == StructureType.Wood ? "ROOF" : $"K{Math.Min(n, 3)}";
        var ext = T("EXT", "外装・サッシ", "屋根・外装", D(Math.Max(small ? 15 : 7, (q.Qty("X01") + q.Qty("D01")) / 150.0), 4),
            new[] { "X01", "X02", "D01", "D02", "N01" }, new Link(extPred), new Link(lastFrame, LinkType.FF, 10));
        T("MEP", "設備工事 (電気・給排水・空調)", "設備", D(Math.Max(15, q.FloorArea / 120.0), 8),
            new[] { "M01", "M02", "M03" }, new Link("EXT", LinkType.SS, 5), new Link("ROOF", LinkType.FF, 20)); // 下の階から追いかけて施工
        var intr = T("INT", "内装工事", "内装", D(Math.Max(small ? 30 : 15, q.FloorArea / 100.0), 8), new[] { "I01", "I02", "I03", "I04", "D03" },
            new Link("EXT", LinkType.SS, (int)Math.Ceiling(ext.Duration * 0.4)), new Link("MEP", LinkType.FF, 5));
        if (tasks.Any(t => t.Id == "FIRE")) intr.Preds.Add(new Link("FIRE"));
        if (q.ElevatorCount > 0) T("EV", $"昇降機 ({q.ElevatorCount}台)", "設備", D(40 + 2 * n, 20), new[] { "M04" }, new Link(lastFrame));
        T("SCFD", "外部足場 解体", "仮設", D(Math.Max(3, scaffoldArea / 500.0)), Array.Empty<string>(), new Link("EXT"));
        T("YARD", "外構工事", "外構", D(Math.Max(5, q.Qty("G01") / 150.0), 3), new[] { "G01" }, new Link("SCFD"));
        var fin = T("INSP", "検査・引渡し", "検査", small ? 5 : 10, Array.Empty<string>(), new Link("INT"), new Link("MEP"), new Link("YARD"));
        if (q.ElevatorCount > 0) fin.Preds.Add(new Link("EV"));

        Cpm(tasks);
        if (p.Structure != StructureType.Wood)
        {
            // 足場は躯体と一緒に上がっていくので、躯体の着手から最上階 + 3日 までの長さにして計算し直す
            var byId = tasks.ToDictionary(t => t.Id);
            byId["SCF"].Duration = Math.Max(1, byId[lastFrame].EF + 3 - byId[firstFrame].ES);
            Cpm(tasks);
        }

        // 出来高の重み = 見積の直接工事費 (見積が無ければ日数)
        var amount = est?.Lines.ToDictionary(l => l.Item.Code, l => l.Amount) ?? new Dictionary<string, double>();
        foreach (var t in tasks)
        {
            t.Cost = est == null ? t.Duration : t.CostCodes.Sum(c => amount.GetValueOrDefault(c)) * t.CostShare;
            if (progress != null && progress.TryGetValue(t.Id, out var a)) t.Actual = Math.Clamp(a, 0, 1);
        }

        var cal = new WorkCalendar(s.StartDate, s.Holidays);
        foreach (var t in tasks)
        {
            t.Start = cal.DateOf(t.ES);
            t.Finish = cal.DateOf(Math.Max(t.ES, t.EF - 1));
        }
        return new ScheduleResult { Tasks = tasks, Calendar = cal, Settings = s.Clone() };
    }

    /// <summary>クリティカルパス法。tasks は先行作業が必ず前に並んでいること。</summary>
    public static void Cpm(List<ScheduleTask> tasks)
    {
        var byId = tasks.ToDictionary(t => t.Id);
        foreach (var t in tasks)
        {
            int es = 0;
            foreach (var l in t.Preds)
            {
                var pr = byId[l.From];
                es = Math.Max(es, l.Type switch
                {
                    LinkType.SS => pr.ES + l.Lag,
                    LinkType.FF => pr.EF + l.Lag - t.Duration,
                    _ => pr.EF + l.Lag,
                });
            }
            t.ES = es;
            t.EF = es + t.Duration;
        }
        int end = tasks.Max(t => t.EF);
        foreach (var t in tasks) { t.LF = end; t.LS = end - t.Duration; }
        for (int i = tasks.Count - 1; i >= 0; i--)
        {
            var succ = tasks[i];
            foreach (var l in succ.Preds)
            {
                var pr = byId[l.From];
                int lf = l.Type switch
                {
                    LinkType.SS => succ.LS - l.Lag + pr.Duration,
                    LinkType.FF => succ.LF - l.Lag,
                    _ => succ.LS - l.Lag,
                };
                if (lf < pr.LF) { pr.LF = lf; pr.LS = lf - pr.Duration; }
            }
        }
    }
}
