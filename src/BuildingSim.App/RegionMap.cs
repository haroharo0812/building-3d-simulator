using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using BuildingSim.Core.PublicData;

namespace BuildingSim.App;

/// <summary>地理院タイル (淡色地図) を並べた位置図。ハザードマップのタイルを半透明で重ねることもできる。</summary>
static class RegionMap
{
    public static async Task<Bitmap> BuildAsync(PublicDataClient client, double lat, double lon, int z, int width, int height, string[]? overlayLayers = null)
    {
        var (cx, cy) = TileMath.ToPixel(lat, lon, z);
        double left = cx - width / 2.0, top = cy - height / 2.0;
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(0xF2, 0xF2, 0xEE));
        g.InterpolationMode = InterpolationMode.NearestNeighbor;

        async Task DrawLayer(string urlFormat, string layer, float alpha)
        {
            int tx0 = (int)Math.Floor(left / 256), tx1 = (int)Math.Floor((left + width) / 256);
            int ty0 = (int)Math.Floor(top / 256), ty1 = (int)Math.Floor((top + height) / 256);
            using var attr = new ImageAttributes();
            attr.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                {
                    byte[]? bytes;
                    try { bytes = await client.GetTileAsync(urlFormat, layer, z, tx, ty); }
                    catch { continue; } // 地図が欠けても資料は作る
                    if (bytes == null) continue;
                    using var ms = new MemoryStream(bytes);
                    using var tile = Image.FromStream(ms);
                    var dest = new Rectangle((int)Math.Round(tx * 256 - left), (int)Math.Round(ty * 256 - top), 256, 256);
                    g.DrawImage(tile, dest, 0, 0, 256, 256, GraphicsUnit.Pixel, attr);
                }
        }

        await DrawLayer(PublicDataClient.GsiPaleTileUrl, "", 1f);
        foreach (var layer in overlayLayers ?? Array.Empty<string>())
            await DrawLayer(PublicDataClient.HazardTileUrl, layer, 0.62f);

        // 計画地の印
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float mx = width / 2f, my = height / 2f;
        using (var halo = new SolidBrush(Color.FromArgb(120, 255, 255, 255))) g.FillEllipse(halo, mx - 20, my - 20, 40, 40);
        using (var pen = new Pen(Color.FromArgb(200, 30, 30), 4)) g.DrawEllipse(pen, mx - 13, my - 13, 26, 26);
        g.FillEllipse(Brushes.Firebrick, mx - 5, my - 5, 10, 10);

        // 縮尺バー
        double mpp = TileMath.MetersPerPixel(lat, z);
        double[] cands = { 50, 100, 200, 250, 500, 1000, 2000 };
        double len = cands.LastOrDefault(c => c / mpp < width * 0.25, 50);
        float px = (float)(len / mpp);
        using (var bg = new SolidBrush(Color.FromArgb(210, 255, 255, 255))) g.FillRectangle(bg, 12, height - 44, px + 70, 32);
        g.FillRectangle(Brushes.Black, 22, height - 24, px, 5);
        using (var f = new Font("Yu Gothic UI", 13, GraphicsUnit.Pixel))
            g.DrawString(len >= 1000 ? $"{len / 1000:0.#} km" : $"{len:0} m", f, Brushes.Black, 26 + px, height - 34);
        using (var f = new Font("Yu Gothic UI", 12, GraphicsUnit.Pixel))
        using (var bg = new SolidBrush(Color.FromArgb(210, 255, 255, 255)))
        {
            var credit = overlayLayers is { Length: > 0 } ? "地理院タイル (淡色地図) / ハザードマップポータルサイト" : "地理院タイル (淡色地図)";
            var sz = g.MeasureString(credit, f);
            g.FillRectangle(bg, width - sz.Width - 10, height - sz.Height - 6, sz.Width + 8, sz.Height + 4);
            g.DrawString(credit, f, Brushes.DimGray, width - sz.Width - 6, height - sz.Height - 4);
        }
        return bmp;
    }
}
