using System.Drawing.Drawing2D;
using BuildingSim.Core.Cost;
using BuildingSim.Core.Model;
using BuildingSim.Core.Schedule;

namespace BuildingSim.App;

static partial class Drawings
{
    // =====================================================================================
    // 見積書 (A4 縦のイメージ)
    // =====================================================================================
    public static void PaintQuote(Graphics g, Rectangle r, BuildingModel m, EstimateResult e, ScheduleResult? s, string? attachment = null)
    {
        var p = m.Params;
        float h = r.Height - 20, w = h / 1.414f;
        if (w > r.Width - 20) { w = r.Width - 20; h = w * 1.414f; }
        var sheet = new RectangleF(r.X + (r.Width - w) / 2, r.Y + 10, w, h);
        using (var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillRectangle(shadow, sheet.X + 4, sheet.Y + 4, w, h);
        g.FillRectangle(Brushes.White, sheet);
        g.DrawRectangle(Pens.Silver, Rectangle.Round(sheet));

        float k = w / 600f; // 600px 幅を基準に文字を拡大縮小
        using var fTitle = new Font("Yu Mincho", 20 * k, FontStyle.Bold);
        using var fBig = new Font("Yu Gothic UI", 15 * k, FontStyle.Bold);
        using var fN = new Font("Yu Gothic UI", 8.5f * k);
        using var fB = new Font("Yu Gothic UI", 8.5f * k, FontStyle.Bold);
        using var fS = new Font("Yu Gothic UI", 7f * k);
        float x0 = sheet.X + 36 * k, x1 = sheet.Right - 36 * k, y = sheet.Y + 30 * k;

        var title = "御 見 積 書";
        var tsz = g.MeasureString(title, fTitle);
        g.DrawString(title, fTitle, Brushes.Black, sheet.X + (w - tsz.Width) / 2, y);
        y += tsz.Height + 2;
        g.DrawLine(Pens.Black, sheet.X + (w - tsz.Width) / 2 - 10, y, sheet.X + (w + tsz.Width) / 2 + 10, y);

        var today = DateTime.Today;
        string[] right = { $"見積日  {today:yyyy年M月d日}", $"見積番号  BS-{today:yyyyMMdd}-001", "有効期限  見積日より30日" };
        for (int i = 0; i < right.Length; i++)
        {
            var sz = g.MeasureString(right[i], fS);
            g.DrawString(right[i], fS, Brushes.Black, x1 - sz.Width, y + 8 * k + i * 13 * k);
        }
        y += 14 * k;
        g.DrawString("（学習用サンプル） 御中", fB, Brushes.Black, x0, y);
        g.DrawLine(Pens.Black, x0, y + 16 * k, x0 + 220 * k, y + 16 * k);
        y += 40 * k;

        string period = s == null ? "—" : $"{s.StartDate:yyyy年M月d日} 〜 {s.FinishDate:yyyy年M月d日}（約 {s.CalendarDays / 30.4:0.0} か月）";
        string[,] info =
        {
            { "件　名", $"{p.LocationName} {Catalog.Use(p.Use).Name} 新築工事" },
            { "工事概要", $"{Catalog.Structure(p.Structure).Name} 地上{p.Floors}階 {Catalog.ShapeName(p.Shape)}　建築面積 {m.BuildingArea:#,0.0}m²　延床面積 {m.TotalFloorArea:#,0.0}m²" },
            { "工　期", period },
            { "支払条件", "着工時 30% ／ 上棟時 30% ／ 竣工時 40%（例）" },
        };
        for (int i = 0; i < info.GetLength(0); i++)
        {
            g.DrawString(info[i, 0], fB, Brushes.Black, x0, y);
            g.DrawString(info[i, 1], fN, Brushes.Black, new RectangleF(x0 + 70 * k, y, x1 - x0 - 70 * k, 30 * k));
            y += 17 * k;
        }
        y += 8 * k;

        // 見積金額
        var box = new RectangleF(x0, y, x1 - x0, 34 * k);
        using (var bb = new SolidBrush(Color.FromArgb(0xF2, 0xF5, 0xFA))) g.FillRectangle(bb, box);
        using (var bp = new Pen(Color.FromArgb(40, 60, 100), 1.5f)) g.DrawRectangle(bp, Rectangle.Round(box));
        g.DrawString("御見積金額（税込）", fB, Brushes.Black, box.X + 10 * k, box.Y + 9 * k);
        var amount = $"¥{e.Total:#,0}-";
        var asz = g.MeasureString(amount, fBig);
        g.DrawString(amount, fBig, Brushes.Black, box.Right - asz.Width - 10 * k, box.Y + (box.Height - asz.Height) / 2);
        y += box.Height + 12 * k;

        // 内訳
        float c1 = x0, c2 = x1 - 160 * k, c3 = x1 - 60 * k, rowH = 13.5f * k;
        using var linePen = new Pen(Color.FromArgb(190, 190, 190), 0.8f);
        void Row(string a, double amt, string pct, Font f, bool line = true, bool shade = false)
        {
            if (shade) using (var sb = new SolidBrush(Color.FromArgb(0xF4, 0xF4, 0xF4))) g.FillRectangle(sb, c1, y, x1 - c1, rowH);
            g.DrawString(a, f, Brushes.Black, c1 + 4, y);
            var t = $"{amt:#,0}";
            g.DrawString(t, f, Brushes.Black, c3 - g.MeasureString(t, f).Width - 4, y);
            g.DrawString(pct, fS, Brushes.DimGray, c3 + 6, y + 1);
            if (line) g.DrawLine(linePen, c1, y + rowH, x1, y + rowH);
            y += rowH;
        }
        g.DrawString("工　種", fB, Brushes.Black, c1 + 4, y);
        g.DrawString("金額（円）", fB, Brushes.Black, c2 + 40 * k, y);
        g.DrawString("構成比", fB, Brushes.Black, c3 + 6, y);
        y += rowH;
        g.DrawLine(Pens.Black, c1, y, x1, y);
        foreach (var (cat, amt) in e.ByCategory()) Row(cat, amt, $"{amt / e.Subtotal:P1}", fN);
        g.DrawLine(Pens.Black, c1, y, x1, y);
        var st = e.Settings;
        Row("直接工事費 計", e.DirectCost, $"{e.DirectCost / e.Subtotal:P1}", fB, shade: true);
        Row($"共通仮設費（直接工事費 × {st.CommonTemporaryRate:P0}）", e.CommonTemporary, "", fN);
        Row($"現場管理費（上記計 × {st.SiteManagementRate:P0}）", e.SiteManagement, "", fN);
        Row($"一般管理費等（工事原価 × {st.GeneralAdminRate:P0}）", e.GeneralAdmin, "", fN);
        Row("工事価格（税抜）", e.Subtotal, "", fB, shade: true);
        Row($"消費税（{st.TaxRate:P0}）", e.Tax, "", fN);
        Row("合　計", e.Total, "", fB, shade: true);
        y += 10 * k;

        double refPrice = Estimator.StatisticsReferencePerM2(p.Structure);
        string[] notes =
        {
            $"床面積あたり {e.PerM2 / 10000:#,0.0} 万円/m²（坪あたり {e.PerTsubo / 10000:#,0.0} 万円）　統計の目安 約 {refPrice / 10000:0} 万円/m²",
            "備考: 本見積は 3D モデルの寸法から係数で数量を概算した学習用のサンプルです。",
            "　　　設計図書に基づくものではなく、実際の工事・契約には使用できません。",
            Estimator.StatisticsNote,
        };
        if (attachment != null) notes = notes.Prepend("添付: " + attachment).ToArray();
        foreach (var n in notes)
        {
            g.DrawString(n, fS, Brushes.DimGray, new RectangleF(x0, y, x1 - x0, 30 * k));
            y += 12 * k;
        }

        // 学習用の印
        var stamp = new RectangleF(x1 - 60 * k, y + 6 * k, 52 * k, 52 * k); // 備考の下 (右上の見積番号と重ならない位置)
        using (var sp = new Pen(Color.FromArgb(200, 210, 40, 40), 2f)) g.DrawEllipse(sp, stamp);
        using (var sf = new Font("Yu Mincho", 9 * k, FontStyle.Bold))
        {
            var ssz = g.MeasureString("学習用", sf);
            using var sb = new SolidBrush(Color.FromArgb(200, 210, 40, 40));
            g.DrawString("学習用", sf, sb, stamp.X + (stamp.Width - ssz.Width) / 2, stamp.Y + (stamp.Height - ssz.Height) / 2);
        }
    }

    // =====================================================================================
    // ガントチャート
    // =====================================================================================
    public static Color GroupColor(string group) => group switch
    {
        "仮設" => Color.FromArgb(0x9A, 0xA0, 0xA8),
        "土工事" => Color.FromArgb(0xA6, 0x7C, 0x52),
        "杭・基礎" => Color.FromArgb(0xC2, 0x9B, 0x62),
        "躯体" => Color.FromArgb(0x4E, 0x79, 0xA7),
        "屋根・外装" => Color.FromArgb(0x3E, 0xA3, 0x9A),
        "設備" => Color.FromArgb(0x8E, 0x6B, 0xB5),
        "内装" => Color.FromArgb(0xF2, 0x8E, 0x2B),
        "外構" => Color.FromArgb(0x59, 0xA1, 0x4F),
        _ => Color.FromArgb(0x55, 0x55, 0x55),
    };

    public static void PaintGantt(Graphics g, Rectangle r, ScheduleResult s, DateTime viewDate)
    {
        const float labelW = 190, header = 62, footer = 40;
        var tasks = s.Tasks;
        float rowH = Math.Min(22, (r.Height - header - footer) / (float)tasks.Count);
        var t0 = s.StartDate.AddDays(-5);
        var t1 = s.FinishDate.AddDays(8);
        float x0 = r.X + labelW, x1 = r.Right - 12;
        float X(DateTime d) => x0 + (float)((d - t0).TotalDays / (t1 - t0).TotalDays) * (x1 - x0);

        g.DrawString($"工程表  着工 {s.StartDate:yyyy/M/d} → 竣工 {s.FinishDate:yyyy/M/d}   {s.TotalWorkdays} 稼働日 (暦 {s.CalendarDays} 日 / 約 {s.CalendarDays / 30.4:0.0} か月)",
            Bold, Brushes.Black, r.X + 8, r.Y + 4);
        if (s.ForecastDelay > 0.5)
            g.DrawString($"⚠ 基準日 {s.Settings.StatusDate:M/d} 時点でクリティカルパスが遅れています: 竣工の遅れ見込み 約 {Math.Ceiling(s.ForecastDelay)} 稼働日",
                Normal, Brushes.Firebrick, r.X + 8, r.Y + 23);

        // 月の目盛 (ラベルが重ならないよう間引く)
        float top = r.Y + header, bottom = top + rowH * tasks.Count;
        using var monthPen = new Pen(Color.FromArgb(215, 220, 228));
        float lastLabel = float.MinValue;
        for (var m = new DateTime(t0.Year, t0.Month, 1).AddMonths(1); m < t1; m = m.AddMonths(1))
        {
            float x = X(m);
            g.DrawLine(monthPen, x, top - 4, x, bottom);
            string label = m.Month == 1 || lastLabel == float.MinValue ? $"{m:yyyy/M}" : $"{m.Month}月";
            if (x - lastLabel < g.MeasureString(label, Small).Width + 4) continue;
            g.DrawString(label, Small, Brushes.DimGray, x + 2, top - 18);
            lastLabel = x;
        }

        using var critPen = new Pen(Color.Crimson, 1.6f);
        for (int i = 0; i < tasks.Count; i++)
        {
            var t = tasks[i];
            float y = top + rowH * i;
            if (i % 2 == 0) using (var zb = new SolidBrush(Color.FromArgb(0xF7, 0xF8, 0xFA))) g.FillRectangle(zb, r.X, y, r.Width, rowH);
            using (var f = new Font("Yu Gothic UI", Math.Min(9f, rowH * 0.55f), t.Critical ? FontStyle.Bold : FontStyle.Regular))
                g.DrawString(t.Name, f, t.Critical ? Brushes.Firebrick : Brushes.Black, new RectangleF(r.X + 6, y + (rowH - f.Height) / 2, labelW - 10, rowH));
            float bx0 = X(t.Start), bx1 = X(t.Finish.AddDays(1));
            var bar = new RectangleF(bx0, y + rowH * 0.2f, Math.Max(2, bx1 - bx0), rowH * 0.6f);
            var gc = GroupColor(t.Group);
            using (var light = new SolidBrush(Color.FromArgb(110, gc))) g.FillRectangle(light, bar);
            if (t.Actual > 0)
                using (var dark = new SolidBrush(gc)) g.FillRectangle(dark, bar.X, bar.Y, bar.Width * (float)t.Actual, bar.Height);
            if (t.Critical) g.DrawRectangle(critPen, bar.X, bar.Y, bar.Width, bar.Height);
            else g.DrawRectangle(Pens.Gray, bar.X, bar.Y, bar.Width, bar.Height);
            if (t.Float > 0 && rowH >= 12)
            {
                // 余裕日数 (トータルフロート) を細い線で
                float fx = X(s.Calendar.DateOf(t.LF - 1).AddDays(1));
                using var fp = new Pen(Color.FromArgb(150, 120, 120, 120)) { DashStyle = DashStyle.Dot };
                g.DrawLine(fp, bar.Right, bar.Y + bar.Height / 2, fx, bar.Y + bar.Height / 2);
            }
        }
        g.DrawLine(Pens.Silver, x0, top - 4, x0, bottom);

        // 基準日・表示日 (ラベルは表の下)
        using (var sp = new Pen(Color.Crimson, 1.5f) { DashStyle = DashStyle.Dash })
        {
            float xs = X(s.Settings.StatusDate.Date.AddDays(1));
            g.DrawLine(sp, xs, top - 4, xs, bottom + 4);
            var label = $"基準日 {s.Settings.StatusDate:M/d}";
            g.DrawString(label, Small, Brushes.Crimson, xs - g.MeasureString(label, Small).Width - 2, bottom + 3); // 線の左 (表示日は右)
        }
        using (var vp = new Pen(Color.ForestGreen, 1.5f))
        {
            float xv = X(viewDate.Date.AddDays(1));
            g.DrawLine(vp, xv, top - 4, xv, bottom + 4);
            g.DrawString($"表示日 {viewDate:M/d}", Small, Brushes.ForestGreen, xv + 2, bottom + 3);
        }

        float ly = bottom + 20, lx = r.X + 8;
        foreach (var grp in new[] { "仮設", "土工事", "杭・基礎", "躯体", "屋根・外装", "設備", "内装", "外構" })
        {
            using var b = new SolidBrush(GroupColor(grp));
            g.FillRectangle(b, lx, ly + 3, 12, 9);
            g.DrawString(grp, Small, Brushes.Black, lx + 14, ly);
            lx += g.MeasureString(grp, Small).Width + 26;
        }
        g.DrawRectangle(critPen, lx, ly + 2, 14, 10); g.DrawString("クリティカルパス", Small, Brushes.Firebrick, lx + 18, ly); lx += 110;
        g.DrawString("濃い部分 = 実績進捗 / 点線 = 余裕日数", Small, Brushes.DimGray, lx, ly);
    }

    // =====================================================================================
    // 出来高 S カーブ
    // =====================================================================================
    public static void PaintSCurve(Graphics g, Rectangle r, ScheduleResult s, DateTime viewDate)
    {
        var area = new RectangleF(r.X + 46, r.Y + 44, r.Width - 64, r.Height - 80);
        var curve = s.PlannedCurve();
        var t0 = curve[0].Date; var t1 = curve[^1].Date.AddDays(1);
        float X(DateTime d) => area.Left + (float)((d - t0).TotalDays / Math.Max(1, (t1 - t0).TotalDays)) * area.Width;
        float Y(double v) => area.Bottom - (float)v * area.Height;

        for (int i = 0; i <= 4; i++)
        {
            g.DrawLine(Pens.Gainsboro, area.Left, Y(i / 4.0), area.Right, Y(i / 4.0));
            g.DrawString($"{i * 25}%", Small, Brushes.DimGray, area.Left - 40, Y(i / 4.0) - 7);
        }
        g.DrawString($"{t0.AddDays(1):yy/M/d}", Small, Brushes.DimGray, area.Left - 10, area.Bottom + 4);
        var endLabel = $"{t1.AddDays(-1):yy/M/d}";
        g.DrawString(endLabel, Small, Brushes.DimGray, area.Right - g.MeasureString(endLabel, Small).Width + 10, area.Bottom + 4);
        using (var pen = new Pen(Color.FromArgb(0x2C, 0x7F, 0xD8), 2f))
            g.DrawLines(pen, curve.Select(c => new PointF(X(c.Date.AddDays(1)), Y(c.Value))).ToArray());
        g.DrawRectangle(Pens.Gray, Rectangle.Round(area));

        var status = s.Settings.StatusDate.Date;
        double pv = s.PlannedValueAt(status), ev = s.EarnedValue;
        float xs = X(status.AddDays(1));
        using (var sp = new Pen(Color.Crimson, 1.2f) { DashStyle = DashStyle.Dash }) g.DrawLine(sp, xs, area.Top, xs, area.Bottom);
        using (var vp = new Pen(Color.ForestGreen, 1.2f)) g.DrawLine(vp, X(viewDate.Date.AddDays(1)), area.Top, X(viewDate.Date.AddDays(1)), area.Bottom);
        g.FillEllipse(Brushes.RoyalBlue, xs - 4, Y(pv) - 4, 8, 8);
        g.FillEllipse(Brushes.Crimson, xs - 5, Y(ev) - 5, 10, 10);

        double spi = pv > 0 ? ev / pv : 1;
        g.DrawString("出来高 S カーブ (直接工事費ベース)", Bold, Brushes.Black, r.X + 8, r.Y + 4);
        g.DrawString($"基準日 {status:M/d}: 予定 {pv:P1} ／ 実績 {ev:P1}   SPI {spi:0.00}" + (spi < 0.95 ? " (遅れ)" : spi > 1.05 ? " (先行)" : ""),
            Normal, spi < 0.95 ? Brushes.Firebrick : Brushes.Black, r.X + 8, r.Y + 22);
    }
}
