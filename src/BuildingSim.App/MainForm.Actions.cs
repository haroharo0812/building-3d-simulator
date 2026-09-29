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
    // ================================================================== 日影
    async Task RunShadowAsync()
    {
        var o = new ShadowStudyOptions
        {
            Date = cmbShadowDay.SelectedIndex switch
            {
                0 => new DateTime(dtpDate.Value.Year, 12, 22),
                1 => new DateTime(dtpDate.Value.Year, 6, 21),
                2 => new DateTime(dtpDate.Value.Year, 3, 20),
                _ => dtpDate.Value.Date,
            },
            PlaneHeight = cmbPlane.Value<double>(),
            StepMinutes = cmbStep.Value<int>(),
            TrueSolarTime = chkTrueSolar.Checked,
            Limit = cmbLimit.Value<(double, double)>(),
        };
        var m = model;
        var extra = chkShadowNb.Checked ? neighborMesh.Tris.ToList() : null;
        btnRunShadow.Enabled = false;
        SetStatus("日影を計算しています…");
        try
        {
            shadowResult = await Task.Run(() => ShadowStudy.Run(m, o, extra));
            canvasShadow.Invalidate();
            SetStatus($"日影の計算が終わりました ({shadowResult.ElapsedMs:0} ms)。5〜10m: 最大 {shadowResult.MaxHoursNear:0.0} 時間 / 10m超: 最大 {shadowResult.MaxHoursFar:0.0} 時間");
        }
        finally { btnRunShadow.Enabled = true; }
    }

    // ================================================================== 日射
    async Task RunSolarAsync()
    {
        var o = new SolarStudyOptions
        {
            Period = cmbPeriod.Value<SolarPeriod>(),
            Date = dtpDate.Value.Date,
            Climate = chkMeasured.Checked ? climate : null,
        };
        var m = model;
        var extra = chkSolarNb.Checked ? neighborMesh.Tris.ToList() : null;
        btnRunSolar.Enabled = false;
        prgSolar.Value = 0;
        SetStatus("日射を計算しています…");
        try
        {
            var prog = new Progress<double>(v => prgSolar.Value = (int)Math.Round(v * 100));
            solarResult = await Task.Run(() => SolarStudy.Run(m, o, extra, prog));
            ShowSolar(chkSolarNb.Checked);
            SetStatus($"日射の計算が終わりました ({solarResult.ElapsedMs / 1000:0.0} 秒、太陽位置 {solarResult.SunPositions} 通り)。");
        }
        finally { btnRunSolar.Enabled = true; }
    }

    void ShowSolar(bool withNeighbors)
    {
        var r = solarResult!;
        double min = r.Min, max = Math.Max(r.Max, min + 1e-6);
        viewSolar.Options.ColorOverride = t =>
        {
            if (t.CellId >= 0 && t.Kind is SurfaceKind.Wall or SurfaceKind.Window or SurfaceKind.Roof)
            {
                uint c = ColorMaps.Heat((r.CellKWhPerM2[t.CellId] - min) / (max - min));
                return t.Kind == SurfaceKind.Window ? SoftwareRenderer.Mix(c, 0xFF203040, 0.25) : c;
            }
            return t.Kind is SurfaceKind.Eave or SurfaceKind.Slab ? 0xFFE0E0E0 : null;
        };
        viewSolar.SetScene(SceneBuilder.Compose(model.Mesh, withNeighbors ? neighborMesh : null, groundMesh), false);
        if (!solarFramed) { viewSolar.SetView("南東"); solarFramed = true; }

        lvSolar.Items.Clear();
        foreach (var (ori, area, avg, total) in r.ByOrientation(model.Cells))
            lvSolar.Items.Add(new ListViewItem(new[] { ori, $"{area:#,0}", $"{avg:#,0.0}", $"{total / 1000:#,0.0}" }));
        var best = r.ByOrientation(model.Cells).Where(x => x.Orientation != "屋根").MaxBy(x => x.AvgKWh);
        lblSolar.Text =
            $"期間: {r.Description}\n空のモデル: {r.SkyModel}\n\n" +
            $"最大 {r.Max:#,0.0} / 最小 {r.Min:#,0.0} kWh/m²\n" +
            $"外壁で一番日射が多い方位: {best.Orientation}\n\n" +
            "・影の判定は太陽ごとのシャドウマップ (深度画像)\n・散乱日射は空が全部見えると仮定\n・地面の反射率 0.2";
    }

    // ================================================================== 熱負荷
    async Task RunThermalAsync()
    {
        var m = model;
        var clim = climate;
        var opt = new ThermalOptions { HeatingSetpoint = numHeatSet.D(), CoolingSetpoint = numCoolSet.D(), AirChanges = numAch.D() };
        var reuse = solarResult is { IsAnnual: true } ? solarResult : null;
        var extra = chkSolarNb.Checked ? neighborMesh.Tris.ToList() : null;
        btnRunThermal.Enabled = false;
        SetStatus("熱負荷を計算しています (年間の日射を計算中)…");
        try
        {
            thermalResult = await Task.Run(() =>
            {
                var solar = reuse ?? SolarStudy.Run(m, new SolarStudyOptions { Period = SolarPeriod.Annual, Climate = clim, ShadowResolution = 384 }, extra);
                return ThermalLoad.Run(m, clim, solar, opt);
            });
            canvasThermal.Invalidate();
            var t = thermalResult;
            lvThermal.Items.Clear();
            foreach (var e in t.Envelope)
                lvThermal.Items.Add(new ListViewItem(new[] { e.Name, $"{e.U:0.00}", $"{e.Area:#,0.0}", $"{e.Ua:#,0.0}" }));
            void Add(string k, string v) => lvThermal.Items.Add(new ListViewItem(new[] { k, "", "", v }) { ForeColor = Color.DarkSlateBlue });
            Add("貫流の合計 ΣUA", $"{t.Htr:#,0.0}");
            Add("換気の熱損失係数", $"{t.Hve:#,0.0}");
            Add("UA値 (W/m²K)", $"{t.UaValue:0.00}");
            Add("時定数 (時間)", $"{t.TimeConstantHours:0}");
            Add("年間暖房 (kWh)", $"{t.AnnualHeating:#,0}");
            Add("年間冷房 (kWh)", $"{t.AnnualCooling:#,0}");
            Add("床面積あたり暖房", $"{t.HeatingPerM2:0.0}");
            Add("床面積あたり冷房", $"{t.CoolingPerM2:0.0}");
            Add("年間の日射取得 (kWh)", $"{t.SolarGainKWh.Sum():#,0}");
            Add("年間の内部発熱 (kWh)", $"{t.InternalGainKWh.Sum():#,0}");
            SetStatus($"熱負荷の計算が終わりました。UA値 {t.UaValue:0.00} W/m²K / 暖房 {t.AnnualHeating:#,0} kWh / 冷房 {t.AnnualCooling:#,0} kWh");
        }
        finally { btnRunThermal.Enabled = true; }
    }

    // ================================================================== 地震
    void RunSeismic()
    {
        bool along = cmbDir.Value<bool>();
        seismicResult = SeismicAnalysis.Run(model, new SeismicOptions { C0 = cmbC0.Value<double>(), StiffnessScale = numStiff.D(), AlongWidth = along });
        var r = seismicResult;
        var deformed = SeismicAnalysis.DeformedMesh(model, r, SeisScale(), along);
        viewSeis.Options.ColorOverride = t =>
        {
            if (t.Kind == SurfaceKind.Ground) return null;
            double zc = (t.A.Z + t.B.Z + t.C.Z) / 3 - 0.01;
            var st = r.Stories.LastOrDefault(s => s.Level <= zc) ?? r.Stories[0];
            uint c = ColorMaps.Heat(st.DriftAngle / (1.0 / 200));
            return t.Kind == SurfaceKind.Window ? SoftwareRenderer.Mix(c, 0xFF203040, 0.25) : c;
        };
        viewSeis.SetScene(SceneBuilder.Compose(deformed, null, groundMesh), false);
        if (!seisFramed)
        {
            viewSeis.SetView("南東");
            viewSeis.Camera.Yaw = (prm.FrontAzimuth + 30) % 360; // 揺れの方向が見やすいよう正面寄りから
            seisFramed = true;
        }
        canvasSeis.Invalidate();

        gridSeis.Columns.Clear();
        foreach (var h in new[] { "階", "床高さ m", "階高 m", "重量 W kN", "ΣW kN", "αi", "Ai", "Ci", "Qi kN", "剛性 kN/mm", "層間変位 mm", "層間変形角", "判定" })
            gridSeis.Columns.Add(h, h);
        foreach (var s in Enumerable.Reverse(r.Stories))
            gridSeis.Rows.Add($"{s.Story}", $"{s.Level:0.00}", $"{s.StoryHeight:0.00}", $"{s.Weight:#,0}", $"{s.WeightAbove:#,0}", $"{s.Alpha:0.000}",
                $"{s.Ai:0.000}", $"{s.Ci:0.000}", $"{s.Shear:#,0}", $"{s.Stiffness:#,0}", $"{s.DriftMm:0.0}", $"1/{1 / Math.Max(s.DriftAngle, 1e-9):0}",
                s.Ok ? "○ 1/200以内" : "× 1/200超");
        SetStatus($"地震力を計算しました。ベースシア {r.BaseShear:#,0} kN / 固有周期 {r.Period:0.00} 秒 / 最大層間変形角 1/{1 / Math.Max(r.MaxDriftAngle, 1e-9):0}");
    }

    double SeisScale()
    {
        if (numExag.Value > 0) return numExag.D();
        if (seismicResult == null || seismicResult.TopDisplacementMm <= 0) return 100;
        double s = 0.06 * model.WallTop / (seismicResult.TopDisplacementMm / 1000);
        return new[] { 10, 20, 50, 100, 200, 500, 1000, 2000 }.LastOrDefault(v => v <= s, 10);
    }

    // ================================================================== 書き出し
    string Stamp(string name) => Path.Combine(Ui.OutputDir, $"{name}_{DateTime.Now:yyyyMMdd_HHmmss}");

    void ExportObj()
    {
        var path = Ui.SaveDialog("Wavefront OBJ (*.obj)|*.obj", Path.GetFileName(Stamp("building")) + ".obj");
        if (path == null) return;
        Exporters.WriteObj(model.Mesh, path);
        SetStatus($"OBJ を書き出しました ({model.Mesh.Tris.Count:#,0} 三角形): {path}");
    }

    void ExportStl()
    {
        var path = Ui.SaveDialog("STL バイナリ (*.stl)|*.stl", Path.GetFileName(Stamp("building")) + ".stl");
        if (path == null) return;
        Exporters.WriteStl(model.Mesh, path);
        SetStatus($"STL を書き出しました (単位 mm): {path}");
    }

    void ExportDxf()
    {
        var path = Ui.SaveDialog("DXF R12 (*.dxf)|*.dxf", Path.GetFileName(Stamp("drawing")) + ".dxf");
        if (path == null) return;
        Exporters.WriteDxf(model, path);
        SetStatus($"DXF を書き出しました (配置図 + 立面図4面、単位 mm): {path}");
    }

    void SaveViewportPng(ViewportControl v, string name)
    {
        if (v.Scene == null) { SetStatus("先に計算してください。"); return; }
        var path = Ui.SaveDialog("PNG 画像 (*.png)|*.png", Path.GetFileName(Stamp(name)) + ".png");
        if (path == null) return;
        using var bmp = v.RenderImage(1600, 1000);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        SetStatus($"画像を保存しました: {path}");
    }

    void SaveCanvasPng(DrawingCanvas c, string name, int width = 1600, int height = 1100)
    {
        var path = Ui.SaveDialog("PNG 画像 (*.png)|*.png", Path.GetFileName(Stamp(name)) + ".png");
        if (path == null) return;
        using var bmp = c.RenderImage(width, height);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        SetStatus($"画像を保存しました: {path}");
    }

    void SaveCurrentTabPng()
    {
        if (tabs.SelectedTab == pageEst) { SaveCanvasPng(canvasQuote, "見積書", 1240, 1754); return; }
        if (tabs.SelectedTab == pageSched) { SaveCanvasPng(canvasGantt, "工程表", 1800, 1000); return; }
        switch (tabs.SelectedIndex)
        {
            case 0: SaveViewportPng(view3D, "3dモデル"); break;
            case 1: SaveCanvasPng(canvasDrawing, "図面"); break;
            case 2: SaveCanvasPng(canvasShadow, "日影図"); break;
            case 3: SaveViewportPng(viewSolar, "日射"); break;
            case 4: SaveCanvasPng(canvasThermal, "熱負荷"); break;
            case 5: SaveViewportPng(viewSeis, "地震変形図"); break;
            default:
                var path = Ui.SaveDialog("PNG 画像 (*.png)|*.png", Path.GetFileName(Stamp("画面")) + ".png");
                if (path == null) return;
                using (var bmp = CaptureForm()) bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                break;
        }
    }

    Bitmap CaptureForm()
    {
        var bmp = new Bitmap(ClientSize.Width, ClientSize.Height);
        DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
        return bmp;
    }

    void ExportShadowCsv()
    {
        if (shadowResult == null) { SetStatus("先に日影を計算してください。"); return; }
        var path = Ui.SaveDialog("CSV (*.csv)|*.csv", Path.GetFileName(Stamp("日影時間")) + ".csv");
        if (path == null) return;
        var r = shadowResult;
        var rows = new List<object[]>();
        for (int iy = 0; iy < r.Ny; iy++)
            for (int ix = 0; ix < r.Nx; ix++)
                if (r.Hours[iy, ix] > 0) { var c = r.CellCenter(ix, iy); rows.Add(new object[] { c.X, c.Y, r.Hours[iy, ix] }); }
        Exporters.WriteCsv(path, new[] { "x (東 m)", "y (北 m)", "日影時間 h" }, rows);
        SetStatus($"日影のある {rows.Count:#,0} 点を CSV に書き出しました: {path}");
    }

    void ExportSolarCsv()
    {
        if (solarResult == null) { SetStatus("先に日射を計算してください。"); return; }
        var path = Ui.SaveDialog("CSV (*.csv)|*.csv", Path.GetFileName(Stamp("日射量")) + ".csv");
        if (path == null) return;
        var r = solarResult;
        Exporters.WriteCsv(path,
            new[] { "区画ID", "種類", "方位", "階", "中心x", "中心y", "中心z", "面積 m²", "窓 m²", "日射 kWh/m²", "日射 kWh", "日照率" },
            model.Cells.Select(c => new object[] { c.Id, c.Kind == SurfaceKind.Roof ? "屋根" : "外壁", c.Orientation, c.Floor + 1,
                c.Center.X, c.Center.Y, c.Center.Z, c.Area, c.WindowArea, r.CellKWhPerM2[c.Id], r.CellKWhPerM2[c.Id] * c.Area, r.SunlitFraction[c.Id] }));
        SetStatus($"日射量を CSV に書き出しました: {path}");
    }

    void ExportThermalCsv()
    {
        if (thermalResult == null) { SetStatus("先に熱負荷を計算してください。"); return; }
        var path = Ui.SaveDialog("CSV (*.csv)|*.csv", Path.GetFileName(Stamp("熱負荷")) + ".csv");
        if (path == null) return;
        var t = thermalResult;
        Exporters.WriteCsv(path, new[] { "月", "外気温 ℃", "暖房 kWh", "冷房 kWh", "日射取得 kWh", "内部発熱 kWh", "暖房時の熱損失 kWh" },
            Enumerable.Range(0, 12).Select(m => new object[] { m + 1, t.OutdoorTemp[m], t.HeatingKWh[m], t.CoolingKWh[m], t.SolarGainKWh[m], t.InternalGainKWh[m], t.LossHeatingKWh[m] }));
        SetStatus($"熱負荷を CSV に書き出しました: {path}");
    }

    void ExportSeismicCsv()
    {
        if (seismicResult == null) { SetStatus("先に地震力を計算してください。"); return; }
        var path = Ui.SaveDialog("CSV (*.csv)|*.csv", Path.GetFileName(Stamp("地震層せん断力")) + ".csv");
        if (path == null) return;
        Exporters.WriteCsv(path, new[] { "階", "床高さ m", "重量 kN", "ΣW kN", "αi", "Ai", "Ci", "Qi kN", "剛性 kN/mm", "層間変位 mm", "層間変形角 rad" },
            seismicResult.Stories.Select(s => new object[] { s.Story, s.Level, s.Weight, s.WeightAbove, s.Alpha, s.Ai, s.Ci, s.Shear, s.Stiffness, s.DriftMm, s.DriftAngle }));
        SetStatus($"地震力を CSV に書き出しました: {path}");
    }

    // ================================================================== 公開情報
    async Task SearchAddressAsync()
    {
        var q = txtAddress.Text.Trim();
        if (q.Length == 0) { SetStatus("住所・地名を入力してください。"); return; }
        try
        {
            var list = await client.SearchAddressAsync(q);
            lstResults.Items.Clear();
            foreach (var r in list.Take(200)) lstResults.Items.Add(new Item<GeoPoint>($"{r.Title}  ({r.Latitude:0.0000}, {r.Longitude:0.0000})", r));
            if (lstResults.Items.Count > 0) lstResults.SelectedIndex = 0;
            Log($"住所検索「{q}」: {list.Count} 件");
        }
        catch (Exception ex) { Log($"住所検索に失敗: {ex.Message}"); }
    }

    void UseSelectedResult()
    {
        if (lstResults.SelectedItem is not Item<GeoPoint> it) { SetStatus("候補を選んでください。"); return; }
        loadingUi = true;
        numLat.Set(it.Value.Latitude);
        numLon.Set(it.Value.Longitude);
        cmbCity.SelectedIndex = 0;
        loadingUi = false;
        prm.LocationName = it.Value.Title;
        Log($"地点を「{it.Value.Title}」にしました。");
        OnLocationChanged();
    }

    async Task FetchElevationAsync()
    {
        try
        {
            var (e, src) = await client.GetElevationAsync(numLat.D(), numLon.D());
            Log(e == null ? "標高: この地点は取得できませんでした (海上など)" : $"標高: {e:0.0} m (データ: {src})");
        }
        catch (Exception ex) { Log($"標高の取得に失敗: {ex.Message}"); }
    }

    async Task FetchClimateAsync()
    {
        try
        {
            var c = await client.GetClimateAsync(numLat.D(), numLon.D(), (int)numYear.Value);
            climate = c;
            UpdateClimateGrid();
            UpdateInfo();
            thermalResult = null; canvasThermal.Invalidate();
            Log($"気象: {c.Period} 年平均 {c.MeanTemp.Average():0.0}℃ / 日射 {c.GhiKWhPerDay.Average():0.00} kWh/m²/日");
        }
        catch (Exception ex) { Log($"気象の取得に失敗 (内蔵の概略値を使い続けます): {ex.Message}"); }
    }

    async Task FetchNeighborsAsync()
    {
        try
        {
            var list = await client.GetNeighborBuildingsAsync(numLat.D(), numLon.D(), numRadius.D());
            neighbors = list;
            Regenerate();
            var byTag = list.GroupBy(n => n.HeightSource.StartsWith("階数") ? "階数タグ" : n.HeightSource).Select(g => $"{g.Key} {g.Count()}");
            Log($"周辺建物: {list.Count} 棟 (高さの根拠: {string.Join(" / ", byTag)})。計画地と重なる {neighborsExcluded} 棟は除外。");
        }
        catch (Exception ex) { Log($"周辺建物の取得に失敗: {ex.Message}"); }
    }

    async Task FetchAllAsync()
    {
        btnFetchAll.Enabled = false;
        try
        {
            await FetchElevationAsync();
            await FetchClimateAsync();
            await FetchNeighborsAsync();
        }
        finally { btnFetchAll.Enabled = true; }
    }

    // ================================================================== 自動確認用 (--capture <フォルダ> [--online] [--preset n])
    async Task OnShownAsync()
    {
        int i = Array.IndexOf(args, "--capture");
        if (i < 0 || i + 1 >= args.Length) return;
        string dir = args[i + 1];
        Directory.CreateDirectory(dir);
        int pi = Array.IndexOf(args, "--preset");
        if (pi >= 0 && int.TryParse(args[pi + 1], out var preset))
        {
            prm = Presets.All[preset].Create();
            cmbPreset.Select(preset);
            WriteParams();
            Regenerate();
        }
        int ai = Array.IndexOf(args, "--address");
        if (args.Contains("--online"))
        {
            tabs.SelectedIndex = tabs.TabPages.Count - 2; // 公開情報
            txtAddress.Text = ai >= 0 ? args[ai + 1] : "東京都千代田区丸の内";
            await SearchAddressAsync();
            UseSelectedResult();
            Regenerate();
            await FetchAllAsync();
            await Snap(dir, "07_公開情報");
            await CollectRegionAsync();
            for (int p = 0; p < DrawingsRegion.PageCount; p++)
            {
                cmbRegionPage.SelectedIndex = p;
                if (p == 0) await Snap(dir, "13_地域調査");
                using var b = RenderRegionPage(p);
                b.Save(Path.Combine(dir, $"region_p{p + 1}.png"));
            }
        }
        trkTime.Value = 10 * 6;
        tabs.SelectedIndex = 0;
        await Snap(dir, "01_3Dモデル");
        using (var b = view3D.RenderImage(1600, 1000)) b.Save(Path.Combine(dir, "render_3d.png"));
        tabs.SelectedIndex = 1; await Snap(dir, "02_配置図");
        cmbSheet.SelectedIndex = 1; await Snap(dir, "02_立面図");
        tabs.SelectedIndex = 2; await RunShadowAsync(); await Snap(dir, "03_日影図");
        tabs.SelectedIndex = 3; await RunSolarAsync(); await Snap(dir, "04_日射");
        tabs.SelectedIndex = 4; await RunThermalAsync(); await Snap(dir, "05_熱負荷");
        tabs.SelectedIndex = 5; RunSeismic(); await Snap(dir, "06_地震");
        tabs.SelectedTab = pageQty; await Snap(dir, "09_積算");
        tabs.SelectedTab = pageEst;
        await EditCellAsync(gridEst, gridEst.Rows.Cast<DataGridViewRow>().First(r => r.Tag is string c && c.StartsWith('K')).Index, 5, "99999", "単価");
        priceOverrides.Clear(); RecomputeCost();
        await Snap(dir, "10_見積");
        using (var b = canvasQuote.RenderImage(1240, 1754)) b.Save(Path.Combine(dir, "quote.png"));
        tabs.SelectedTab = pageSched;
        // 着工から 4 か月後を基準日にして、予定どおり進んだ実績 (1 作業だけ遅れ) を入れる
        dtpStatus.Value = schedule.StartDate.AddMonths(4);
        FillPlannedProgress();
        trkStage.Value = Math.Min(trkStage.Maximum, (int)(schedSettings.StatusDate - schedule.StartDate).TotalDays + 3);
        await EditCellAsync(gridTasks, gridTasks.Rows.Cast<DataGridViewRow>().First(r => (string?)r.Tag == "DIG").Index, 6, "50", "実績%");
        progress["DIG"] = 1; RecomputeCost();
        await Snap(dir, "11_工程管理");
        using (var b = canvasGantt.RenderImage(1800, 1000)) b.Save(Path.Combine(dir, "gantt.png"));
        for (int k = 1; k <= 4; k++)
        {
            trkStage.Value = trkStage.Maximum * k / 5;
            using var b = viewStage.RenderImage(900, 600);
            b.Save(Path.Combine(dir, $"stage_{k}.png"));
        }
        tabs.SelectedIndex = tabs.TabPages.Count - 1; await Snap(dir, "12_解説");
        if (regionDoc != null) File.WriteAllBytes(Path.Combine(dir, "quote_with_region.pdf"), BuildPdf(includeQuote: true));
        Exporters.WriteObj(model.Mesh, Path.Combine(dir, "building.obj"));
        Exporters.WriteStl(model.Mesh, Path.Combine(dir, "building.stl"));
        Exporters.WriteDxf(model, Path.Combine(dir, "drawing.dxf"));
        File.WriteAllText(Path.Combine(dir, "log.txt"), txtLog.Text + Environment.NewLine + stStatus.Text);
        Close();
    }

    /// <summary>自動確認用: 画面の表を実際の編集操作と同じ経路 (BeginEdit → EndEdit) で書き換え、前後の合計をログに残す。</summary>
    async Task EditCellAsync(DataGridView grid, int row, int col, string value, string what)
    {
        double before = estimate.Total, evBefore = schedule.EarnedValue;
        grid.Focus();
        grid.CurrentCell = grid.Rows[row].Cells[col];
        grid.BeginEdit(true);
        grid.EditingControl!.Text = value;
        grid.EndEdit();
        for (int k = 0; k < 3; k++) { Application.DoEvents(); await Task.Delay(80); }
        Log($"[確認] {what}を {value} に編集: 見積合計 {before:#,0} → {estimate.Total:#,0} / 実績出来高 {evBefore:P2} → {schedule.EarnedValue:P2} / セル表示「{grid.Rows[row].Cells[col].Value}」");
    }

    async Task Snap(string dir, string name)
    {
        for (int k = 0; k < 5; k++) { Application.DoEvents(); await Task.Delay(120); }
        using var bmp = CaptureForm();
        bmp.Save(Path.Combine(dir, name + ".png"));
    }
}
