using System.Globalization;
using BuildingSim.App.Controls;
using BuildingSim.Core.Cost;
using BuildingSim.Core.Export;
using BuildingSim.Core.Model;
using BuildingSim.Core.Rendering;
using BuildingSim.Core.Schedule;

namespace BuildingSim.App;

/// <summary>積算・見積・工程管理のタブ。モデルが変わるたびに自動で計算し直す。</summary>
public sealed partial class MainForm
{
    QuantityResult quantities = null!;
    EstimateResult estimate = null!;
    ScheduleResult schedule = null!;
    EstimateSettings estSettings = new();
    Dictionary<string, double> priceOverrides = new();
    ScheduleSettings schedSettings = new();
    Dictionary<string, double> progress = new();
    bool fillingGrid;

    DataGridView gridQty = null!, gridEst = null!, gridTasks = null!;
    Label lblQty = null!;
    DrawingCanvas canvasQuote = null!, canvasGantt = null!, canvasSCurve = null!;
    NumericUpDown numRegion = null!, numCommon = null!, numSiteMgmt = null!, numAdmin = null!;
    DateTimePicker dtpStart = null!, dtpStatus = null!;
    ComboBox cmbHoliday = null!, cmbCrew = null!;
    ViewportControl viewStage = null!;
    TrackBar trkStage = null!;
    CheckBox chkStageActual = null!;
    Label lblStage = null!;
    ConstructionState? stageState;

    TabPage pageQty = null!, pageEst = null!, pageSched = null!;

    static DataGridView Grid(bool readOnly) => new()
    {
        Dock = DockStyle.Fill, ReadOnly = readOnly, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        Font = Ui.Font, BackgroundColor = Color.White, SelectionMode = DataGridViewSelectionMode.CellSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AllowUserToResizeRows = false,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
    };

