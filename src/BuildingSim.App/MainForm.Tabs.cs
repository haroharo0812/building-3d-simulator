using BuildingSim.App.Controls;
using BuildingSim.Core.Export;
using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;
using BuildingSim.Core.Rendering;
using BuildingSim.Core.Simulation;

namespace BuildingSim.App;

public sealed partial class MainForm
{
    // 3D
    ViewportControl view3D = null!;
    ComboBox cmbMode = null!, cmbProj = null!;
    CheckBox chkShadow = null!, chkNb3D = null!, chkHQ = null!;
    // 図面
    DrawingCanvas canvasDrawing = null!;
    ComboBox cmbSheet = null!;
    // 日影
    DrawingCanvas canvasShadow = null!;
    ComboBox cmbShadowDay = null!, cmbPlane = null!, cmbStep = null!, cmbLimit = null!;
    CheckBox chkTrueSolar = null!, chkShadowNb = null!;
    Button btnRunShadow = null!;
    // 日射
    ViewportControl viewSolar = null!;
    ComboBox cmbPeriod = null!;
    CheckBox chkMeasured = null!, chkSolarNb = null!;
    Button btnRunSolar = null!;
    ProgressBar prgSolar = null!;
    ListView lvSolar = null!;
    Label lblSolar = null!;
    // 熱負荷
    DrawingCanvas canvasThermal = null!;
    NumericUpDown numHeatSet = null!, numCoolSet = null!, numAch = null!;
    Button btnRunThermal = null!;
    ListView lvThermal = null!;
    // 地震
    ViewportControl viewSeis = null!;
    DrawingCanvas canvasSeis = null!;
    ComboBox cmbC0 = null!, cmbDir = null!;
    NumericUpDown numStiff = null!, numExag = null!;
    DataGridView gridSeis = null!;
    // 公開情報
    TextBox txtAddress = null!, txtLog = null!;
    ListBox lstResults = null!;
    NumericUpDown numYear = null!, numRadius = null!;
    DataGridView gridClimate = null!;
    Label lblSite = null!;
    Button btnFetchAll = null!;

    void BuildTabs()
    {
        tabs.TabPages.Add(Build3DTab());
        tabs.TabPages.Add(BuildDrawingTab());
        tabs.TabPages.Add(BuildShadowTab());
        tabs.TabPages.Add(BuildSolarTab());
        tabs.TabPages.Add(BuildThermalTab());
        tabs.TabPages.Add(BuildSeismicTab());
        tabs.TabPages.Add(BuildQuantityTab());
        tabs.TabPages.Add(BuildEstimateTab());
        tabs.TabPages.Add(BuildRegionTab());
        tabs.TabPages.Add(BuildScheduleTab());
        tabs.TabPages.Add(BuildPublicTab());
        tabs.TabPages.Add(BuildGuideTab());
    }

    static TabPage Page(string title) => new(title) { BackColor = Color.White, Padding = new Padding(0) };

