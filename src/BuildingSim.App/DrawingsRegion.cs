using System.Drawing.Drawing2D;
using BuildingSim.Core.PublicData;

namespace BuildingSim.App;

/// <summary>別紙 (立地・地域情報調査書) を描くのに必要なもの一式。</summary>
sealed class RegionDoc
{
    public required RegionReport Report { get; init; }
    public required string Subject { get; init; }
    public required string QuoteNo { get; init; }
    public Bitmap? LocationMap { get; set; }
    public Bitmap? HazardMap { get; set; }
}

/// <summary>見積書の別紙「立地・地域情報調査書」(A4 縦 6 ページ)。</summary>
static class DrawingsRegion
{
    public static readonly string[] PageTitles =
    {
        "1. 所在地と調査結果の要点",
        "2. 人口と人口動態",
        "3. 交通アクセスと公共施設",
        "4. 地域の特色",
        "5. 重要事項 (不利益事項) の確認",
        "6. 自動で確認できない事項と出典",
    };
    public static int PageCount => PageTitles.Length;

    const float PW = 1240, PH = 1754, M = 80; // 仮想の A4 (150dpi 相当)

    static readonly Color Ink = Color.FromArgb(0x1F, 0x29, 0x33);
    static readonly Color Muted = Color.FromArgb(0x5B, 0x66, 0x72);
    static readonly Color Accent = Color.FromArgb(0xC8, 0x62, 0x1E);
    static readonly Color Tint = Color.FromArgb(0xF1, 0xF3, 0xF5);
    static readonly Color Line = Color.FromArgb(0xD0, 0xD5, 0xDB);

