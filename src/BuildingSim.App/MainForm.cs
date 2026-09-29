using BuildingSim.App.Controls;
using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;
using BuildingSim.Core.Rendering;
using BuildingSim.Core.Simulation;

namespace BuildingSim.App;

/// <summary>
/// メイン画面。左 = パラメーター、右 = タブ (3Dモデル / 図面 / 日影図 / 日射 / 熱負荷 / 地震 / 公開情報 / 解説)。
/// </summary>
public sealed partial class MainForm : Form
{
    // ---- 状態 ----
    BuildingParameters prm = Presets.All[2].Create();
    BuildingModel model = null!;
    ClimateData climate;
    List<NeighborBuilding> neighbors = new();
    Mesh neighborMesh = new();
    Mesh groundMesh = new();
    int neighborsExcluded;
    ShadowStudyResult? shadowResult;
    SolarStudyResult? solarResult;
    ThermalResult? thermalResult;
    SeismicResult? seismicResult;
    readonly Dictionary<double, (List<(Vec2 A, Vec2 B, EdgeKind Kind)> Segs, Camera Cam)> elevationCache = new();
    double lastExtent;
    bool loadingUi;
    string? currentFile;
    readonly PublicDataClient client = new();
    readonly System.Windows.Forms.Timer regenTimer = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer playTimer = new() { Interval = 220 };
    readonly string[] args;

    // ---- 左パネルの入力 ----
    ComboBox cmbPreset = null!, cmbUse = null!, cmbStructure = null!, cmbShape = null!, cmbRoof = null!;
    NumericUpDown numWidth = null!, numDepth = null!, numWing = null!, numFloors = null!, numH1 = null!, numH = null!;
    NumericUpDown numPitch = null!, numWindow = null!, numEave = null!, numSpan = null!, numAzimuth = null!;
    ComboBox cmbInsulation = null!, cmbGlazing = null!, cmbCity = null!, cmbZ = null!, cmbSoil = null!;
    NumericUpDown numLat = null!, numLon = null!, numSiteW = null!, numSiteD = null!;
    DateTimePicker dtpDate = null!;
    TrackBar trkTime = null!;
    Label lblTime = null!, lblInfo = null!;
    Button btnPlay = null!;

    TabControl tabs = null!;
    readonly ToolStripStatusLabel stStatus = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel stRender = new();

    public MainForm(string[] args)
    {
        this.args = args;
        climate = BuiltInClimate.Nearest(prm.Latitude, prm.Longitude);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "建物 3D CAD・シミュレーション学習ツール";
        Font = Ui.Font;
        Size = new Size(1440, 900);
        MinimumSize = new Size(1100, 700);
        StartPosition = FormStartPosition.CenterScreen;

        tabs = new TabControl { Dock = DockStyle.Fill, Font = new Font("Yu Gothic UI", 9.5f) };
        BuildTabs();
        var left = BuildLeftPanel();
        var splitter = new Splitter { Dock = DockStyle.Left, Width = 5, BackColor = Color.FromArgb(0xDD, 0xE2, 0xE8) };
        var status = new StatusStrip();
        status.Items.AddRange(new ToolStripItem[] { stStatus, stRender });

        Controls.Add(tabs);
        Controls.Add(splitter);
        Controls.Add(left);
        Controls.Add(status);
        Controls.Add(BuildMenu());
        ResumeLayout(false);
        PerformLayout();

        client.Log = s => BeginInvoke(() => Log(s));
        regenTimer.Tick += (_, _) => { regenTimer.Stop(); Regenerate(); };
        playTimer.Tick += (_, _) => StepAnimation();
        WriteParams();
        Regenerate();
        Shown += async (_, _) => await OnShownAsync();
    }