    // ================================================================== 3D モデル
    TabPage Build3DTab()
    {
        var page = Page("3D モデル");
        view3D = new ViewportControl { Dock = DockStyle.Fill, EmptyMessage = "モデルがありません" };
        view3D.Options.ShadowResolution = 2048;
        view3D.Rendered += (_, _) => stRender.Text = $"描画 {view3D.LastRenderMs:0} ms";
        view3D.Overlay = (g, r) =>
        {
            var s = SunPosition.Compute(CurrentTime, prm.Latitude, prm.Longitude);
            Drawings.InfoBox(g, r, new[]
            {
                $"{prm.LocationName}  {CurrentTime:yyyy/M/d H:mm}",
                s.AboveHorizon ? $"太陽高度 {s.AltitudeDeg:0.0}°  方位 {s.AzimuthDeg:0.0}°" : "太陽は地平線の下 (夜)",
                $"{Catalog.Use(prm.Use).Name} {Catalog.Structure(prm.Structure).Name} 地上{prm.Floors}階  高さ {model?.MaxHeight:0.0} m",
            });
            Drawings.Compass(g, r, view3D.Camera);
            g.DrawString("左ドラッグ: 回転 / 右ドラッグ: 移動 / ホイール: 拡大縮小 / ダブルクリック: 全体", Ui.Font, Brushes.DimGray, r.X + 10, r.Bottom - 22);
        };

        cmbMode = Ui.Combo(new[]
        {
            new Item<RenderMode>("陰影 + 線 (CAD風)", RenderMode.ShadedWithEdges),
            new Item<RenderMode>("陰影のみ", RenderMode.Shaded),
            new Item<RenderMode>("ワイヤーフレーム", RenderMode.Wireframe),
            new Item<RenderMode>("X 線 (透過)", RenderMode.XRay),
        }, 150);
        cmbProj = Ui.Combo("透視投影", "平行投影");
        chkShadow = new CheckBox { Text = "影", Checked = true, AutoSize = true };
        chkNb3D = new CheckBox { Text = "周辺建物", Checked = true, AutoSize = true };
        chkHQ = new CheckBox { Text = "高画質 (2倍描画)", AutoSize = true };
        cmbMode.SelectedIndexChanged += (_, _) => { view3D.Options.Mode = cmbMode.Value<RenderMode>(); view3D.Redraw(); };
        cmbProj.SelectedIndexChanged += (_, _) => { view3D.Camera.Orthographic = cmbProj.SelectedIndex == 1; view3D.Redraw(); };
        chkShadow.CheckedChanged += (_, _) => { view3D.Options.Shadows = chkShadow.Checked; view3D.Redraw(); };
        chkNb3D.CheckedChanged += (_, _) => Update3D(false);
        chkHQ.CheckedChanged += (_, _) => { view3D.Options.Supersample = chkHQ.Checked ? 2 : 1; view3D.Redraw(); };

        var bar = Ui.Bar(Ui.Label("表示"), cmbMode, cmbProj, chkShadow, chkNb3D, chkHQ, Ui.Label("  視点"));
        foreach (var v in new[] { "南東", "南西", "北東", "北西", "真上", "鳥瞰", "人の目線" })
            bar.Controls.Add(Ui.Button(v, (_, _) => view3D.SetView(v)));
        bar.Controls.Add(Ui.Button("画像を保存...", (_, _) => SaveViewportPng(view3D, "3dモデル")));
        page.Controls.Add(view3D);
        page.Controls.Add(bar);
        return page;
    }

    void Update3D(bool reframe)
    {
        var scene = SceneBuilder.Compose(model.Mesh, chkNb3D.Checked ? neighborMesh : null, groundMesh);
        if (reframe)
        {
            view3D.SetScene(scene, false);
            view3D.SetView("南東");
        }
        else view3D.SetScene(scene, false);
        UpdateSun();
    }

    // ================================================================== 図面
    TabPage BuildDrawingTab()
    {
        var page = Page("図面 (平面・立面)");
        canvasDrawing = new DrawingCanvas { Dock = DockStyle.Fill };
        cmbSheet = Ui.Combo(new[]
        {
            new Item<double>("配置図・1階平面図", -1),
            new Item<double>("正面 立面図", 0),
            new Item<double>("右側面 立面図", 90),
            new Item<double>("背面 立面図", 180),
            new Item<double>("左側面 立面図", 270),
        }, 170);
        var chkNb = new CheckBox { Text = "周辺建物を表示", Checked = true, AutoSize = true };
        cmbSheet.SelectedIndexChanged += (_, _) => canvasDrawing.Invalidate();
        chkNb.CheckedChanged += (_, _) => canvasDrawing.Invalidate();
        canvasDrawing.Painter = (g, r) =>
        {
            if (model == null) return;
            double rel = cmbSheet.Value<double>();
            if (rel < 0) { Drawings.PaintPlan(g, r, model, neighbors, chkNb.Checked); return; }
            if (!elevationCache.TryGetValue(rel, out var e))
            {
                var cam = Exporters.ElevationCamera(model, rel);
                e = (SoftwareRenderer.VisibleEdges(model.Mesh, cam), cam);
                elevationCache[rel] = e;
            }
            Drawings.PaintElevation(g, r, model, e.Segs, e.Cam, cmbSheet.Text.Split(' ')[0], rel);
        };
        var bar = Ui.Bar(Ui.Label("図面"), cmbSheet, chkNb,
            Ui.Button("画像を保存...", (_, _) => SaveCanvasPng(canvasDrawing, "図面")),
            Ui.Button("DXF で書き出し...", (_, _) => ExportDxf()),
            Ui.Label("  DXF には配置図と 4 面の立面図がまとめて入ります (単位 mm)。"));
        page.Controls.Add(canvasDrawing);
        page.Controls.Add(bar);
        return page;
    }