    // ================================================================== 積算
    TabPage BuildQuantityTab()
    {
        pageQty = Page("積算");
        gridQty = Grid(true);
        foreach (var (h, w, right) in new[] { ("工種", 110, false), ("記号", 45, false), ("項目", 130, false), ("仕様", 170, false), ("数量", 90, true), ("単位", 45, false), ("算出根拠 (学習用の係数)", 360, false) })
        {
            int i = gridQty.Columns.Add(h, h);
            gridQty.Columns[i].FillWeight = w;
            if (right) gridQty.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
        lblQty = new Label { Dock = DockStyle.Top, Height = 46, Font = Ui.Font, Padding = new Padding(8, 6, 8, 2), BackColor = Color.FromArgb(0xFA, 0xFB, 0xFC) };
        var bar = Ui.Bar(Ui.Label("3D モデルの寸法から工事数量を自動で拾います (形・階数・構造を変えるとすぐ更新)。"),
            Ui.Button("CSV で保存...", (_, _) => ExportQuantityCsv()));
        pageQty.Controls.Add(gridQty);
        pageQty.Controls.Add(lblQty);
        pageQty.Controls.Add(bar);
        return pageQty;
    }

    // ================================================================== 見積
    TabPage BuildEstimateTab()
    {
        pageEst = Page("見積");
        gridEst = Grid(false);
        foreach (var (h, w, right) in new[] { ("工種", 100, false), ("記号", 40, false), ("項目", 120, false), ("数量", 75, true), ("単位", 40, false), ("単価 (円) ※編集可", 95, true), ("金額 (円)", 105, true) })
        {
            int i = gridEst.Columns.Add(h, h);
            gridEst.Columns[i].FillWeight = w;
            gridEst.Columns[i].ReadOnly = i != 5;
            if (right) gridEst.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
        gridEst.Columns[5].DefaultCellStyle.BackColor = Color.FromArgb(0xFF, 0xFD, 0xE8);
        gridEst.CellEndEdit += (_, e) => OnUnitPriceEdited(e.RowIndex);
        canvasQuote = new DrawingCanvas { Dock = DockStyle.Fill, BackColor = Color.FromArgb(0xE9, 0xEC, 0xEF) };
        canvasQuote.Painter = (g, r) => { if (estimate != null) Drawings.PaintQuote(g, r, model, estimate, schedule, QuoteAttachment); };

        numRegion = Ui.Num(0.5m, 2, 1, 2, 0.05m, 60);
        numCommon = Ui.Num(0, 30, 5, 1, 0.5m, 55);
        numSiteMgmt = Ui.Num(0, 30, 8, 1, 0.5m, 55);
        numAdmin = Ui.Num(0, 30, 7, 1, 0.5m, 55);
        foreach (var n in new[] { numRegion, numCommon, numSiteMgmt, numAdmin })
            n.ValueChanged += (_, _) => { if (!loadingUi) { ReadEstimateSettings(); RecomputeCost(); } };
        var bar = Ui.Bar(Ui.Label("地域・時期係数"), numRegion, Ui.Label("共通仮設費 %"), numCommon, Ui.Label("現場管理費 %"), numSiteMgmt, Ui.Label("一般管理費等 %"), numAdmin,
            Ui.Button("単価を既定に戻す", (_, _) => { priceOverrides.Clear(); RecomputeCost(); }),
            Ui.Button("見積書を画像保存...", (_, _) => SaveCanvasPng(canvasQuote, "見積書", 1240, 1754)),
            Ui.Button("見積書＋別紙を PDF 保存...", (_, _) => SaveRegionPdf(includeQuote: true)),
            Ui.Button("内訳 CSV...", (_, _) => ExportEstimateCsv()));

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        layout.Controls.Add(gridEst, 0, 0);
        layout.Controls.Add(canvasQuote, 1, 0);
        pageEst.Controls.Add(layout);
        pageEst.Controls.Add(bar);
        return pageEst;
    }

    /// <summary>読み込んだ見積・工程の条件を画面に反映する。</summary>
    void WriteCostSettings()
    {
        loadingUi = true;
        numRegion.Set(estSettings.RegionFactor);
        numCommon.Set(estSettings.CommonTemporaryRate * 100);
        numSiteMgmt.Set(estSettings.SiteManagementRate * 100);
        numAdmin.Set(estSettings.GeneralAdminRate * 100);
        dtpStart.Value = schedSettings.StartDate;
        dtpStatus.Value = schedSettings.StatusDate;
        cmbHoliday.Select(schedSettings.Holidays);
        cmbCrew.Select(schedSettings.CrewFactor);
        loadingUi = false;
    }

    void ReadEstimateSettings()
    {
        estSettings.RegionFactor = numRegion.D();
        estSettings.CommonTemporaryRate = numCommon.D() / 100;
        estSettings.SiteManagementRate = numSiteMgmt.D() / 100;
        estSettings.GeneralAdminRate = numAdmin.D() / 100;
    }

    void OnUnitPriceEdited(int row)
    {
        if (fillingGrid || row < 0 || gridEst.Rows[row].Tag is not string code) return;
        var text = Convert.ToString(gridEst.Rows[row].Cells[5].Value)?.Replace(",", "").Replace("¥", "").Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0) priceOverrides[code] = v;
        else SetStatus("単価は数値で入力してください。");
        BeginInvoke(() => RecomputeCost()); // 編集中のセルを書き換えないよう、編集が終わってから
    }

    // ================================================================== 工程管理
    TabPage BuildScheduleTab()
    {
        pageSched = Page("工程管理");
        dtpStart = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 110, Value = schedSettings.StartDate, Font = Ui.Font };
        dtpStatus = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 110, Value = schedSettings.StatusDate, Font = Ui.Font };
        cmbHoliday = Ui.Combo(new[] { new Item<HolidayMode>("週休2日 (土日休)", HolidayMode.TwoDaysOff), new Item<HolidayMode>("週休1日 (日曜休)", HolidayMode.SundayOnly) }, 130);
        cmbCrew = Ui.Combo(new[] { new Item<double>("作業員 少なめ (×0.7)", 0.7), new Item<double>("作業員 標準", 1.0), new Item<double>("作業員 多め (×1.5)", 1.5) }, 150);
        cmbCrew.SelectedIndex = 1;
        dtpStart.ValueChanged += (_, _) => ScheduleSettingsChanged();
        dtpStatus.ValueChanged += (_, _) => ScheduleSettingsChanged();
        cmbHoliday.SelectedIndexChanged += (_, _) => ScheduleSettingsChanged();
        cmbCrew.SelectedIndexChanged += (_, _) => ScheduleSettingsChanged();

