using System.Globalization;
using System.Text;

namespace BuildingSim.Core.Export;

/// <summary>
/// JPEG 画像を 1 ページずつ貼った PDF を作る (外部ライブラリなし)。
/// 見積書・別紙は画面と同じ描画で画像にしてから PDF にするので、見た目が画面と一致する。
/// </summary>
public static class PdfImageWriter
{
    /// <param name="pages">各ページの JPEG (DCT) バイト列と画素数</param>
    /// <param name="pageWidthPt">ページ幅 (pt)。A4 縦 = 595.28 x 841.89</param>
    public static byte[] Write(IReadOnlyList<(byte[] Jpeg, int Width, int Height)> pages, double pageWidthPt = 595.28, double pageHeightPt = 841.89,
        string title = "")
    {
        var ms = new MemoryStream();
        var offsets = new List<long>();
        void W(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        int NewObj() { offsets.Add(ms.Position); int id = offsets.Count; W($"{id} 0 obj\n"); return id; }
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        W("%PDF-1.4\n");
        ms.Write(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' }); // バイナリを含むことを示す慣例のコメント
        int n = pages.Count;
        // 1: Catalog, 2: Pages, 3: Info, 以降 ページごとに Page / Contents / Image の 3 オブジェクト
        int catalog = NewObj(); W("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        int pagesId = NewObj();
        var kids = string.Join(" ", Enumerable.Range(0, n).Select(i => $"{4 + i * 3} 0 R"));
        W($"<< /Type /Pages /Count {n} /Kids [{kids}] >>\nendobj\n");
        NewObj(); W($"<< /Producer (BuildingSim) /Title <{Utf16Hex(title)}> >>\nendobj\n");

        for (int i = 0; i < n; i++)
        {
            var (jpeg, w, h) = pages[i];
            int pageId = NewObj();
            W($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {N(pageWidthPt)} {N(pageHeightPt)}] " +
              $"/Resources << /XObject << /Im{i} {pageId + 2} 0 R >> >> /Contents {pageId + 1} 0 R >>\nendobj\n");
            var content = $"q {N(pageWidthPt)} 0 0 {N(pageHeightPt)} 0 0 cm /Im{i} Do Q\n";
            NewObj(); W($"<< /Length {content.Length} >>\nstream\n{content}endstream\nendobj\n");
            NewObj(); W($"<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
            ms.Write(jpeg, 0, jpeg.Length);
            W("\nendstream\nendobj\n");
        }

        long xref = ms.Position;
        W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {offsets.Count + 1} /Root {catalog} 0 R /Info 3 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    /// <summary>日本語タイトル用 (UTF-16BE の16進文字列、BOM 付き)。</summary>
    static string Utf16Hex(string s) => "FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s));
}