    // ================================================================== 日影図
    TabPage BuildShadowTab()
    {
        var page = Page("日影図");
        canvasShadow = new DrawingCanvas { Dock = DockStyle.Fill };
        cmbShadowDay = Ui.Combo("冬至 (12/22)", "夏至 (6/21)", "春分 (3/20)", "左で選んだ日付");
        cmbPlane = Ui.Combo(new[] { 1.5, 4.0, 6.5 }.Select(h => new Item<double>($"測定面 GL+{h:0.0}m", h)), 140);
        cmbPlane.SelectedIndex = 1;
        cmbStep = Ui.Combo(new[] { 5, 10, 15, 30 }.Select(s => new Item<int>($"{s}分刻み", s)), 90);
        cmbStep.SelectedIndex = 1;
        cmbLimit = Ui.Combo(new[] { (3.0, 2.0), (4.0, 2.5), (5.0, 3.0) }.Select(l => new Item<(double, double)>($"規制 {l.Item1:0}h / {l.Item2:0.#}h", l)), 130);
        cmbLimit.SelectedIndex = 1;
        chkTrueSolar = new CheckBox { Text = "真太陽時 8〜16時", Checked = true, AutoSize = true };
        chkShadowNb = new CheckBox { Text = "周辺建物の影も含める", AutoSize = true };
        btnRunShadow = Ui.Button("日影を計算", async (_, _) => await RunShadowAsync());
        canvasShadow.Painter = (g, r) =>
        {
            if (shadowResult != null) Drawings.PaintShadow(g, r, model, shadowResult, neighbors);
            else Placeholder(g, r, "［日影を計算］を押すと、冬至日などの時刻日影線・等時間日影線を描きます。\n測定面の高さ・規制値 (5〜10m / 10m超) を選んで比べてみてください。");
        };
        var bar = Ui.Bar(cmbShadowDay, cmbPlane, cmbStep, cmbLimit, chkTrueSolar, chkShadowNb, btnRunShadow,
            Ui.Button("画像を保存...", (_, _) => SaveCanvasPng(canvasShadow, "日影図")),
            Ui.Button("CSV...", (_, _) => ExportShadowCsv()));
        page.Controls.Add(canvasShadow);
        page.Controls.Add(bar);
        return page;
    }

    // ================================================================== 日射
    TabPage BuildSolarTab()
    {
        var page = Page("日射シミュレーション");
        viewSolar = new ViewportControl { Dock = DockStyle.Fill, EmptyMessage = "［日射を計算］を押すと、外壁・屋根が受ける日射量を色で表示します。" };
        viewSolar.Options.Shadows = false;
        viewSolar.Options.FlatColors = true;
        viewSolar.Overlay = (g, r) =>
        {
            if (solarResult == null) return;
            Drawings.InfoBox(g, r, new[] { $"日射量 {solarResult.Description}", solarResult.SkyModel, $"太陽位置 {solarResult.SunPositions} 通り / 計算 {solarResult.ElapsedMs / 1000:0.0} 秒" });
            Drawings.HeatLegend(g, r, solarResult.Min, solarResult.Max, "kWh/m²", "受ける日射量 (期間合計)");
            Drawings.Compass(g, r, viewSolar.Camera);
        };
        cmbPeriod = Ui.Combo(new[]
        {
            new Item<SolarPeriod>("年間", SolarPeriod.Annual),
            new Item<SolarPeriod>("夏至の1日", SolarPeriod.SummerSolstice),
            new Item<SolarPeriod>("冬至の1日", SolarPeriod.WinterSolstice),
            new Item<SolarPeriod>("春分の1日", SolarPeriod.Equinox),
            new Item<SolarPeriod>("左で選んだ日付", SolarPeriod.Day),
        }, 130);
        chkMeasured = new CheckBox { Text = "気象データの日射量で補正", Checked = true, AutoSize = true };
        chkSolarNb = new CheckBox { Text = "周辺建物の影を考慮", Checked = true, AutoSize = true };
        btnRunSolar = Ui.Button("日射を計算", async (_, _) => await RunSolarAsync());
        prgSolar = new ProgressBar { Width = 140, Height = 18, Margin = new Padding(4, 8, 4, 4) };
        var bar = Ui.Bar(Ui.Label("期間"), cmbPeriod, chkMeasured, chkSolarNb, btnRunSolar, prgSolar,
            Ui.Button("画像を保存...", (_, _) => SaveViewportPng(viewSolar, "日射")),
            Ui.Button("CSV...", (_, _) => ExportSolarCsv()));
        foreach (var v in new[] { "南東", "南西", "北東", "北西", "真上" })
            bar.Controls.Add(Ui.Button(v, (_, _) => viewSolar.SetView(v), 48));

        var side = new Panel { Dock = DockStyle.Right, Width = 360, Padding = new Padding(6) };
        lvSolar = Ui.List(("方位", 70), ("面積 m²", 80), ("平均 kWh/m²", 90), ("合計 MWh", 80));
        lvSolar.Dock = DockStyle.Fill;
        lblSolar = new Label { Dock = DockStyle.Bottom, Height = 170, Font = Ui.Font, Text = "" };
        side.Controls.Add(lvSolar);
        side.Controls.Add(lblSolar);
        side.Controls.Add(new Label { Dock = DockStyle.Top, Height = 24, Text = "方位別の集計", Font = Drawings.Bold });
        page.Controls.Add(viewSolar);
        page.Controls.Add(side);
        page.Controls.Add(bar);
        return page;
    }

