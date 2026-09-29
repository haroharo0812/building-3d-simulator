using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace BuildingSim.Core.PublicData;

/// <summary>
/// 総務省の統計表 (xlsx) を読むための最小限のリーダー。1 枚目のシートのセルを文字列として返す。
/// (xlsx は ZIP の中に XML が入った形式。共有文字列 sharedStrings.xml と 1 枚目のシートだけを読む)
/// </summary>
public static class XlsxReader
{
    static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static List<string?[]> ReadFirstSheet(byte[] xlsx, int maxColumns = 40)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
            foreach (var si in Stream(ss.Open(), "si")) shared.Add(Text(si));

        var rows = new List<string?[]>();
        foreach (var rowEl in Stream(zip.GetEntry(FirstSheetPath(zip))!.Open(), "row"))
        {
            int idx = int.TryParse((string?)rowEl.Attribute("r"), out var rr) ? rr - 1 : rows.Count;
            while (rows.Count < idx) rows.Add(new string?[maxColumns]); // 空行を詰める
            var row = new string?[maxColumns];
            int next = 0;
            foreach (var c in rowEl.Elements(S + "c"))
            {
                int col = ColumnIndex((string?)c.Attribute("r"));
                if (col < 0) col = next;
                next = col + 1;
                string? t = (string?)c.Attribute("t");
                string? value = t == "inlineStr" ? Text(c.Element(S + "is")!) : (string?)c.Element(S + "v");
                if (t == "s" && int.TryParse(value, out var si) && si < shared.Count) value = shared[si];
                if (col < maxColumns) row[col] = value;
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>巨大な XML を 1 要素ずつ読む (シート全体を DOM に載せない)。</summary>
    static IEnumerable<XElement> Stream(Stream s, string localName)
    {
        using var r = XmlReader.Create(s);
        r.MoveToContent();
        while (!r.EOF)
        {
            if (r.NodeType == XmlNodeType.Element && r.LocalName == localName)
                yield return (XElement)XNode.ReadFrom(r);
            else r.Read();
        }
    }

    /// <summary>&lt;si&gt; や &lt;is&gt; の文字列。ふりがな (&lt;rPh&gt;) は除く。</summary>
    static string Text(XElement e) =>
        string.Concat(e.Descendants(S + "t").Where(t => t.Parent?.Name != S + "rPh").Select(t => t.Value));

    static string FirstSheetPath(ZipArchive zip)
    {
        var wb = zip.GetEntry("xl/workbook.xml");
        var rels = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (wb != null && rels != null)
        {
            var rid = (string?)XDocument.Load(wb.Open()).Descendants(S + "sheet").FirstOrDefault()?.Attribute(R + "id");
            var target = XDocument.Load(rels.Open()).Root!.Elements().FirstOrDefault(x => (string?)x.Attribute("Id") == rid)?.Attribute("Target")?.Value;
            if (target != null)
            {
                target = target.TrimStart('/');
                return target.StartsWith("xl/") ? target : "xl/" + target;
            }
        }
        return "xl/worksheets/sheet1.xml";
    }

    public static int ColumnIndex(string? cellRef)
    {
        if (string.IsNullOrEmpty(cellRef)) return -1;
        int col = 0;
        foreach (char ch in cellRef)
        {
            if (ch < 'A' || ch > 'Z') break;
            col = col * 26 + (ch - 'A' + 1);
        }
        return col - 1;
    }
}
