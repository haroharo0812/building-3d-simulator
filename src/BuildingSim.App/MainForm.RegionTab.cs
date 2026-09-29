using System.Drawing.Imaging;
using BuildingSim.App.Controls;
using BuildingSim.Core.Export;
using BuildingSim.Core.Model;
using BuildingSim.Core.PublicData;

namespace BuildingSim.App;

/// <summary>地域調査タブ: 住所から地域情報を集め、見積書の別紙 (立地・地域情報調査書) を作る。</summary>
public sealed partial class MainForm
{
    RegionDoc? regionDoc;
    TabPage pageRegion = null!;
    DrawingCanvas canvasRegion = null!;
    ComboBox cmbRegionPage = null!;
    Button btnCollectRegion = null!;
    Label lblRegion = null!;

    TabPage BuildRegionTab()
    {
        pageRegion = Page("地域調査 (見積別紙)");
        canvasRegion = new DrawingCanvas { Dock = DockStyle.Fill, BackColor = Color.FromArgb(0xE9, 0xEC, 0xEF) };
        canvasRegion.Painter = (g, r) =>
        {
            if (regionDoc != null) DrawingsRegion.PaintPage(g, r, regionDoc, cmbRegionPage.SelectedIndex);
            else Placeholder(g, r,
                "［この地点の地域情報を収集］を押すと、左の地点 (住所) について\n" +
                "・国土地理院 (市区町村・標高・地図)\n・総務省 住民基本台帳 (人口・人口動態)、国勢調査の推移\n" +
                "・最寄り駅・公共施設・周辺環境 (OpenStreetMap ほか)\n・ハザードマップ (洪水・高潮・津波・土砂災害)\n・地域の特色 (Wikipedia)\n" +
                "を集めて、見積書の別紙「立地・地域情報調査書」(A4 6 ページ) を作ります。\n\n住所は「公開情報の取得」タブで検索して地点にしてください。");
        };
        cmbRegionPage = Ui.Combo(DrawingsRegion.PageTitles.Select((t, i) => new Item<int>(t, i)), 260);
        cmbRegionPage.SelectedIndexChanged += (_, _) => canvasRegion.Invalidate();
        btnCollectRegion = Ui.Button("この地点の地域情報を収集", async (_, _) => await CollectRegionAsync());
        lblRegion = Ui.Label("");
        var bar = Ui.Bar(btnCollectRegion, Ui.Label("ページ"), cmbRegionPage,
            Ui.Button("◀", (_, _) => MovePage(-1), 36), Ui.Button("▶", (_, _) => MovePage(1), 36),
            Ui.Button("このページを画像保存...", (_, _) => SaveRegionPagePng()),
            Ui.Button("別紙を PDF 保存...", (_, _) => SaveRegionPdf(includeQuote: false)),
            Ui.Button("見積書＋別紙を PDF 保存...", (_, _) => SaveRegionPdf(includeQuote: true)),
            lblRegion);
        pageRegion.Controls.Add(canvasRegion);
        pageRegion.Controls.Add(bar);
        return pageRegion;
    }

    void MovePage(int d)
    {
        int i = cmbRegionPage.SelectedIndex + d;
        if (i >= 0 && i < cmbRegionPage.Items.Count) cmbRegionPage.SelectedIndex = i;
    }

    string QuoteNo => $"BS-{DateTime.Today:yyyyMMdd}-001";

    /// <summary>見積書の備考に書く添付資料名 (別紙を作っていなければ null)。</summary>
    string? QuoteAttachment => regionDoc == null ? null
        : $"別紙「立地・地域情報調査書」({DrawingsRegion.PageCount} ページ、{regionDoc.Report.CollectedAt:yyyy/M/d} 調査)";