    // ================================================================== 熱負荷
    TabPage BuildThermalTab()
    {
        var page = Page("熱負荷");
        canvasThermal = new DrawingCanvas { Dock = DockStyle.Fill };
        canvasThermal.Painter = (g, r) =>
        {
            if (thermalResult != null) Drawings.PaintThermal(g, r, model, thermalResult);
            else Placeholder(g, r, "［熱負荷を計算］を押すと、月別の暖房・冷房負荷を簡易計算します。\n左の「断熱」「窓ガラス」や窓面積率・方位を変えて比べてみてください。\n(年間の日射計算を内部で行うので、低スペックPCでは数秒〜十数秒かかります)");
        };
        numHeatSet = Ui.Num(10, 26, 20, 0, 1, 60);
        numCoolSet = Ui.Num(22, 30, 26, 0, 1, 60);
        numAch = Ui.Num(0, 5, 0, 1, 0.1m, 60);
        btnRunThermal = Ui.Button("熱負荷を計算", async (_, _) => await RunThermalAsync());
        var bar = Ui.Bar(Ui.Label("暖房設定 ℃"), numHeatSet, Ui.Label("冷房設定 ℃"), numCoolSet, Ui.Label("換気回数 (0=用途の既定)"), numAch,
            btnRunThermal, Ui.Button("画像を保存...", (_, _) => SaveCanvasPng(canvasThermal, "熱負荷")), Ui.Button("CSV...", (_, _) => ExportThermalCsv()));
        lvThermal = Ui.List(("項目", 170), ("U 値", 60), ("面積 m²", 80), ("UA W/K", 80));
        lvThermal.Dock = DockStyle.Right;
        lvThermal.Width = 400;
        page.Controls.Add(canvasThermal);
        page.Controls.Add(lvThermal);
        page.Controls.Add(bar);
        return page;
    }