    static Font F(float px, bool bold = false) => new("Yu Gothic UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);

    // ================================================================== ページの枠
    public static void PaintPage(Graphics g, Rectangle r, RegionDoc d, int page, bool fillSheet = false)
    {
        float k;
        RectangleF sheet;
        if (fillSheet) { k = r.Width / PW; sheet = new RectangleF(r.X, r.Y, r.Width, r.Height); }
        else
        {
            float h = r.Height - 20, w = h / 1.4145f;
            if (w > r.Width - 20) { w = r.Width - 20; h = w * 1.4145f; }
            sheet = new RectangleF(r.X + (r.Width - w) / 2, r.Y + 10, w, h);
            using (var sh = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillRectangle(sh, sheet.X + 4, sheet.Y + 4, w, h);
            k = w / PW;
        }
        g.FillRectangle(Brushes.White, sheet);
        var state = g.Save();
        g.TranslateTransform(sheet.X, sheet.Y);
        g.ScaleTransform(k, k);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        using (var f = F(15)) using (var mb = new SolidBrush(Muted))
        {
            g.DrawString("御見積書 別紙　立地・地域情報調査書", f, mb, M, 36);
            var right = $"見積番号 {d.QuoteNo}　　{page + 1} / {PageCount}";
            g.DrawString(right, f, mb, PW - M - g.MeasureString(right, f).Width, 36);
            g.DrawString("本資料は公開データを自動で集めた学習用の参考資料です。宅地建物取引業法の重要事項説明書に代わるものではありません。", f, mb, M, PH - 52);
        }
        using (var p = new Pen(Line, 1)) g.DrawLine(p, M, 62, PW - M, 62);
        float y = 84;
        if (page > 0)
            using (var f = F(30, true)) using (var b = new SolidBrush(Ink)) { g.DrawString(PageTitles[page], f, b, M, y); y += 56; }

        switch (page)
        {
            case 0: Page1(g, d, y); break;
            case 1: Page2(g, d, y); break;
            case 2: Page3(g, d, y); break;
            case 3: Page4(g, d, y); break;
            case 4: Page5(g, d, y); break;
            default: Page6(g, d, y); break;
        }
        g.Restore(state);
        if (!fillSheet) g.DrawRectangle(Pens.Silver, Rectangle.Round(sheet));
    }

    // ================================================================== 1. 概要
    static void Page1(Graphics g, RegionDoc d, float y)
    {
        var r = d.Report;
        using (var f = F(40, true)) using (var b = new SolidBrush(Ink)) g.DrawString("立地・地域情報調査書", f, b, M, y);
        using (var f = F(20)) using (var b = new SolidBrush(Muted)) g.DrawString("（御見積書 別紙）", f, b, M + 400, y + 16);
        y += 76;
        y = KeyValues(g, y, new[]
        {
            ("件名", d.Subject),
            ("所在地", r.Address),
            ("市区町村", r.City.Length > 0 ? $"{r.MunicipalityName} {r.Town}　(市区町村コード {r.MuniCode})" : "取得できませんでした"),
            ("緯度・経度", $"北緯 {r.Latitude:0.00000}°　東経 {r.Longitude:0.00000}°"),
            ("標高", r.Elevation is { } e ? $"{e:0.0} m ({r.ElevationSource})" : "取得できませんでした"),
            ("調査日時", $"{r.CollectedAt:yyyy年M月d日 H:mm} (公開データを自動で取得)"),
        });
        y += 14;
        if (d.LocationMap != null)
        {
            var box = new RectangleF(M, y, PW - 2 * M, 560);
            g.DrawImage(d.LocationMap, box);
            using (var p = new Pen(Line)) g.DrawRectangle(p, box.X, box.Y, box.Width, box.Height);
            y += 576;
        }

        // 主要な数値
        var p0 = r.Population;
        var st = r.Stations.FirstOrDefault();
        int hazards = r.Hazards.Count(h => h.AtPoint != "区域外"); // 計画地そのものが含まれる区域の数
        var cards = new[]
        {
            ("人口 (" + (p0?.AsOf ?? "—") + ")", p0 != null ? $"{p0.Total:#,0} 人" : "—", p0 != null ? $"前年比 {p0.ChangeRate:+0.00;-0.00}%" : ""),
            ("最寄り駅", st?.Name ?? "—", st != null ? $"徒歩 約{st.WalkMinutes}分 ({st.DistanceM:0}m)" : ""),
            ("ハザード区域", $"{hazards} 件", "計画地が含まれる区域"),
            ("周辺の要説明施設", $"{r.Nuisances.Count} 件", "周辺環境 (5 ページ)"),
        };
        float cw = (PW - 2 * M - 3 * 20) / 4;
        for (int i = 0; i < cards.Length; i++)
        {
            float x = M + i * (cw + 20);
            Card(g, x, y, cw, 130);
            using (var f = F(16)) using (var b = new SolidBrush(Muted)) g.DrawString(cards[i].Item1, f, b, new RectangleF(x + 18, y + 14, cw - 30, 24));
            using (var f = F(30, true)) using (var b = new SolidBrush(i == 2 && hazards > 0 ? Color.Firebrick : Ink)) g.DrawString(cards[i].Item2, f, b, new RectangleF(x + 18, y + 42, cw - 24, 44));
            using (var f = F(15)) using (var b = new SolidBrush(Muted)) g.DrawString(cards[i].Item3, f, b, new RectangleF(x + 18, y + 92, cw - 24, 24));
        }
        y += 152;

        using (var f = F(22, true)) using (var b = new SolidBrush(Ink)) g.DrawString("調査結果の要点", f, b, M, y);
        y += 36;
        foreach (var line in Findings(r).Take(7))
            y = Bullet(g, line.Text, M, y, PW - 2 * M, line.Warn);
    }

    /// <summary>集めた情報から自動で書く「要点」。</summary>
    public static List<(string Text, bool Warn)> Findings(RegionReport r)
    {
        var list = new List<(string, bool)>();
        foreach (var h in r.Hazards.Where(h => h.Level != HazardLevel.None))
            list.Add(h.AtPoint != "区域外"
                ? ($"{h.Name}に含まれます ({h.AtPoint})。重要事項説明で説明が必要になりうる事項です。", true)
                : ($"計画地は{h.Name}の外ですが、周囲約50m以内に区域があります ({h.NearbyMax})。", false));
        if (r.Hazards.Count > 0 && r.Hazards.All(h => h.Level == HazardLevel.None))
            list.Add(("洪水・高潮・津波の浸水想定区域、土砂災害警戒区域のいずれにも含まれません (ハザードマップポータルサイトの公開データによる)。", false));
        if (r.Elevation is < 3) list.Add(($"標高が {r.Elevation:0.0} m と低い土地です。内水氾濫や高潮への備えを確認してください。", true));
        if (r.Population is { } p)
            list.Add(($"{r.MunicipalityName}の人口は {p.Total:#,0} 人 ({p.AsOf})、{p.MovementPeriod}の増減率は {p.ChangeRate:+0.00;-0.00}% (全国 {p.NationalChangeRate:+0.00;-0.00}%)。高齢化率は {p.AgedRatio:P1} (全国 {p.NationalAgedRatio:P1})。", false));
        if (r.Stations.FirstOrDefault() is { } s)
            list.Add(($"最寄り駅は{s.Name} ({s.Lines}) で、直線距離 {s.DistanceM:0} m・徒歩約 {s.WalkMinutes} 分です。", false));
        foreach (var n in r.Nuisances.Take(3))
            list.Add(($"周辺環境: {n.Kind}「{n.Name}」が約 {n.DistanceM:0} m にあります ({n.Reason})。", true));
        list.Add(("用途地域・心理的瑕疵・土壌汚染などは自動では確認できません。6 ページの確認事項を個別に調査してください。", false));
        return list;
    }

    // ================================================================== 2. 人口
    static void Page2(Graphics g, RegionDoc d, float y)
    {
        var r = d.Report;
        var p = r.Population;
        if (p == null) { Missing(g, y, "住民基本台帳の人口データを取得できませんでした。"); return; }
        Sub(g, ref y, $"{r.MunicipalityName}　住民基本台帳 {p.AsOf} 現在 (総務省)");
        float cw = (PW - 2 * M - 3 * 20) / 4;
        var kpi = new[]
        {
            ("総人口", $"{p.Total:#,0}", $"男 {p.Male:#,0} / 女 {p.Female:#,0}"),
            ("世帯数", $"{p.Households:#,0}", $"1世帯あたり {p.PersonsPerHousehold:0.00} 人"),
            ("高齢化率 (65歳以上)", $"{p.AgedRatio:P1}", $"全国 {p.NationalAgedRatio:P1}"),
            ("年少人口 (15歳未満)", $"{(p.AgeGroups.Sum() > 0 ? (double)p.Under15 / p.AgeGroups.Sum() : 0):P1}", $"{p.Under15:#,0} 人"),
        };
        for (int i = 0; i < 4; i++)
        {
            float x = M + i * (cw + 20);
            Card(g, x, y, cw, 118);
            using (var f = F(16)) using (var b = new SolidBrush(Muted)) g.DrawString(kpi[i].Item1, f, b, x + 18, y + 14);
            using (var f = F(30, true)) using (var b = new SolidBrush(Ink)) g.DrawString(kpi[i].Item2, f, b, x + 18, y + 40);
            using (var f = F(15)) using (var b = new SolidBrush(Muted)) g.DrawString(kpi[i].Item3, f, b, x + 18, y + 84);
        }
        y += 140;

        // 人口の推移 (国勢調査 + 最新の住民基本台帳)
        Sub(g, ref y, "人口の推移 (国勢調査 1980〜2015年 と 最新の住民基本台帳)");
        var series = r.CensusHistory.Select(c => ($"{c.Year}", (double)c.Total, false)).ToList();
        series.Add(($"{p.AsOf.Replace("1月1日", "")}\n(住基)", p.Total, true));
        BarChart(g, M, y, PW - 2 * M, 300, series);
        y += 330;
        using (var f = F(14)) using (var b = new SolidBrush(Muted))
            g.DrawString("※ 国勢調査 (10月1日現在) と住民基本台帳 (1月1日現在) は調べ方が異なるため、厳密には比べられません。", f, b, M, y);
        y += 34;

        // 人口動態
        Sub(g, ref y, $"人口動態 ({p.MovementPeriod})");
        y = Table(g, y, new[] { 300f, 250f, 250f, 280f }, new[] { "項目", "人数", "率", "全国の率" }, new[]
        {
            new[] { "出生者数", $"{p.Births:#,0} 人", "", "" },
            new[] { "死亡者数", $"{p.Deaths:#,0} 人", "", "" },
            new[] { "自然増減 (出生 − 死亡)", $"{p.NaturalChange:+#,0;-#,0;0} 人", $"{p.NaturalRate:+0.00;-0.00}%", $"{p.NationalNaturalRate:+0.00;-0.00}%" },
            new[] { "転入者数", $"{p.MovedIn:#,0} 人", "", "" },
            new[] { "転出者数", $"{p.MovedOut:#,0} 人", "", "" },
            new[] { "社会増減 (転入 − 転出 等)", $"{p.SocialChange:+#,0;-#,0;0} 人", $"{p.SocialRate:+0.00;-0.00}%", $"{p.NationalSocialRate:+0.00;-0.00}%" },
            new[] { "人口の増減", $"{p.Change:+#,0;-#,0;0} 人", $"{p.ChangeRate:+0.00;-0.00}%", $"{p.NationalChangeRate:+0.00;-0.00}%" },
        }, 34);
        y += 20;

        // 年齢構成の推移
        Sub(g, ref y, "年齢構成の推移 (年少 15歳未満 / 生産年齢 15〜64歳 / 老年 65歳以上)");
        var comp = r.CensusHistory.Where(c => c.Under15 + c.Working + c.Aged > 0).TakeLast(3)
            .Select(c => ($"{c.Year} 国勢調査", (double)c.Under15, (double)c.Working, (double)c.Aged)).ToList();
        if (p.AgeGroups.Length > 0) comp.Add(($"{p.AsOf.Replace("1月1日", "")} 住基", p.Under15, p.Working, p.Age65Plus));
        foreach (var (label, a, b2, c) in comp)
        {
            double sum = a + b2 + c;
            using (var f = F(16)) using (var br = new SolidBrush(Ink)) g.DrawString(label, f, br, M, y + 6);
            float x = M + 200, w = PW - 2 * M - 200;
            var parts = new[] { (a, Color.FromArgb(0x5B, 0x9B, 0xD5)), (b2, Color.FromArgb(0x70, 0xAD, 0x47)), (c, Color.FromArgb(0xED, 0x7D, 0x31)) };
            foreach (var (v, col) in parts)
            {
                float pw = (float)(w * v / sum);
                using (var br = new SolidBrush(col)) g.FillRectangle(br, x, y, pw, 30);
                if (pw > 60) using (var f = F(15, true)) g.DrawString($"{v / sum:P1}", f, Brushes.White, x + 6, y + 5);
                x += pw;
            }
            y += 40;
        }

        // 5歳階級別人口
        if (p.AgeGroups.Length == 21)
        {
            y += 16;
            Sub(g, ref y, $"5歳階級別人口 ({p.AsOf})");
            string[] labels = { "0-4", "5-9", "10-14", "15-19", "20-24", "25-29", "30-34", "35-39", "40-44", "45-49", "50-54",
                                "55-59", "60-64", "65-69", "70-74", "75-79", "80-84", "85-89", "90-94", "95-99", "100+" };
            float h = Math.Min(260, PH - 90 - y);
            double max = p.AgeGroups.Max() * 1.1;
            float bw = (PW - 2 * M) / 21f;
            using var fl = F(12);
            using var lb = new SolidBrush(Muted);
            for (int i = 0; i < 21; i++)
            {
                float bh = (float)((h - 30) * p.AgeGroups[i] / max);
                var col = i < 3 ? Color.FromArgb(0x5B, 0x9B, 0xD5) : i < 13 ? Color.FromArgb(0x70, 0xAD, 0x47) : Color.FromArgb(0xED, 0x7D, 0x31);
                using (var b = new SolidBrush(col)) g.FillRectangle(b, M + i * bw + 3, y + h - 30 - bh, bw - 6, bh);
                var ls = g.MeasureString(labels[i], fl);
                g.DrawString(labels[i], fl, lb, M + i * bw + bw / 2 - ls.Width / 2, y + h - 26);
            }
        }
    }

    // ================================================================== 3. 交通・施設
    static void Page3(Graphics g, RegionDoc d, float y)
    {
        var r = d.Report;
        Sub(g, ref y, "最寄り駅");
        if (r.Stations.Count == 0) y = Bullet(g, "駅の情報を取得できませんでした。", M, y, PW - 2 * M, false);
        else
            y = Table(g, y, new[] { 220f, 560f, 150f, 150f }, new[] { "駅", "路線", "直線距離", "徒歩 (目安)" },
                r.Stations.Select(s => new[] { s.Name, s.Lines, $"{s.DistanceM:#,0} m", $"約 {s.WalkMinutes} 分" }).ToArray(), 40);
        using (var f = F(14)) using (var b = new SolidBrush(Muted))
            g.DrawString("※ 徒歩分数は「80m = 1分 (端数切り上げ)」(不動産の表示に関する公正競争規約) を直線距離に当てはめた目安です。実際の道のりはこれより長くなります。", f, b, new RectangleF(M, y + 4, PW - 2 * M, 44));
        y += 56;
        y = Bullet(g, $"半径400m以内のバス停: {r.BusStopsWithin400m} か所 (OpenStreetMap に登録されたもの)", M, y, PW - 2 * M, false);
        y += 16;

        Sub(g, ref y, "公共施設・生活利便施設 (半径 1km)");
        y = Table(g, y, new[] { 200f, 560f, 150f, 170f }, new[] { "種類", "最寄りの施設", "距離", "1km以内の数" },
            r.Facilities.Select(f => new[] { f.Category, f.NearestName ?? "(1km以内に登録なし)", f.NearestM is { } m ? $"{m:#,0} m" : "—", $"{f.CountWithin1km}" }).ToArray(), 38);
        using (var f = F(14)) using (var b = new SolidBrush(Muted))
            g.DrawString("※ OpenStreetMap の登録状況に左右されます (登録されていない施設もあります)。学区は市区町村の教育委員会で確認してください。", f, b, new RectangleF(M, y + 6, PW - 2 * M, 44));
    }

    // ================================================================== 4. 地域の特色
    static void Page4(Graphics g, RegionDoc d, float y)
    {
        var r = d.Report;
        var pr = r.Profile;
        Sub(g, ref y, $"{(r.City.Length > 0 ? r.MunicipalityName : "所在地")}の概要");
        if (pr == null) y = Bullet(g, "地域の概要を取得できませんでした。", M, y, PW - 2 * M, false);
        else
        {
            using var f = F(19);
            var size = g.MeasureString(pr.Extract, f, (int)(PW - 2 * M - 48));
            float h = Math.Min(size.Height, 480) + 40;
            Card(g, M, y, PW - 2 * M, h);
            using (var b = new SolidBrush(Ink)) g.DrawString(pr.Extract, f, b, new RectangleF(M + 24, y + 20, PW - 2 * M - 48, h - 40));
            y += h + 10;
            using (var fs = F(14)) using (var b = new SolidBrush(Muted)) g.DrawString($"出典: Wikipedia「{pr.WikiTitle}」(CC BY-SA 4.0)　{pr.WikiUrl}", fs, b, M, y);
            y += 36;
            double? density = pr.AreaKm2 is > 0 && r.Population != null ? r.Population.Total / pr.AreaKm2 : null;
            y = KeyValues(g, y, new[]
            {
                ("面積", pr.AreaKm2 is { } a ? $"{a:#,0.00} km² (Wikidata)" : "—"),
                ("人口密度", density is { } dd ? $"{dd:#,0} 人/km² (住民基本台帳人口 ÷ 面積)" : "—"),
                ("公式サイト", pr.OfficialSite.Length > 0 ? pr.OfficialSite : "—"),
            });
            y += 16;
        }
        var traits = RegionCollector.Characteristics(r);
        if (traits.Count > 0)
        {
            Sub(g, ref y, "数字で見る地域の特徴 (全国との比較)");
            foreach (var t in traits) y = Bullet(g, t, M, y, PW - 2 * M, false);
            y += 12;
        }
        Sub(g, ref y, "周辺の名所・文化施設 (半径 1km、OpenStreetMap)");
        int fit = Math.Max(1, (int)((PH - 100 - y - 36) / 36)); // ページに収まる行数だけ
        if (r.Landmarks.Count == 0) Bullet(g, "登録された名所・史跡は見つかりませんでした。", M, y, PW - 2 * M, false);
        else
            Table(g, y, new[] { 560f, 300f, 220f }, new[] { "名称", "種類", "距離" },
                r.Landmarks.Take(fit).Select(l => new[] { l.Name, l.Kind, $"{l.DistanceM:#,0} m" }).ToArray(), 36);
    }

    // ================================================================== 5. 不利益事項
    static void Page5(Graphics g, RegionDoc d, float y)
    {
        var r = d.Report;
        Sub(g, ref y, "災害リスク (ハザードマップポータルサイト)");
        if (r.Hazards.Count == 0) y = Bullet(g, "ハザード情報を取得できませんでした。", M, y, PW - 2 * M, true);
        else
        {
            float[] cols = { 380f, 250f, 250f, 200f };
            y = Table(g, y, cols, new[] { "区域", "計画地", "周囲約50m以内", "判定" },
                r.Hazards.Select(h => new[] { h.Name, h.AtPoint, h.NearbyMax, LevelLabel(h.Level) }).ToArray(), 38,
                (row, col) => col == 3 ? LevelColor(r.Hazards[row].Level) : null);
        }
        y += 14;
        if (d.HazardMap != null)
        {
            var box = new RectangleF(M, y, PW - 2 * M, 470);
            g.DrawImage(d.HazardMap, box);
            using (var p = new Pen(Line)) g.DrawRectangle(p, box.X, box.Y, box.Width, box.Height);
            y += 478;
            using (var f = F(14)) using (var b = new SolidBrush(Muted))
                g.DrawString("地図: 洪水浸水想定区域 (想定最大規模) と土砂災害警戒区域を重ねて表示。赤丸が計画地。浸水深の色は「薄い黄 = 0.5m未満 … 赤紫 = 10m以上」。", f, b, new RectangleF(M, y, PW - 2 * M, 44));
            y += 46;
        }
        Sub(g, ref y, "周辺環境 (説明が必要になりうる施設、OpenStreetMap)");
        if (r.Nuisances.Count == 0)
            Bullet(g, "対象の施設は見つかりませんでした (登録されていない施設もあるため、現地でも確認してください)。", M, y, PW - 2 * M, false);
        else
            Table(g, y, new[] { 230f, 390f, 140f, 320f }, new[] { "種類", "名称", "距離", "説明が必要とされる理由" },
                r.Nuisances.Select(n => new[] { n.Kind, n.Name, $"約 {n.DistanceM:#,0} m", n.Reason }).ToArray(), 36);
    }

    // ================================================================== 6. 確認事項と出典
    static void Page6(Graphics g, RegionDoc d, float y)
    {
        var r = d.Report;
        Sub(g, ref y, "自動では確認できない事項 (個別の調査が必要)");
        y = Table(g, y, new[] { 400f, 520f, 160f }, new[] { "確認事項", "確認先", "状況" },
            r.Checklist.Select(c => new[] { c.Item, c.WhereToCheck, c.Status }).ToArray(), 40,
            (row, col) => col == 2 ? Color.FromArgb(0xFF, 0xF1, 0xDC) : null);
        y += 20;
        Sub(g, ref y, "出典 (取得日時 " + r.CollectedAt.ToString("yyyy/M/d H:mm") + ")");
        foreach (var s in r.Sources)
        {
            y = Bullet(g, $"{s.Name}　{s.Note}", M, y, PW - 2 * M, false);
            using (var f = F(14)) using (var b = new SolidBrush(Color.FromArgb(0x1F, 0x5A, 0x96))) g.DrawString(s.Url, f, b, M + 26, y - 6);
            y += 18;
        }
        if (r.Errors.Count > 0)
        {
            y += 10;
            Sub(g, ref y, "取得できなかった情報");
            foreach (var e in r.Errors) y = Bullet(g, e, M, y, PW - 2 * M, true);
        }
    }

    // ================================================================== 部品
    static void Sub(Graphics g, ref float y, string text)
    {
        using var f = F(22, true);
        using var b = new SolidBrush(Accent);
        g.DrawString(text, f, b, M, y);
        y += 38;
    }

    static void Missing(Graphics g, float y, string text) => Bullet(g, text, M, y, PW - 2 * M, true);

    static void Card(Graphics g, float x, float y, float w, float h)
    {
        using var b = new SolidBrush(Tint);
        using var path = Rounded(new RectangleF(x, y, w, h), 12);
        g.FillPath(b, path);
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90);
        p.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
        p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
        p.AddArc(r.X, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
        p.CloseFigure();
        return p;
    }

    static float Bullet(Graphics g, string text, float x, float y, float w, bool warn)
    {
        using var f = F(18);
        using (var b = new SolidBrush(warn ? Color.Firebrick : Accent)) g.FillEllipse(b, x + 2, y + 9, 9, 9);
        var size = g.MeasureString(text, f, (int)(w - 26));
        using (var b = new SolidBrush(Ink)) g.DrawString(text, f, b, new RectangleF(x + 22, y, w - 26, size.Height + 4));
        return y + size.Height + 10;
    }

    static float KeyValues(Graphics g, float y, (string K, string V)[] rows)
    {
        using var fk = F(18, true);
        using var fv = F(18);
        using var bk = new SolidBrush(Muted);
        using var bv = new SolidBrush(Ink);
        using var pen = new Pen(Line);
        foreach (var (k, v) in rows)
        {
            var size = g.MeasureString(v, fv, (int)(PW - 2 * M - 200));
            float h = Math.Max(38, size.Height + 12);
            g.DrawString(k, fk, bk, M + 6, y + 8);
            g.DrawString(v, fv, bv, new RectangleF(M + 190, y + 8, PW - 2 * M - 200, h));
            g.DrawLine(pen, M, y + h, PW - M, y + h);
            y += h;
        }
        return y;
    }

    /// <summary>折り返し対応の表。行の高さは内容に合わせて伸びる。</summary>
    static float Table(Graphics g, float y, float[] cols, string[] header, string[][] rows, float minRow, Func<int, int, Color?>? cellFill = null)
    {
        using var fh = F(16, true);
        using var fn = F(16);
        using var line = new Pen(Line);
        float x0 = M, total = cols.Sum();
        float scale = (PW - 2 * M) / total;
        var w = cols.Select(c => c * scale).ToArray();
        using (var hb = new SolidBrush(Color.FromArgb(0x33, 0x3D, 0x49))) g.FillRectangle(hb, x0, y, PW - 2 * M, 36);
        float x = x0;
        for (int i = 0; i < header.Length; i++) { g.DrawString(header[i], fh, Brushes.White, x + 8, y + 8); x += w[i]; }
        y += 36;
        using var ink = new SolidBrush(Ink);
        for (int r = 0; r < rows.Length; r++)
        {
            float h = minRow;
            for (int i = 0; i < rows[r].Length; i++) h = Math.Max(h, g.MeasureString(rows[r][i], fn, (int)(w[i] - 16)).Height + 14);
            x = x0;
            for (int i = 0; i < rows[r].Length; i++)
            {
                if (cellFill?.Invoke(r, i) is { } c) using (var cb = new SolidBrush(c)) g.FillRectangle(cb, x + 1, y + 1, w[i] - 2, h - 2);
                g.DrawString(rows[r][i], fn, ink, new RectangleF(x + 8, y + 7, w[i] - 16, h - 8));
                x += w[i];
            }
            g.DrawLine(line, x0, y + h, PW - M, y + h);
            y += h;
        }
        return y;
    }

    static void BarChart(Graphics g, float x, float y, float w, float h, List<(string Label, double Value, bool Highlight)> data)
    {
        if (data.Count == 0) return;
        double max = data.Max(d => d.Value) * 1.15;
        float bw = w / data.Count;
        using var fl = F(14);
        using var fv = F(14, true);
        using var axis = new Pen(Line);
        g.DrawLine(axis, x, y + h - 40, x + w, y + h - 40);
        for (int i = 0; i < data.Count; i++)
        {
            float bh = (float)((h - 70) * data[i].Value / max);
            float bx = x + i * bw + bw * 0.18f, by = y + h - 40 - bh;
            using (var b = new SolidBrush(data[i].Highlight ? Accent : Color.FromArgb(0x4E, 0x79, 0xA7))) g.FillRectangle(b, bx, by, bw * 0.64f, bh);
            var v = data[i].Value >= 10000 ? $"{data[i].Value / 10000:0.0}万" : $"{data[i].Value:#,0}";
            var vs = g.MeasureString(v, fv);
            using (var b = new SolidBrush(Ink)) g.DrawString(v, fv, b, bx + bw * 0.32f - vs.Width / 2, by - 22);
            var ls = g.MeasureString(data[i].Label, fl);
            using (var b = new SolidBrush(Muted)) g.DrawString(data[i].Label, fl, b, bx + bw * 0.32f - ls.Width / 2, y + h - 34);
        }
    }

    static string LevelLabel(HazardLevel l) => l switch
    {
        HazardLevel.None => "該当なし",
        HazardLevel.Low => "注意 (浅い・周辺)",
        HazardLevel.Medium => "該当",
        HazardLevel.High => "該当 (高い)",
        _ => "該当 (区分不明)",
    };

    static Color LevelColor(HazardLevel l) => l switch
    {
        HazardLevel.None => Color.FromArgb(0xE3, 0xF1, 0xE1),
        HazardLevel.Low => Color.FromArgb(0xFF, 0xF4, 0xC2),
        HazardLevel.Medium => Color.FromArgb(0xFF, 0xD8, 0xB0),
        HazardLevel.High => Color.FromArgb(0xFF, 0xB8, 0xB8),
        _ => Color.FromArgb(0xE6, 0xE6, 0xE6),
    };
}