    async Task CollectRegionAsync()
    {
        double lat = numLat.D(), lon = numLon.D();
        string address = prm.LocationName;
        btnCollectRegion.Enabled = false;
        tabs.SelectedTab = pageRegion;
        try
        {
            var report = await RegionCollector.CollectAsync(client, address, lat, lon, s => BeginInvoke(() => { lblRegion.Text = s; Log(s); }));
            lblRegion.Text = "地図を作っています…";
            var doc = new RegionDoc { Report = report, Subject = $"{address} {Catalog.Use(prm.Use).Name} 新築工事", QuoteNo = QuoteNo };
            try
            {
                doc.LocationMap = await RegionMap.BuildAsync(client, lat, lon, 16, 1080, 560);
                doc.HazardMap = await RegionMap.BuildAsync(client, lat, lon, 15, 1080, 470,
                    new[] { "01_flood_l2_shinsuishin_data", "05_dosekiryukeikaikuiki", "05_kyukeishakeikaikuiki", "05_jisuberikeikaikuiki" });
            }
            catch (Exception ex) { report.Errors.Add($"地図: {ex.Message}"); }
            regionDoc = doc;
            cmbRegionPage.SelectedIndex = 0;
            canvasRegion.Invalidate();
            canvasQuote.Invalidate();
            lblRegion.Text = report.Errors.Count == 0 ? $"収集完了 ({report.MunicipalityName} {report.Town})"
                                                       : $"収集完了 (取得できなかった項目 {report.Errors.Count} 件。6 ページに記載)";
            SetStatus(lblRegion.Text);
        }
        catch (Exception ex) { lblRegion.Text = "収集に失敗: " + ex.Message; Log(lblRegion.Text); }
        finally { btnCollectRegion.Enabled = true; }
    }

    /// <summary>地点が変わったら別紙は作り直しが必要。</summary>
    void ClearRegion()
    {
        if (regionDoc == null) return;
        regionDoc = null;
        canvasRegion?.Invalidate();
        if (lblRegion != null) lblRegion.Text = "地点が変わりました。地域情報を収集し直してください。";
    }

    // ================================================================== 保存
    const int PageW = 1240, PageH = 1754; // A4 を 150dpi 相当で描く

    Bitmap RenderRegionPage(int page)
    {
        var bmp = new Bitmap(PageW, PageH);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        DrawingsRegion.PaintPage(g, new Rectangle(0, 0, PageW, PageH), regionDoc!, page, fillSheet: true);
        return bmp;
    }

    Bitmap RenderQuotePage()
    {
        var bmp = new Bitmap(PageW, PageH);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        Drawings.PaintQuote(g, new Rectangle(0, 0, PageW, PageH), model, estimate, schedule, QuoteAttachment);
        return bmp;
    }

    void SaveRegionPagePng()
    {
        if (regionDoc == null) { SetStatus("先に地域情報を収集してください。"); return; }
        var path = Ui.SaveDialog("PNG 画像 (*.png)|*.png", Path.GetFileName(Stamp($"別紙_{cmbRegionPage.SelectedIndex + 1}")) + ".png");
        if (path == null) return;
        using var bmp = RenderRegionPage(cmbRegionPage.SelectedIndex);
        bmp.Save(path, ImageFormat.Png);
        SetStatus($"画像を保存しました: {path}");
    }

    void SaveRegionPdf(bool includeQuote)
    {
        if (regionDoc == null && !includeQuote) { SetStatus("先に地域情報を収集してください。"); return; }
        var path = Ui.SaveDialog("PDF (*.pdf)|*.pdf", Path.GetFileName(Stamp(includeQuote ? "御見積書_別紙付き" : "別紙_立地地域情報調査書")) + ".pdf");
        if (path == null) return;
        File.WriteAllBytes(path, BuildPdf(includeQuote));
        SetStatus($"PDF を保存しました ({(includeQuote ? "見積書 + " : "")}別紙{(regionDoc == null ? "なし" : $" {DrawingsRegion.PageCount} ページ")}): {path}");
    }

    byte[] BuildPdf(bool includeQuote)
    {
        var pages = new List<(byte[], int, int)>();
        if (includeQuote) using (var q = RenderQuotePage()) pages.Add((Jpeg(q), PageW, PageH));
        if (regionDoc != null)
            for (int i = 0; i < DrawingsRegion.PageCount; i++)
                using (var b = RenderRegionPage(i)) pages.Add((Jpeg(b), PageW, PageH));
        return PdfImageWriter.Write(pages, title: includeQuote ? "御見積書 (別紙: 立地・地域情報調査書)" : "立地・地域情報調査書");
    }

    static byte[] Jpeg(Bitmap bmp)
    {
        var enc = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
        using var ps = new EncoderParameters(1);
        ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
        using var ms = new MemoryStream();
        bmp.Save(ms, enc, ps);
        return ms.ToArray();
    }
}