    // ================================================================== 地震
    TabPage BuildSeismicTab()
    {
        var page = Page("地震 (構造)");
        viewSeis = new ViewportControl { Dock = DockStyle.Fill, EmptyMessage = "［地震力を計算］を押すと変形図を表示します。" };
        viewSeis.Options.Shadows = false;
        viewSeis.Options.FlatColors = true;
        viewSeis.Overlay = (g, r) =>
        {
            if (seismicResult == null) return;
            Drawings.InfoBox(g, r, new[] { $"変形図 (変位を {SeisScale():0} 倍に誇張)", $"頂部変位 {seismicResult.TopDisplacementMm:0.0} mm", "色 = 層間変形角 (赤ほど 1/200 に近い)" });
            Drawings.HeatLegend(g, r, 0, 1.0 / 200 * 1000, "‰ (1/1000 rad)", "層間変形角");
        };
        canvasSeis = new DrawingCanvas { Dock = DockStyle.Fill };
        canvasSeis.Painter = (g, r) =>
        {
            if (seismicResult != null) Drawings.PaintSeismic(g, r, seismicResult);
            else Placeholder(g, r, "静的な地震力 (Ai 分布) と層間変形角を計算します。\n建物の重さ・剛さは構造種別ごとの目安値です。");
        };
        gridSeis = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, Font = Ui.Font,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White,
        };
        cmbC0 = Ui.Combo(new[] { new Item<double>("C0 = 0.2 (中地震・一次設計)", 0.2), new Item<double>("C0 = 1.0 (大地震・保有耐力の目安)", 1.0) }, 230);
        cmbDir = Ui.Combo(new[] { new Item<bool>("間口方向に揺らす", true), new Item<bool>("奥行方向に揺らす", false) }, 140);
        numStiff = Ui.Num(0.2m, 5, 1, 1, 0.1m, 60);
        numExag = Ui.Num(0, 2000, 0, 0, 10, 70);
        var bar = Ui.Bar(cmbC0, cmbDir, Ui.Label("剛性の倍率"), numStiff, Ui.Label("変形の誇張 (0=自動)"), numExag,
            Ui.Button("地震力を計算", (_, _) => RunSeismic()),
            Ui.Button("変形図を保存...", (_, _) => SaveViewportPng(viewSeis, "地震変形図")),
            Ui.Button("グラフを保存...", (_, _) => SaveCanvasPng(canvasSeis, "地震層せん断力")),
            Ui.Button("CSV...", (_, _) => ExportSeismicCsv()));

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 66));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 34));
        layout.Controls.Add(viewSeis, 0, 0);
        layout.Controls.Add(canvasSeis, 1, 0);
        layout.Controls.Add(gridSeis, 0, 1);
        layout.SetColumnSpan(gridSeis, 2);
        page.Controls.Add(layout);
        page.Controls.Add(bar);
        return page;
    }

    // ================================================================== 公開情報
    TabPage BuildPublicTab()
    {
        var page = Page("公開情報の取得");
        txtAddress = new TextBox { Width = 260, Font = Ui.Font, PlaceholderText = "例: 大阪府大阪市北区梅田" };
        txtAddress.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await SearchAddressAsync(); } };
        numYear = Ui.Num(1990, DateTime.Today.Year - 1, DateTime.Today.Year - 1, 0, 1, 70);
        numRadius = Ui.Num(30, 500, 150, 0, 10, 70);
        btnFetchAll = Ui.Button("この地点の情報をまとめて取得", async (_, _) => await FetchAllAsync());
        var bar1 = Ui.Bar(Ui.Label("住所・地名"), txtAddress, Ui.Button("検索 (国土地理院)", async (_, _) => await SearchAddressAsync()),
            Ui.Button("選んだ候補を地点にする", (_, _) => UseSelectedResult()),
            Ui.Button("地域情報を収集 (見積の別紙を作る)", async (_, _) => await CollectRegionAsync()));
        var bar2 = Ui.Bar(Ui.Label("気象の年"), numYear, Ui.Label("周辺建物の半径 m"), numRadius,
            Ui.Button("標高", async (_, _) => await FetchElevationAsync()),
            Ui.Button("気象 (Open-Meteo)", async (_, _) => await FetchClimateAsync()),
            Ui.Button("周辺建物 (OpenStreetMap)", async (_, _) => await FetchNeighborsAsync()),
            btnFetchAll,
            Ui.Button("周辺建物を消す", (_, _) => { neighbors = new(); Regenerate(); Log("周辺建物を消去しました。"); }),
            Ui.Button("内蔵の気象値に戻す", (_, _) => { climate = BuiltInClimate.Nearest(numLat.D(), numLon.D()); UpdateClimateGrid(); UpdateInfo(); }));

        lstResults = new ListBox { Dock = DockStyle.Fill, Font = Ui.Font, IntegralHeight = false };
        lstResults.DoubleClick += (_, _) => UseSelectedResult();
        lblSite = new Label { Dock = DockStyle.Top, Height = 58, Font = Ui.Font, Padding = new Padding(4) };
        gridClimate = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, Font = Ui.Font,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White,
        };
        txtLog = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9f), BackColor = Color.FromArgb(0xFB, 0xFB, 0xF8) };
        var links = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(4) };
        links.Controls.Add(Ui.Label("出典・ライセンス:"));
        foreach (var (text, url) in new[]
        {
            ("国土地理院 (住所検索・標高)", "https://maps.gsi.go.jp/development/elevation_s.html"),
            ("Open-Meteo 過去気象 API (CC BY 4.0)", "https://open-meteo.com/en/docs/historical-weather-api"),
            ("© OpenStreetMap contributors (ODbL)", "https://www.openstreetmap.org/copyright"),
            ("気象庁 平年値 (内蔵の概略値の元)", "https://www.data.jma.go.jp/stats/etrn/"),
        })
        {
            var ll = new LinkLabel { Text = text, AutoSize = true, Font = Ui.Font, Margin = new Padding(6, 7, 6, 3) };
            ll.LinkClicked += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            links.Controls.Add(ll);
        }

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(4) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        layout.Controls.Add(Titled("住所検索の結果 (ダブルクリックで地点にする)", lstResults), 0, 0);
        // Dock は「後から追加したものが先に外側へ」配置されるので、Fill → 出典 → 見出し の順に追加する
        var climatePanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(3) };
        climatePanel.Controls.Add(gridClimate);
        climatePanel.Controls.Add(lblSite);
        climatePanel.Controls.Add(new Label { Text = "月別の気象データ (熱負荷・日射の補正に使用)", Dock = DockStyle.Top, Height = 24, Font = Drawings.Bold });
        layout.Controls.Add(climatePanel, 1, 0);
        layout.SetRowSpan(climatePanel, 2);
        layout.Controls.Add(Titled("取得ログ (URL・キャッシュ利用状況)", txtLog), 0, 1);

        page.Controls.Add(layout);
        page.Controls.Add(links);
        page.Controls.Add(bar2);
        page.Controls.Add(bar1);
        UpdateClimateGrid();
        return page;
    }

    static Panel Titled(string title, Control inner)
    {
        var p = new Panel { Dock = DockStyle.Fill, Padding = new Padding(3) };
        inner.Dock = DockStyle.Fill;
        p.Controls.Add(inner);
        p.Controls.Add(new Label { Text = title, Dock = DockStyle.Top, Height = 24, Font = Drawings.Bold });
        return p;
    }

    void UpdateClimateGrid()
    {
        if (gridClimate == null) return;
        gridClimate.Columns.Clear();
        gridClimate.Rows.Clear();
        foreach (var h in new[] { "月", "平均気温 ℃", "日射 kWh/m²/日", "平均風速 m/s", "降水量 mm" }) gridClimate.Columns.Add(h, h);
        string F(double v, string fmt) => double.IsNaN(v) ? "—" : v.ToString(fmt);
        for (int m = 0; m < 12; m++)
            gridClimate.Rows.Add($"{m + 1}月", F(climate.MeanTemp[m], "0.0"), F(climate.GhiKWhPerDay[m], "0.00"), F(climate.WindMs[m], "0.0"), F(climate.PrecipMm[m], "0"));
        gridClimate.Rows.Add("年", F(climate.MeanTemp.Average(), "0.0"), F(climate.GhiKWhPerDay.Average(), "0.00"), F(climate.WindMs.Average(), "0.0"), F(climate.PrecipMm.Sum(), "0"));
        lblSite.Text = $"出典: {climate.Source}\n期間: {climate.Period}   地点: 北緯 {climate.Latitude:0.000} 東経 {climate.Longitude:0.000}";
    }

    // ================================================================== 解説
    TabPage BuildGuideTab()
    {
        var page = Page("解説");
        var box = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Yu Gothic UI", 10f),
            BackColor = Color.White, BorderStyle = BorderStyle.None, Text = GuideText.Text.Replace("\n", Environment.NewLine),
        };
        box.Enter += (_, _) => BeginInvoke(() => box.Select(0, 0)); // フォーカス時に全選択されないように
        page.Padding = new Padding(16, 10, 10, 10);
        page.Controls.Add(box);
        return page;
    }

    // ================================================================== 共通
    void UpdateSimulationPlaceholders(bool reframe)
    {
        viewSolar.SetScene(null, false);
        viewSeis.SetScene(null, false);
        lvSolar.Items.Clear();
        lblSolar.Text = "";
        lvThermal.Items.Clear();
        gridSeis.Columns.Clear();
        canvasShadow.Invalidate();
        canvasThermal.Invalidate();
        canvasSeis.Invalidate();
        if (reframe) solarFramed = seisFramed = false;
    }

    bool solarFramed, seisFramed;

    static void Placeholder(Graphics g, Rectangle r, string text)
    {
        TextRenderer.DrawText(g, text, new Font("Yu Gothic UI", 11f), r, Color.DimGray,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }
}