    // ================================================================== メニュー
    MenuStrip BuildMenu()
    {
        var ms = new MenuStrip { Font = Ui.Font };
        var file = new ToolStripMenuItem("ファイル(&F)");
        file.DropDownItems.Add("新規 (既定値に戻す)", null, (_, _) =>
        {
            prm = Presets.All[2].Create(); currentFile = null;
            estSettings = new(); priceOverrides = new(); schedSettings = new(); progress = new();
            WriteParams(); WriteCostSettings(); Regenerate();
        });
        file.DropDownItems.Add("プロジェクトを開く (建物・見積・工程)...", null, (_, _) => OpenParams());
        file.DropDownItems.Add("プロジェクトを保存 (建物・見積・工程)...", null, (_, _) => SaveParams());
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("3D モデルを OBJ で書き出し...", null, (_, _) => ExportObj());
        file.DropDownItems.Add("3D モデルを STL で書き出し (3Dプリンタ用)...", null, (_, _) => ExportStl());
        file.DropDownItems.Add("図面を DXF で書き出し (2D CAD用)...", null, (_, _) => ExportDxf());
        file.DropDownItems.Add("表示中の画面を PNG で保存...", null, (_, _) => SaveCurrentTabPng());
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("保存先フォルダを開く", null, (_, _) => OpenFolder(Ui.OutputDir));
        file.DropDownItems.Add("終了", null, (_, _) => Close());
        var help = new ToolStripMenuItem("ヘルプ(&H)");
        help.DropDownItems.Add("解説を表示", null, (_, _) => tabs.SelectedIndex = tabs.TabPages.Count - 1);
        help.DropDownItems.Add("キャッシュ (取得済みデータ) を削除", null, (_, _) => Log($"キャッシュを {new DataCache().Clear()} 件削除しました。"));
        ms.Items.Add(file);
        ms.Items.Add(help);
        return ms;
    }

    // ================================================================== 左パネル
    Control BuildLeftPanel()
    {
        var panel = new Panel { Dock = DockStyle.Left, Width = 330, AutoScroll = true, BackColor = Color.FromArgb(0xFA, 0xFB, 0xFC) };
        var stack = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Location = new Point(0, 0), Padding = new Padding(6, 4, 4, 4),
        };
        panel.Controls.Add(stack);

        // プリセット
        cmbPreset = Ui.Combo(Presets.All.Select((x, i) => new Item<int>(x.Name, i)), 205);
        cmbPreset.Select(2);
        var g0 = Group("プリセット (代表的な建物)", stack);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(cmbPreset);
        row.Controls.Add(Ui.Button("適用", (_, _) => { prm = Presets.All[cmbPreset.Value<int>()].Create(); CopySiteTo(prm); WriteParams(); Regenerate(); }));
        g0.Controls.Add(row);
        g0.SetColumnSpan(row, 2);

        // 建物
        var g1 = Group("建物の形", stack);
        cmbUse = Ui.Combo(Enum.GetValues<BuildingUse>().Select(v => new Item<BuildingUse>(Catalog.Use(v).Name, v)));
        cmbStructure = Ui.Combo(Enum.GetValues<StructureType>().Select(v => new Item<StructureType>(Catalog.Structure(v).Name, v)));
        cmbShape = Ui.Combo(Enum.GetValues<FootprintShape>().Select(v => new Item<FootprintShape>(Catalog.ShapeName(v), v)));
        numWidth = Ui.Num(4, 200, 30, 1, 1);
        numDepth = Ui.Num(4, 200, 18, 1, 1);
        numWing = Ui.Num(0.20m, 0.45m, 0.4m, 2, 0.05m);
        numFloors = Ui.Num(1, 60, 6, 0, 1);
        numH1 = Ui.Num(2.4m, 8, 4.5m, 2, 0.1m);
        numH = Ui.Num(2.4m, 6, 3.8m, 2, 0.1m);
        cmbRoof = Ui.Combo(Enum.GetValues<RoofType>().Select(v => new Item<RoofType>(Catalog.RoofName(v), v)));
        numPitch = Ui.Num(0.5m, 12, 4, 1, 0.5m);
        numWindow = Ui.Num(0, 80, 35, 0, 5);
        numEave = Ui.Num(0, 3, 0.6m, 2, 0.1m);
        numSpan = Ui.Num(1.8m, 15, 6, 2, 0.3m);
        numAzimuth = Ui.Num(0, 359, 180, 0, 15);
        Row(g1, "用途", cmbUse);
        Row(g1, "構造", cmbStructure);
        Row(g1, "平面形状", cmbShape);
        Row(g1, "間口 (m)", numWidth);
        Row(g1, "奥行 (m)", numDepth);
        Row(g1, "翼の太さ (短辺比)", numWing);
        Row(g1, "階数", numFloors);
        Row(g1, "1階の階高 (m)", numH1);
        Row(g1, "基準階の階高 (m)", numH);
        Row(g1, "屋根", cmbRoof);
        Row(g1, "屋根勾配 (寸)", numPitch);
        Row(g1, "窓面積率 (%)", numWindow);
        Row(g1, "庇・バルコニーの出 (m)", numEave);
        Row(g1, "柱スパン (m)", numSpan);
        Row(g1, "正面の方位 (180=南)", numAzimuth);