        var bar = Ui.Bar(Ui.Label("着工日"), dtpStart, cmbHoliday, cmbCrew, Ui.Label("基準日 (進捗を見る日)"), dtpStatus,
            Ui.Button("基準日まで予定どおり進んだことにする", (_, _) => FillPlannedProgress()),
            Ui.Button("実績をクリア", (_, _) => { progress.Clear(); RecomputeCost(); }),
            Ui.Button("工程表を画像保存...", (_, _) => SaveCanvasPng(canvasGantt, "工程表", 1800, 1000)),
            Ui.Button("CSV...", (_, _) => ExportScheduleCsv()));

        gridTasks = Grid(false);
        foreach (var (h, w, right) in new[] { ("作業", 140, false), ("開始", 52, false), ("完了", 52, false), ("日数", 38, true), ("余裕", 38, true), ("予定%", 44, true), ("実績%", 50, true), ("状況", 66, false) })
        {
            int i = gridTasks.Columns.Add(h, h);
            gridTasks.Columns[i].FillWeight = w;
            gridTasks.Columns[i].ReadOnly = i != 6;
            if (right) gridTasks.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
        gridTasks.Columns[6].DefaultCellStyle.BackColor = Color.FromArgb(0xFF, 0xFD, 0xE8);
        gridTasks.Columns[6].ToolTipText = "実績の進捗 (%) を入力すると、遅れ・出来高・施工ステップ図 (実績で表示) に反映されます";
        foreach (DataGridViewColumn c in gridTasks.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
        gridTasks.CellEndEdit += (_, e) => OnProgressEdited(e.RowIndex);

        canvasGantt = new DrawingCanvas { Dock = DockStyle.Fill };
        canvasGantt.Painter = (g, r) => { if (schedule != null) Drawings.PaintGantt(g, r, schedule, StageDate); };
        canvasSCurve = new DrawingCanvas { Dock = DockStyle.Fill };
        canvasSCurve.Painter = (g, r) => { if (schedule != null) Drawings.PaintSCurve(g, r, schedule, StageDate); };

        viewStage = new ViewportControl { Dock = DockStyle.Fill };
        viewStage.Options.Shadows = false;
        viewStage.Overlay = (g, r) =>
        {
            if (stageState == null) return;
            var lines = new List<string> { $"{StageDate:yyyy/M/d} の姿 ({(chkStageActual.Checked ? "実績" : "予定")})  出来高 {stageState.Progress:P0}" };
            lines.AddRange(stageState.Active.Take(4).Select(a => "・" + a));
            if (stageState.Active.Count == 0) lines.Add(stageState.Progress >= 1 ? "・竣工" : "・作業なし (休工日 / 着工前)");
            Drawings.InfoBox(g, r, lines);
        };
        trkStage = new TrackBar { Dock = DockStyle.Fill, TickStyle = TickStyle.None, Minimum = 0, Maximum = 100 };
        trkStage.ValueChanged += (_, _) => UpdateStage();
        chkStageActual = new CheckBox { Text = "実績で表示", AutoSize = true, Margin = new Padding(4, 6, 4, 2) };
        chkStageActual.CheckedChanged += (_, _) => UpdateStage();
        lblStage = new Label { AutoSize = true, Font = Ui.Font, Margin = new Padding(4, 7, 4, 2) };
        var stageBar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 34, ColumnCount = 4, BackColor = Color.FromArgb(0xF4, 0xF6, 0xF8) };
        stageBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        stageBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stageBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        stageBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        stageBar.Controls.Add(Ui.Label("施工ステップ 表示日"), 0, 0);
        stageBar.Controls.Add(trkStage, 1, 0);
        stageBar.Controls.Add(lblStage, 2, 0);
        stageBar.Controls.Add(chkStageActual, 3, 0);
        var stagePanel = new Panel { Dock = DockStyle.Fill };
        stagePanel.Controls.Add(viewStage);
        stagePanel.Controls.Add(stageBar);

        var rightPane = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
        rightPane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        rightPane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        rightPane.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
        rightPane.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
        rightPane.Controls.Add(canvasGantt, 0, 0);
        rightPane.SetColumnSpan(canvasGantt, 2);
        rightPane.Controls.Add(canvasSCurve, 0, 1);
        rightPane.Controls.Add(stagePanel, 1, 1);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        layout.Controls.Add(gridTasks, 0, 0);
        layout.Controls.Add(rightPane, 1, 0);
        pageSched.Controls.Add(layout);
        pageSched.Controls.Add(bar);
        return pageSched;
    }