        // 外皮
        var g2 = Group("外皮の性能 (熱負荷で使用)", stack);
        cmbInsulation = Ui.Combo(Enum.GetValues<InsulationGrade>().Select(v => new Item<InsulationGrade>(Catalog.Insulation(v).Name, v)), 190);
        cmbGlazing = Ui.Combo(Enum.GetValues<GlazingType>().Select(v => new Item<GlazingType>(Catalog.Glazing(v).Name, v)), 190);
        Row(g2, "断熱", cmbInsulation);
        Row(g2, "窓ガラス", cmbGlazing);

        // 敷地
        var g3 = Group("敷地・地点", stack);
        cmbCity = Ui.Combo(new[] { new Item<int>("(手入力・検索結果)", -1) }.Concat(BuiltInClimate.Cities.Select((c, i) => new Item<int>(c.Name, i))));
        numLat = Ui.Num(-66, 66, 35.6812m, 4, 0.01m);
        numLon = Ui.Num(-180, 180, 139.7671m, 4, 0.01m);
        numSiteW = Ui.Num(5, 500, 50, 1, 1);
        numSiteD = Ui.Num(5, 500, 40, 1, 1);
        cmbZ = Ui.Combo(new[] { 1.0, 0.9, 0.8, 0.7 }.Select(z => new Item<double>($"Z = {z:0.0}", z)), 110);
        cmbSoil = Ui.Combo(Enum.GetValues<SoilType>().Select(v => new Item<SoilType>(Catalog.SoilName(v), v)));
        Row(g3, "地点", cmbCity);
        Row(g3, "緯度", numLat);
        Row(g3, "経度", numLon);
        Row(g3, "敷地の東西幅 (m)", numSiteW);
        Row(g3, "敷地の南北幅 (m)", numSiteD);
        Row(g3, "地震地域係数", cmbZ);
        Row(g3, "地盤種別", cmbSoil);
        cmbCity.SelectedIndexChanged += (_, _) =>
        {
            if (loadingUi || cmbCity.Value<int>() < 0) return;
            var c = BuiltInClimate.Cities[cmbCity.Value<int>()];
            loadingUi = true;
            numLat.Set(c.Lat); numLon.Set(c.Lon);
            loadingUi = false;
            prm.LocationName = c.Name;
            climate = BuiltInClimate.ToClimate(c);
            OnLocationChanged();
        };

        // 日時
        var g4 = Group("日時 (3D ビューの太陽と影)", stack);
        dtpDate = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 130, Value = new DateTime(2026, 9, 24), Font = Ui.Font };
        trkTime = new TrackBar { Minimum = 4 * 6, Maximum = 20 * 6, Value = 10 * 6, TickFrequency = 6, Width = 200, SmallChange = 1, LargeChange = 6 };
        lblTime = Ui.Label("");
        btnPlay = Ui.Button("▶ 1日を再生", (_, _) => TogglePlay());
        Row(g4, "日付", dtpDate);
        g4.Controls.Add(trkTime); g4.SetColumnSpan(trkTime, 2);
        g4.Controls.Add(lblTime); g4.SetColumnSpan(lblTime, 2);
        g4.Controls.Add(btnPlay);
        var quick = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        quick.Controls.Add(Ui.Button("冬至", (_, _) => dtpDate.Value = new DateTime(dtpDate.Value.Year, 12, 22)));
        quick.Controls.Add(Ui.Button("夏至", (_, _) => dtpDate.Value = new DateTime(dtpDate.Value.Year, 6, 21)));
        g4.Controls.Add(quick);
        dtpDate.ValueChanged += (_, _) => UpdateSun();
        trkTime.ValueChanged += (_, _) => UpdateSun();

        // 概要
        var g5 = Group("モデルの概要", stack);
        lblInfo = new Label { AutoSize = true, Font = Ui.Font, MaximumSize = new Size(290, 0), Margin = new Padding(3) };
        g5.Controls.Add(lblInfo); g5.SetColumnSpan(lblInfo, 2);

        // 値が変わったら少し待って作り直す (連続入力で何度も計算しないように)
        foreach (var c in new Control[] { cmbUse, cmbStructure, cmbShape, cmbRoof, cmbInsulation, cmbGlazing, cmbZ, cmbSoil })
            ((ComboBox)c).SelectedIndexChanged += (_, _) => ParamChanged();
        foreach (var n in new[] { numWidth, numDepth, numWing, numFloors, numH1, numH, numPitch, numWindow, numEave, numSpan, numAzimuth, numSiteW, numSiteD })
            n.ValueChanged += (_, _) => ParamChanged();
        foreach (var n in new[] { numLat, numLon })
            n.ValueChanged += (_, _) =>
            {
                if (loadingUi) return;
                cmbCity.SelectedIndex = 0;
                prm.LocationName = $"北緯{numLat.Value:0.000} 東経{numLon.Value:0.000}";
                OnLocationChanged();
            };
        return panel;
    }

    static TableLayoutPanel Group(string title, FlowLayoutPanel stack)
    {
        var gb = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Width = 305, Font = new Font("Yu Gothic UI", 9f, FontStyle.Bold), Padding = new Padding(4, 2, 4, 4) };
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Font = Ui.Font };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        gb.Controls.Add(t);
        stack.Controls.Add(gb);
        return t;
    }

    static void Row(TableLayoutPanel t, string label, Control c)
    {
        t.Controls.Add(Ui.Label(label));
        c.Margin = new Padding(2, 3, 2, 2);
        t.Controls.Add(c);
    }

    // ================================================================== パラメーター ⇔ 画面
    void WriteParams()
    {
        loadingUi = true;
        cmbUse.Select(prm.Use); cmbStructure.Select(prm.Structure); cmbShape.Select(prm.Shape); cmbRoof.Select(prm.Roof);
        numWidth.Set(prm.Width); numDepth.Set(prm.Depth); numWing.Set(prm.WingRatio); numFloors.Set(prm.Floors);
        numH1.Set(prm.FirstFloorHeight); numH.Set(prm.FloorHeight); numPitch.Set(prm.RoofPitch); numWindow.Set(prm.WindowRatio * 100);
        numEave.Set(prm.EaveDepth); numSpan.Set(prm.Span); numAzimuth.Set(prm.FrontAzimuth);
        cmbInsulation.Select(prm.Insulation); cmbGlazing.Select(prm.Glazing);
        numLat.Set(prm.Latitude); numLon.Set(prm.Longitude); numSiteW.Set(prm.SiteWidth); numSiteD.Set(prm.SiteDepth);
        cmbZ.Select(prm.SeismicZ); cmbSoil.Select(prm.Soil);
        int city = BuiltInClimate.Cities.ToList().FindIndex(c => c.Name == prm.LocationName);
        cmbCity.SelectedIndex = city + 1;
        loadingUi = false;
    }

    void ReadParams()
    {
        prm.Use = cmbUse.Value<BuildingUse>(); prm.Structure = cmbStructure.Value<StructureType>();
        prm.Shape = cmbShape.Value<FootprintShape>(); prm.Roof = cmbRoof.Value<RoofType>();
        prm.Width = numWidth.D(); prm.Depth = numDepth.D(); prm.WingRatio = numWing.D(); prm.Floors = (int)numFloors.Value;
        prm.FirstFloorHeight = numH1.D(); prm.FloorHeight = numH.D(); prm.RoofPitch = numPitch.D(); prm.WindowRatio = numWindow.D() / 100;
        prm.EaveDepth = numEave.D(); prm.Span = numSpan.D(); prm.FrontAzimuth = numAzimuth.D();
        prm.Insulation = cmbInsulation.Value<InsulationGrade>(); prm.Glazing = cmbGlazing.Value<GlazingType>();
        prm.Latitude = numLat.D(); prm.Longitude = numLon.D(); prm.SiteWidth = numSiteW.D(); prm.SiteDepth = numSiteD.D();
        prm.SeismicZ = cmbZ.Value<double>(); prm.Soil = cmbSoil.Value<SoilType>();
    }

    /// <summary>プリセットを適用しても地点は今のままにする。</summary>
    void CopySiteTo(BuildingParameters p)
    {
        p.Latitude = numLat.D(); p.Longitude = numLon.D(); p.LocationName = prm.LocationName;
        p.SeismicZ = cmbZ.Value<double>(); p.Soil = cmbSoil.Value<SoilType>();
    }

    void ParamChanged()
    {
        if (loadingUi) return;
        regenTimer.Stop();
        regenTimer.Start();
    }

    void OnLocationChanged()
    {
        // 地点が変わったら周辺建物は使えない。気象は内蔵の最寄り値に戻す (取得し直せる)
        if (neighbors.Count > 0) Log($"地点が変わったため周辺建物 {neighbors.Count} 棟を消去しました。");
        neighbors = new();
        ClearRegion();
        // (都市を選んだときは、選んだ都市の内蔵値が設定済み)
        if (cmbCity.SelectedIndex <= 0) climate = BuiltInClimate.Nearest(numLat.D(), numLon.D());
        UpdateClimateGrid();
        ParamChanged();
    }

    // ================================================================== 再生成
    void Regenerate()
    {
        ReadParams();
        model = BuildingGenerator.Generate(prm);
        neighborMesh = SceneBuilder.Neighbors(neighbors, model, out neighborsExcluded);
        var (min, max) = model.Mesh.Bounds();
        double extent = Math.Max(Math.Max(max.X - min.X, max.Y - min.Y), max.Z);
        double groundHalf = Math.Max(Math.Max(prm.SiteWidth, prm.SiteDepth) / 2 + 20, extent * 1.6);
        if (neighbors.Count > 0) groundHalf = Math.Max(groundHalf, neighbors.SelectMany(n => n.Footprint).Max(v => Math.Max(Math.Abs(v.X), Math.Abs(v.Y))) + 10);
        groundMesh = SceneBuilder.Ground(groundHalf, extent > 80 ? 10 : 5, prm);

        bool reframe = lastExtent == 0 || Math.Abs(extent - lastExtent) / lastExtent > 0.25;
        lastExtent = extent;
        shadowResult = null; solarResult = null; thermalResult = null; seismicResult = null;
        elevationCache.Clear();

        Update3D(reframe);
        UpdateSimulationPlaceholders(reframe);
        if (reframe) stageFramed = false;
        RecomputeCost(); // 積算・見積・工程はすぐ終わるので毎回計算し直す
        canvasDrawing.Invalidate();
        UpdateInfo();
        if (model.Notes.Count > 0) SetStatus(string.Join(" ", model.Notes));
        else SetStatus($"モデルを生成しました ({model.Mesh.Tris.Count:#,0} 三角形)。");
    }

    void UpdateInfo()
    {
        var p = model.Params;
        lblInfo.Text =
            $"建築面積 {model.BuildingArea:#,0.0} m²\n延床面積 {model.TotalFloorArea:#,0.0} m²\n" +
            $"軒高 {model.WallTop:0.00} m / 最高高さ {model.MaxHeight:0.00} m\n" +
            $"外壁 {model.WallArea:#,0} m² (うち窓 {model.WindowArea:#,0} m² = {model.WindowToWallRatio:P0})\n" +
            $"建ぺい率 {model.BuildingArea / (p.SiteWidth * p.SiteDepth):P0} / 容積率 {model.TotalFloorArea / (p.SiteWidth * p.SiteDepth):P0}\n" +
            $"三角形 {model.Mesh.Tris.Count:#,0} / 外皮区画 {model.Cells.Count:#,0}\n" +
            $"気象: {climate.Source}\n周辺建物: {neighbors.Count - neighborsExcluded} 棟" + (neighborsExcluded > 0 ? $" (計画地と重なる {neighborsExcluded} 棟を除外)" : "");
    }

    void SetStatus(string s) => stStatus.Text = s;

    void Log(string s)
    {
        if (txtLog == null) return;
        txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {s}{Environment.NewLine}");
        SetStatus(s);
    }

    // ================================================================== 太陽・アニメーション
    DateTime CurrentTime => dtpDate.Value.Date.AddMinutes(trkTime.Value * 10);

    void UpdateSun()
    {
        var s = SunPosition.Compute(CurrentTime, numLat.D(), numLon.D());
        lblTime.Text = $"{CurrentTime:H:mm}  太陽高度 {s.AltitudeDeg:0.0}°  方位 {s.AzimuthDeg:0.0}°" + (s.AboveHorizon ? "" : " (夜)");
        view3D.Options.SunDirection = s.Direction;
        view3D.Redraw();
    }

    void TogglePlay()
    {
        if (playTimer.Enabled) { playTimer.Stop(); btnPlay.Text = "▶ 1日を再生"; return; }
        var rs = SunPosition.SunriseSunset(dtpDate.Value, numLat.D(), numLon.D());
        if (rs != null) trkTime.Value = Math.Clamp((int)Math.Ceiling(rs.Value.Sunrise * 6), trkTime.Minimum, trkTime.Maximum);
        tabs.SelectedIndex = 0;
        playTimer.Start();
        btnPlay.Text = "■ 停止";
    }

    void StepAnimation()
    {
        var rs = SunPosition.SunriseSunset(dtpDate.Value, numLat.D(), numLon.D());
        int end = rs == null ? trkTime.Maximum : Math.Min(trkTime.Maximum, (int)(rs.Value.Sunset * 6));
        if (trkTime.Value + 1 > end) { TogglePlay(); return; }
        trkTime.Value += 1;
    }

    // ================================================================== ファイル
    void OpenParams()
    {
        using var d = new OpenFileDialog { Filter = "建物パラメーター (*.bsim.json)|*.bsim.json|JSON (*.json)|*.json", InitialDirectory = Ui.OutputDir };
        if (d.ShowDialog() != DialogResult.OK) return;
        try
        {
            var f = ProjectFile.FromJson(File.ReadAllText(d.FileName));
            prm = f.Parameters;
            estSettings = f.Estimate;
            priceOverrides = f.UnitPriceOverrides;
            schedSettings = f.Schedule;
            progress = f.Progress;
            currentFile = d.FileName;
            climate = BuiltInClimate.Nearest(prm.Latitude, prm.Longitude);
            neighbors = new();
            WriteParams();
            WriteCostSettings();
            Regenerate();
            UpdateClimateGrid();
            SetStatus($"読み込みました: {d.FileName}");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "読み込みエラー", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void SaveParams()
    {
        ReadParams();
        var path = Ui.SaveDialog("建物パラメーター (*.bsim.json)|*.bsim.json", Path.GetFileName(currentFile ?? "building.bsim.json"));
        if (path == null) return;
        // 建物のパラメーターに加えて、単価の上書き・諸経費率・工程の条件・実績進捗も保存する
        File.WriteAllText(path, new ProjectFile
        {
            Parameters = prm, Estimate = estSettings, UnitPriceOverrides = priceOverrides, Schedule = schedSettings, Progress = progress,
        }.ToJson());
        currentFile = path;
        SetStatus($"保存しました: {path}");
    }

    static void OpenFolder(string dir) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        playTimer.Stop();
        client.Dispose();
        base.OnFormClosed(e);
    }
}