    DateTime StageDate => schedule == null ? DateTime.Today : schedule.StartDate.AddDays(trkStage.Value - 3);

    void ScheduleSettingsChanged()
    {
        if (loadingUi) return;
        schedSettings.StartDate = dtpStart.Value.Date;
        schedSettings.StatusDate = dtpStatus.Value.Date;
        schedSettings.Holidays = cmbHoliday.Value<HolidayMode>();
        schedSettings.CrewFactor = cmbCrew.Value<double>();
        RecomputeCost();
    }

    void OnProgressEdited(int row)
    {
        if (fillingGrid || row < 0 || gridTasks.Rows[row].Tag is not string id) return;
        var text = Convert.ToString(gridTasks.Rows[row].Cells[6].Value)?.Replace("%", "").Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) progress[id] = Math.Clamp(v, 0, 100) / 100;
        else if (string.IsNullOrEmpty(text)) progress.Remove(id);
        BeginInvoke(() => RecomputeCost());
    }

    /// <summary>学習用: 基準日までの予定進捗をそのまま実績に入れる (少し遅れさせる作業を 1 つ混ぜる)。</summary>
    void FillPlannedProgress()
    {
        int e = schedule.Calendar.ElapsedAt(schedSettings.StatusDate);
        progress.Clear();
        foreach (var t in schedule.Tasks) { double pl = t.PlannedAt(e); if (pl > 0) progress[t.Id] = Math.Round(pl, 2); }
        // 基準日に進行中の作業のうちクリティカルなものを 2 割遅らせる (遅れの表示を体験できるように)
        var late = schedule.Tasks.FirstOrDefault(t => t.Critical && t.PlannedAt(e) is > 0 and < 1);
        if (late != null) progress[late.Id] = Math.Round(Math.Max(0, late.PlannedAt(e) - 0.2), 2);
        RecomputeCost();
        SetStatus(late != null ? $"基準日まで予定どおり進んだ実績を入れ、「{late.Name}」だけ 2 割遅らせました。" : "基準日までの予定進捗を実績に入れました。");
    }

    // ================================================================== 計算と表示
    void RecomputeCost()
    {
        if (model == null || gridQty == null) return;
        quantities = QuantityTakeoff.Run(model);
        estimate = Estimator.Run(quantities, model.Params, estSettings, priceOverrides);
        schedule = Scheduler.Build(model, quantities, estimate, schedSettings, progress);
        FillQuantityGrid();
        FillEstimateGrid();
        FillTaskGrid();
        int max = schedule.CalendarDays + 10;
        if (trkStage.Maximum != max)
        {
            // 初回は工期の 45% あたり (躯体が立ち上がっている頃) を表示する
            int v = stageInitialized ? Math.Min(trkStage.Value, max) : max * 45 / 100;
            trkStage.Maximum = max;
            trkStage.Value = v;
            stageInitialized = true;
        }
        UpdateStage();
        canvasQuote.Invalidate();
        canvasGantt.Invalidate();
        canvasSCurve.Invalidate();
    }

    void FillQuantityGrid()
    {
        fillingGrid = true;
        int first = gridQty.FirstDisplayedScrollingRowIndex;
        gridQty.Rows.Clear();
        string? cat = null;
        foreach (var it in quantities.Items)
        {
            if (it.Category != cat)
            {
                cat = it.Category;
                int hr = gridQty.Rows.Add(cat, "", "", "", "", "", "");
                StyleHeader(gridQty.Rows[hr]);
            }
            gridQty.Rows.Add("", it.Code, it.Name, it.Spec, $"{it.Quantity:#,0.##}", it.Unit, it.Basis);
        }
        if (first >= 0 && first < gridQty.Rows.Count) gridQty.FirstDisplayedScrollingRowIndex = first;
        fillingGrid = false;
        var q = quantities;
        string main = model.Params.Structure switch
        {
            StructureType.RC => $"躯体コンクリート {q.Qty("K01"):#,0} m³ / 鉄筋 {q.Qty("K02"):#,0} t / 型枠 {q.Qty("K03"):#,0} m²",
            StructureType.Steel => $"鉄骨 {q.Qty("K11"):#,0} t ({q.Qty("K11") / q.FloorArea * 1000:0} kg/m²) / デッキ {q.Qty("K12"):#,0} m²",
            _ => $"構造材 {q.Qty("K21"):#,0.0} m³ / 合板 {q.Qty("K22"):#,0} m²",
        };
        lblQty.Text = $"延床面積 {q.FloorArea:#,0.0} m²  建築面積 {q.BuildingArea:#,0.0} m²  外周 {q.Perimeter:#,0.0} m  最高高さ {q.Height:0.0} m   " +
                      $"窓 {q.WindowCount} 箇所  杭 {(q.PileCount > 0 ? $"{q.PileCount}本×{q.PileLength:0}m" : "なし (直接基礎)")}  EV {q.ElevatorCount} 台\n主要数量: {main} / 外部足場 {q.Qty("T02"):#,0} m²";
    }

    void FillEstimateGrid()
    {
        fillingGrid = true;
        int first = gridEst.FirstDisplayedScrollingRowIndex;
        gridEst.Rows.Clear();
        foreach (var (cat, amt) in estimate.ByCategory())
        {
            int hr = gridEst.Rows.Add(cat, "", "", "", "", "", $"{amt:#,0}");
            StyleHeader(gridEst.Rows[hr]);
            gridEst.Rows[hr].ReadOnly = true;
            foreach (var l in estimate.Lines.Where(x => x.Item.Category == cat))
            {
                int i = gridEst.Rows.Add("", l.Item.Code, l.Item.Name, $"{l.Item.Quantity:#,0.##}", l.Item.Unit, $"{l.UnitPrice:#,0}", $"{l.Amount:#,0}");
                gridEst.Rows[i].Tag = l.Item.Code;
                if (l.Overridden) gridEst.Rows[i].Cells[5].Style.BackColor = Color.FromArgb(0xFF, 0xE0, 0xB2);
            }
        }
        void Total(string name, double v)
        {
            int i = gridEst.Rows.Add(name, "", "", "", "", "", $"{v:#,0}");
            StyleHeader(gridEst.Rows[i]);
            gridEst.Rows[i].ReadOnly = true;
            gridEst.Rows[i].DefaultCellStyle.BackColor = Color.FromArgb(0xE3, 0xEC, 0xF7);
        }
        Total("直接工事費 計", estimate.DirectCost);
        Total("共通仮設費", estimate.CommonTemporary);
        Total("現場管理費", estimate.SiteManagement);
        Total("一般管理費等", estimate.GeneralAdmin);
        Total("工事価格 (税抜)", estimate.Subtotal);
        Total("消費税", estimate.Tax);
        Total("合計 (税込)", estimate.Total);
        if (first >= 0 && first < gridEst.Rows.Count) gridEst.FirstDisplayedScrollingRowIndex = first;
        fillingGrid = false;
    }

    void FillTaskGrid()
    {
        fillingGrid = true;
        int first = gridTasks.FirstDisplayedScrollingRowIndex;
        gridTasks.Rows.Clear();
        int e = schedule.Calendar.ElapsedAt(schedSettings.StatusDate);
        foreach (var t in schedule.Tasks)
        {
            string status = schedule.StatusOf(t);
            int i = gridTasks.Rows.Add(t.Name, $"{t.Start:M/d}", $"{t.Finish:M/d}", t.Duration, t.Float, $"{t.PlannedAt(e) * 100:0}", progress.ContainsKey(t.Id) ? $"{t.Actual * 100:0}" : "", status);
            var row = gridTasks.Rows[i];
            row.Tag = t.Id;
            if (t.Critical) row.Cells[0].Style.ForeColor = Color.Firebrick;
            row.Cells[7].Style.ForeColor = status.StartsWith("遅れ") ? Color.Firebrick : status == "完了" ? Color.SeaGreen : Color.Black;
        }
        if (first >= 0 && first < gridTasks.Rows.Count) gridTasks.FirstDisplayedScrollingRowIndex = first;
        fillingGrid = false;
    }

    static void StyleHeader(DataGridViewRow row)
    {
        row.DefaultCellStyle.BackColor = Color.FromArgb(0xEE, 0xF1, 0xF5);
        row.DefaultCellStyle.Font = new Font("Yu Gothic UI", 9f, FontStyle.Bold);
    }

    void UpdateStage()
    {
        if (schedule == null || model == null) return;
        stageState = ConstructionStage.StateAt(model, schedule, StageDate, chkStageActual.Checked);
        if (!stageFramed)
        {
            // 視点は完成形に合わせる (建設途中の形に合わせると、建物が伸びるたびに画面からはみ出す)
            viewStage.SetScene(SceneBuilder.Compose(model.Mesh, null, groundMesh), false);
            viewStage.SetView("南東");
            stageFramed = true;
        }
        viewStage.SetScene(SceneBuilder.Compose(ConstructionStage.BuildMesh(model, stageState), null, groundMesh), false);
        lblStage.Text = $"{StageDate:yyyy/M/d}";
        canvasGantt.Invalidate();
        canvasSCurve.Invalidate();
    }

    bool stageFramed, stageInitialized;

    // ================================================================== CSV
    void ExportQuantityCsv()
    {
        var path = Ui.SaveDialog("CSV (*.csv)|*.csv", Path.GetFileName(Stamp("積算数量")) + ".csv");
        if (path == null) return;
        Exporters.WriteCsv(path, new[] { "工種", "記号", "項目", "仕様", "数量", "単位", "算出根拠" },
            quantities.Items.Select(i => new object[] { i.Category, i.Code, i.Name, i.Spec, i.Quantity, i.Unit, i.Basis }));
        SetStatus($"積算数量を保存しました: {path}");
    }

    void ExportEstimateCsv()
    {
        var path = Ui.SaveDialog("CSV (*.csv)|*.csv", Path.GetFileName(Stamp("見積内訳")) + ".csv");
        if (path == null) return;
        var rows = estimate.Lines.Select(l => new object[] { l.Item.Category, l.Item.Code, l.Item.Name, l.Item.Spec, l.Item.Quantity, l.Item.Unit, l.UnitPrice, l.Amount, l.Overridden ? "上書き" : "" }).ToList();
        foreach (var (name, v) in new[] { ("直接工事費 計", estimate.DirectCost), ("共通仮設費", estimate.CommonTemporary), ("現場管理費", estimate.SiteManagement),
                     ("一般管理費等", estimate.GeneralAdmin), ("工事価格 (税抜)", estimate.Subtotal), ("消費税", estimate.Tax), ("合計 (税込)", estimate.Total) })
            rows.Add(new object[] { name, "", "", "", "", "", "", v, "" });
        Exporters.WriteCsv(path, new[] { "工種", "記号", "項目", "仕様", "数量", "単位", "単価", "金額", "備考" }, rows);
        SetStatus($"見積内訳を保存しました: {path}");
    }

    void ExportScheduleCsv()
    {
        var path = Ui.SaveDialog("CSV (*.csv)|*.csv", Path.GetFileName(Stamp("工程表")) + ".csv");
        if (path == null) return;
        int e = schedule.Calendar.ElapsedAt(schedSettings.StatusDate);
        Exporters.WriteCsv(path, new[] { "ID", "作業", "開始", "完了", "稼働日数", "余裕日数", "クリティカル", "出来高の重み(円)", "予定進捗%", "実績進捗%", "状況", "先行作業" },
            schedule.Tasks.Select(t => new object[] { t.Id, t.Name, t.Start.ToString("yyyy/MM/dd"), t.Finish.ToString("yyyy/MM/dd"), t.Duration, t.Float, t.Critical ? "○" : "",
                t.Cost, t.PlannedAt(e) * 100, t.Actual * 100, schedule.StatusOf(t), string.Join(" ", t.Preds.Select(l => $"{l.From}{(l.Type == LinkType.FS ? "" : l.Type.ToString())}{(l.Lag != 0 ? $"+{l.Lag}" : "")}")) }));
        SetStatus($"工程表を保存しました: {path}");
    }
}
