using System.IO.Compression;
using System.Net;
using System.Text;
using BuildingSim.Core.Export;
using BuildingSim.Core.PublicData;

namespace BuildingSim.Tests;

/// <summary>地域情報 (見積書の別紙) の取得・解釈。ネットに繋がず、実際の応答と同じ形のデータで確かめる。</summary>
public class RegionTests
{
    // ================================================================== PNG
    static byte[] Png(int w, int h, int colorType, int depth, Func<int, byte[]> row, byte[]? plte = null, byte[]? trns = null, byte filter = 0)
    {
        var ms = new MemoryStream();
        ms.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            ms.Write(new[] { (byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length });
            ms.Write(Encoding.ASCII.GetBytes(type));
            ms.Write(data);
            ms.Write(new byte[4]); // CRC はデコーダが見ないので 0
        }
        Chunk("IHDR", new byte[] { 0, 0, 0, (byte)w, 0, 0, 0, (byte)h, (byte)depth, (byte)colorType, 0, 0, 0 });
        if (plte != null) Chunk("PLTE", plte);
        if (trns != null) Chunk("tRNS", trns);
        var raw = new MemoryStream();
        for (int y = 0; y < h; y++) { raw.WriteByte(filter); raw.Write(row(y)); }
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Fastest, true)) zs.Write(raw.ToArray());
        Chunk("IDAT", z.ToArray());
        Chunk("IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    [Fact]
    public void PNGのRGBAを読める()
    {
        var png = Png(2, 2, 6, 8, y => y == 0 ? new byte[] { 255, 183, 183, 255, 0, 0, 0, 0 } : new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        var img = PngDecoder.Decode(png);
        Assert.Equal((255, 183, 183, 255), img.Pixel(0, 0));
        Assert.Equal(0, img.Pixel(1, 0).A);
        Assert.Equal((5, 6, 7, 8), img.Pixel(1, 1));
    }

    [Fact]
    public void PNGのSubフィルタを戻せる()
    {
        // Sub フィルタ: 各バイトは左隣 (1画素前) との差
        var png = Png(2, 1, 6, 8, _ => new byte[] { 10, 20, 30, 255, 5, 5, 5, 0 }, filter: 1);
        var img = PngDecoder.Decode(png);
        Assert.Equal((10, 20, 30, 255), img.Pixel(0, 0));
        Assert.Equal((15, 25, 35, 255), img.Pixel(1, 0)); // 255 + 0 → 255 (byte の桁あふれで 255)
    }

    [Fact]
    public void PNGの4ビットパレットと透過を読める()
    {
        var plte = new byte[] { 0, 0, 0, 230, 200, 50, 165, 0, 33 };
        var png = Png(3, 1, 3, 4, _ => new byte[] { 0x12, 0x00 }, plte, trns: new byte[] { 0 });
        var img = PngDecoder.Decode(png);
        Assert.Equal((230, 200, 50, 255), img.Pixel(0, 0));
        Assert.Equal((165, 0, 33, 255), img.Pixel(1, 0));
        Assert.Equal(0, img.Pixel(2, 0).A); // 0 番は tRNS で透明
    }

    [Fact]
    public void 緯度経度から地図タイルの位置を求める()
    {
        var (x, y) = TileMath.ToPixel(35.6816, 139.7672, 15);
        Assert.Equal(29105, (int)(x / 256));
        Assert.Equal(12903, (int)(y / 256));
        Assert.InRange(TileMath.MetersPerPixel(35.68, 16), 1.9, 2.0);
    }

    // ================================================================== xlsx
    static byte[] Xlsx(string sheetXml, string sharedXml)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Add(string name, string body) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(body); }
            Add("xl/workbook.xml", """<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="s" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            Add("xl/_rels/workbook.xml.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="x" Target="worksheets/data.xml"/></Relationships>""");
            Add("xl/sharedStrings.xml", sharedXml);
            Add("xl/worksheets/data.xml", sheetXml);
        }
        return ms.ToArray();
    }

    [Fact]
    public void xlsxの共有文字列_数値_インライン文字列_空行を読める()
    {
        const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var shared = $"""<sst xmlns="{ns}"><si><t>団体コード</t></si><si><r><t>千代田</t></r><r><t>区</t></r><rPh><t>チヨダ</t></rPh></si></sst>""";
        var sheet = $"""<worksheet xmlns="{ns}"><sheetData><row r="1"><c r="A1" t="s"><v>0</v></c></row><row r="3"><c r="A3"><v>131016</v></c><c r="C3" t="s"><v>1</v></c><c r="D3" t="inlineStr"><is><t>男</t></is></c><c r="AA3"><v>1.5</v></c></row></sheetData></worksheet>""";
        var rows = XlsxReader.ReadFirstSheet(Xlsx(sheet, shared));
        Assert.Equal(3, rows.Count);
        Assert.Equal("団体コード", rows[0][0]);
        Assert.Null(rows[1][0]);                 // 2 行目は空行
        Assert.Equal("131016", rows[2][0]);
        Assert.Equal("千代田区", rows[2][2]);     // ふりがなは含めない
        Assert.Equal("男", rows[2][3]);
        Assert.Equal("1.5", rows[2][26]);        // AA 列
        Assert.Equal(26, XlsxReader.ColumnIndex("AA3"));
    }

    // ================================================================== 総務省
    [Fact]
    public void 総務省のページから市区町村別の表を見つける()
    {
        const string html = """
            <h2>令和8年1月1日現在</h2>
            <a href="/main_content/000892948.xlsx">【総計】令和8年住民基本台帳人口・世帯数、令和7年人口動態（都道府県別）</a>
            <a href="/main_content/000892952.xlsx">【総計】令和8年住民基本台帳人口・世帯数、令和7年人口動態（市区町村別）</a>
            <a href="/main_content/000892953.xlsx">【総計】令和8住民基本台帳年齢階級別人口（市区町村別）</a>
            <a href="/main_content/000892956.xlsx">【日本人住民】令和8年住民基本台帳人口・世帯数、令和7年人口動態（市区町村別）</a>
            """;
        var l = PublicDataClient.ParseSoumuLinks(html);
        Assert.Equal("https://www.soumu.go.jp/main_content/000892952.xlsx", l.PopulationXlsx);
        Assert.Equal("https://www.soumu.go.jp/main_content/000892953.xlsx", l.AgeXlsx);
        Assert.Equal("令和8年1月1日", l.AsOf);
        Assert.Throws<InvalidOperationException>(() => PublicDataClient.ParseSoumuLinks("<p>なし</p>"));
    }

    internal static List<string?[]> PopulationRows() => new()
    {
        Row("令和8年1月1日住民基本台帳人口・世帯数、令和7年（1月1日から同年12月31日まで）人口動態（市区町村別）（総計）"),
        Row(), Row(), Row(), Row(), Row("団体コード", "都道府県名", "市区町村名"),
        Row("-", "合計", "-", "60396714", "63370904", "123767642", "61747140", "5187655", "861445", "6049100", "693302", "60256", "6802658", "5212518", "412838", "5625356", "1602584", "137766", "7365706", "-563048", "-0.45", "-909282", "-0.73", "346234", "0.28"),
        Row("131016", "東京都", "千代田区", "34000", "35139", "69139", "39737", "7500", "541", "8041", "549", "10", "8600", "7000", "588", "7588", "463", "5", "8056", "544", "0.44", "86", "0.12", "458", "0.32"),
    };

    internal static List<string?[]> AgeRows() => new()
    {
        Row("年齢別人口"), Row(), Row("団体コード"),
        Row(new[] { "-", "合計", "-", "計", "100" }.Concat(Enumerable.Repeat("5", 13)).Concat(Enumerable.Repeat("5", 8)).ToArray()),
        Row(new[] { "131016", "東京都", "千代田区", "計", "69139" }.Concat(new[] { "3000", "3000", "2000" }).Concat(Enumerable.Repeat("4000", 10)).Concat(Enumerable.Repeat("1500", 8)).ToArray()),
        Row(new[] { "131016", "東京都", "千代田区", "男", "34000" }.Concat(Enumerable.Repeat("1", 21)).ToArray()),
    };

    static string?[] Row(params string?[] cells)
    {
        var r = new string?[40];
        cells.CopyTo(r, 0);
        return r;
    }

    [Fact]
    public void 住民基本台帳の人口と人口動態を市区町村コードで読む()
    {
        var s = PublicDataClient.ParseSoumuPopulation(PopulationRows(), "13101");
        Assert.Equal("令和8年1月1日", s.AsOf);
        Assert.Equal("令和7年 (1月1日〜12月31日)", s.MovementPeriod);
        Assert.Equal(69139, s.Total);
        Assert.Equal(39737, s.Households);
        Assert.Equal((549, 463, 8041, 7588), (s.Births, s.Deaths, s.MovedIn, s.MovedOut));
        Assert.Equal(0.44, s.ChangeRate, 6);
        Assert.Equal(-0.45, s.NationalChangeRate, 6);
        Assert.Equal(123767642.0 / 61747140, s.NationalPersonsPerHousehold, 6);
        Assert.Throws<InvalidOperationException>(() => PublicDataClient.ParseSoumuPopulation(PopulationRows(), "99999"));

        PublicDataClient.ParseSoumuAge(AgeRows(), "13101", s);
        Assert.Equal(21, s.AgeGroups.Length);
        Assert.Equal(8000, s.Under15);
        Assert.Equal(12000, s.Age65Plus);            // 65歳以上 = 8 区分 × 1500
        Assert.Equal(12000.0 / 60000, s.AgedRatio, 6);
        Assert.Equal(40.0 / 105, s.NationalAgedRatio, 6);
    }

    [Fact]
    public void 国勢調査のSPARQL結果を年ごとにまとめる_変数名は大文字でもよい()
    {
        const string p = "http://data.e-stat.go.jp/lod/ontology/g00200502/code/indicator-";
        string B(string ind, string y, string v) =>
            "{\"IND\":{\"type\":\"uri\",\"value\":\"" + p + ind + "\"},\"Y\":{\"type\":\"literal\",\"value\":\"" + y + "\"},\"V\":{\"type\":\"literal\",\"value\":\"" + v + "\"}}";
        var json = "{\"head\":{\"vars\":[\"IND\",\"Y\",\"V\"]},\"results\":{\"bindings\":[" +
                   string.Join(",", B("A1101", "2015", "58406"), B("A1303", "2015", "10286"), B("A1101", "2010", "47115"), B("A1301", "2010", "5055")) + "]}}";
        var list = PublicDataClient.ParseCensusSparql(json);
        Assert.Equal(new[] { 2010, 2015 }, list.Select(c => c.Year));
        Assert.Equal(58406, list[1].Total);
        Assert.Equal(10286, list[1].Aged);
        Assert.Equal(5055, list[0].Under15);
    }

    // ================================================================== 逆ジオコーダ・駅
    [Fact]
    public void 逆ジオコーダから市区町村コードと町字を読む()
    {
        Assert.Equal(("13101", "丸の内一丁目"), PublicDataClient.ParseReverseGeocode("""{"results":{"muniCd":"13101","lv01Nm":"丸の内一丁目"}}"""));
        Assert.Throws<InvalidOperationException>(() => PublicDataClient.ParseReverseGeocode("""{"results":null}"""));
    }

    [Fact]
    public void 駅は駅名でまとめ路線を並べ徒歩分数は80mで1分()
    {
        const string json = """
            {"response":{"station":[
            {"name":"東京","line":"JR山手線","distance":"100m"},{"name":"東京","line":"丸ノ内線","distance":"120m"},
            {"name":"大手町","line":"東西線","distance":"1.2km"}]}}
            """;
        var s = PublicDataClient.ParseHeartRails(json);
        Assert.Equal(2, s.Count);
        Assert.Equal("東京駅", s[0].Name);
        Assert.Equal("JR山手線・丸ノ内線", s[0].Lines);
        Assert.Equal(1200, s[1].DistanceM);
        Assert.Equal(2, new StationAccess("a", "", 81).WalkMinutes);
        Assert.Equal(1, new StationAccess("a", "", 80).WalkMinutes);
        Assert.Equal(15, s[1].WalkMinutes);
    }

    // ================================================================== 周辺施設・周辺環境
    [Fact]
    public void 周辺施設と説明が必要になりうる施設を距離つきで分類する()
    {
        double lat = 35.0, lon = 135.0, d = 1 / 110574.0, e = 1 / (111320 * Math.Cos(35 * Math.PI / 180));
        string Pt(double north, double east) => $$"""{"lat":{{lat + north * d}},"lon":{{lon + east * e}}}""";
        var json = $$$"""
            {"elements":[
              {"type":"node","lat":{{{lat + 300 * d}}},"lon":{{{lon}}},"tags":{"amenity":"school","name":"市立第一小学校"}},
              {"type":"node","lat":{{{lat + 900 * d}}},"lon":{{{lon}}},"tags":{"amenity":"school","name":"市立第二小学校"}},
              {"type":"node","lat":{{{lat + 200 * d}}},"lon":{{{lon}}},"tags":{"shop":"convenience","name":"コンビニA"}},
              {"type":"node","lat":{{{lat + 100 * d}}},"lon":{{{lon}}},"tags":{"highway":"bus_stop"}},
              {"type":"way","tags":{"landuse":"cemetery"},"geometry":[{{{Pt(-50, -50)}}},{{{Pt(-50, 50)}}},{{{Pt(50, 50)}}},{{{Pt(50, -50)}}},{{{Pt(-50, -50)}}}]},
              {"type":"way","tags":{"railway":"rail","name":"本線"},"geometry":[{{{Pt(60, -500)}}},{{{Pt(60, 500)}}}]},
              {"type":"way","tags":{"power":"line"},"geometry":[{{{Pt(400, -500)}}},{{{Pt(400, 500)}}}]},
              {"type":"node","lat":{{{lat + 600 * d}}},"lon":{{{lon}}},"tags":{"tourism":"museum","name":"郷土資料館"}}
            ]}
            """;
        var r = new RegionReport { Latitude = lat, Longitude = lon };
        RegionCollector.ApplySurroundings(r, json);
        var school = r.Facilities.Single(f => f.Category == "小学校");
        Assert.Equal("市立第一小学校", school.NearestName);
        Assert.InRange(school.NearestM!.Value, 295, 305);
        Assert.Equal(2, school.CountWithin1km);
        Assert.Null(r.Facilities.Single(f => f.Category == "病院").NearestName);
        Assert.Equal(1, r.BusStopsWithin400m);
        Assert.Equal("郷土資料館", r.Landmarks.Single().Name);

        Assert.Equal(0, r.Nuisances.Single(n => n.Kind == "墓地").DistanceM);          // 墓地の敷地の中
        Assert.InRange(r.Nuisances.Single(n => n.Kind.StartsWith("鉄道")).DistanceM, 58, 62); // 線までの最短距離
        Assert.DoesNotContain(r.Nuisances, n => n.Kind == "高圧送電線");                   // 400m 先は 150m の対象外
    }

    // ================================================================== ハザード
    [Theory]
    [InlineData(255, 216, 192, "浸水深 1.0〜3.0m", HazardLevel.Medium)]
    [InlineData(255, 183, 183, "浸水深 3.0〜5.0m", HazardLevel.High)]
    [InlineData(255, 255, 179, "浸水深 0.3m未満", HazardLevel.Low)]
    [InlineData(10, 200, 10, "区域内 (凡例外の色)", HazardLevel.Unknown)]
    public void 浸水深は凡例の色で判定する(byte r, byte g, byte b, string label, HazardLevel level)
    {
        var layer = RegionCollector.HazardLayers[0];
        var c = RegionCollector.ClassifyColor(layer, new PngColor(r, g, b, 255));
        Assert.Equal(label, c.Label);
        Assert.Equal(level, c.Level);
        Assert.Equal(HazardLevel.None, RegionCollector.ClassifyColor(layer, new PngColor(255, 183, 183, 0)).Level);
    }

    [Fact]
    public void 土砂災害は赤ならレッドゾーン_黄ならイエローゾーン()
    {
        var layer = RegionCollector.HazardLayers.First(l => l.Id == "05_dosekiryukeikaikuiki");
        Assert.StartsWith("特別警戒区域", RegionCollector.ClassifyColor(layer, new PngColor(165, 0, 33, 255)).Label);
        Assert.StartsWith("警戒区域", RegionCollector.ClassifyColor(layer, new PngColor(230, 200, 50, 255)).Label);
    }

    [Fact]
    public void 計画地は区域外でも周囲にあれば注意として残す()
    {
        var layer = RegionCollector.HazardLayers[0];
        var none = default(PngColor);
        var deep = new PngColor(255, 145, 145, 255);
        var outside = RegionCollector.ClassifyHazard(layer, none, new() { none, deep });
        Assert.Equal("区域外", outside.AtPoint);
        Assert.Equal("浸水深 5.0〜10.0m", outside.NearbyMax);
        Assert.Equal(HazardLevel.Low, outside.Level);
        var inside = RegionCollector.ClassifyHazard(layer, deep, new() { deep });
        Assert.Equal(HazardLevel.High, inside.Level);
        Assert.Equal(HazardLevel.None, RegionCollector.ClassifyHazard(layer, none, new() { none }).Level);
    }

    // ================================================================== Wikipedia / Wikidata
    [Theory]
    [InlineData("札幌市中央区", new[] { "中央区 (東京都)", "中央区 (札幌市)", "札幌市" }, "中央区 (札幌市)")]
    [InlineData("広島市安佐南区", new[] { "広島市", "安佐南区", "安佐北区" }, "安佐南区")]
    [InlineData("千代田区", new[] { "千代田区", "千代田区立図書館" }, "千代田区")]
    [InlineData("軽井沢町", new[] { "軽井沢", "軽井沢町" }, "軽井沢町")]
    public void Wikipediaの記事は市区町村名で選ぶ(string city, string[] titles, string expected)
    {
        var json = "{\"query\":{\"search\":[" + string.Join(",", titles.Select(t => $"{{\"title\":\"{t}\"}}")) + "]}}";
        Assert.Equal(expected, PublicDataClient.PickWikiTitle(json, city));
    }

    [Fact]
    public void Wikipediaの冒頭節は文の切れ目で切る_Wikidataから面積と公式サイト()
    {
        var longText = string.Concat(Enumerable.Repeat("江東区は東京都の特別区である。", 60));
        var intro = PublicDataClient.ParseWikiIntro("{\"query\":{\"pages\":{\"1\":{\"extract\":\"" + longText + "\"}}}}");
        Assert.True(intro.Length <= 650);
        Assert.EndsWith("。", intro);

        var p = new RegionProfile();
        PublicDataClient.ApplyWikidata("""
            {"entities":{"Q1":{"claims":{
              "P856":[{"mainsnak":{"datavalue":{"value":"https://www.city.koto.lg.jp/"}}}],
              "P2046":[{"mainsnak":{"datavalue":{"value":{"amount":"+42.99","unit":"http://www.wikidata.org/entity/Q712226"}}}}]}}}}
            """, "Q1", p);
        Assert.Equal("https://www.city.koto.lg.jp/", p.OfficialSite);
        Assert.Equal(42.99, p.AreaKm2);
    }

    // ================================================================== 特徴の文章・確認事項
    [Fact]
    public void 地域の特徴を全国と比べた文にする()
    {
        var s = PublicDataClient.ParseSoumuPopulation(PopulationRows(), "13101");
        PublicDataClient.ParseSoumuAge(AgeRows(), "13101", s);
        var r = new RegionReport
        {
            Population = s,
            CensusHistory = { new CensusPoint(1980, 54801, 0, 0, 0, 0), new CensusPoint(2015, 58406, 0, 0, 0, 0) },
            Profile = new RegionProfile { AreaKm2 = 11.66 },
            Stations = { new StationAccess("東京駅", "JR山手線・JR中央線", 100) },
        };
        var t = RegionCollector.Characteristics(r);
        Assert.Contains(t, x => x.Contains("1980年") && x.Contains("+6.6%"));
        Assert.Contains(t, x => x.Contains("自然増") && x.Contains("転入超過"));
        Assert.Contains(t, x => x.Contains("高齢化率は 20.0%") && x.Contains("低い"));
        Assert.Contains(t, x => x.Contains("単身・少人数の世帯が多い"));
        Assert.Contains(t, x => x.Contains("5,930 人/km²") && x.Contains("市街地"));
        Assert.Contains(t, x => x.Contains("2 路線"));
    }

    [Fact]
    public void 自動で確認できない事項は要確認として確認先と一緒に並べる()
    {
        var list = RegionCollector.Checklist(new RegionReport { Prefecture = "東京都", City = "江東区" });
        Assert.Equal(10, list.Count);
        Assert.All(list, c => Assert.StartsWith("要確認", c.Status));
        Assert.Contains(list, c => c.Item.Contains("心理的瑕疵") && c.WhereToCheck.Contains("ガイドライン"));
        Assert.Contains(list, c => c.WhereToCheck.Contains("東京都江東区"));
    }

    // ================================================================== PDF
    [Fact]
    public void JPEGを貼ったPDFの構造が正しい()
    {
        var fake = new byte[] { 0xFF, 0xD8, 1, 2, 3, 0xFF, 0xD9 };
        var pdf = PdfImageWriter.Write(new[] { (fake, 10, 14), (fake, 10, 14) }, title: "御見積書");
        var text = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
        Assert.Contains("/Filter /DCTDecode", text);
        Assert.EndsWith("%%EOF\n", text);
        // xref の各オフセットが「n 0 obj」を指している
        int xref = int.Parse(text[(text.LastIndexOf("startxref") + 10)..].Split('\n')[0]);
        var entries = text[xref..].Split('\n').Skip(3).TakeWhile(l => l.EndsWith(" n ")).ToList();
        Assert.Equal(9, entries.Count); // Catalog, Pages, Info + 2 ページ × 3
        for (int i = 0; i < entries.Count; i++)
            Assert.StartsWith($"{i + 1} 0 obj", text[int.Parse(entries[i][..10])..]);
    }

    // ================================================================== 収集の全体 (偽のサーバーで)
    [Fact]
    public async Task 取得に失敗した情報源があっても他の情報はまとめられる()
    {
        var handler = new FakeServer();
        using var client = new PublicDataClient(new DataCache(Directory.CreateTempSubdirectory().FullName), handler);
        var r = await RegionCollector.CollectAsync(client, "東京都千代田区丸の内", 35.6816, 139.7672);

        Assert.Equal("13101", r.MuniCode);
        Assert.Equal("東京都千代田区", r.MunicipalityName);
        Assert.Equal(69139, r.Population!.Total);
        Assert.Equal(21, r.Population.AgeGroups.Length);
        Assert.Equal(3.5, r.Elevation);
        Assert.Equal("東京駅", r.Stations.Single().Name);
        Assert.Equal(6, r.Hazards.Count);
        Assert.All(r.Hazards, h => Assert.Equal("区域外", h.AtPoint));  // タイルが無い (404) = 区域なし
        Assert.Equal(10, r.Checklist.Count);
        // e-Stat と Overpass と Wikipedia は落としてある → エラーとして残り、ほかは続行
        Assert.Contains(r.Errors, e => e.StartsWith("人口の推移"));
        Assert.Contains(r.Errors, e => e.StartsWith("周辺施設"));
        Assert.Contains(r.Errors, e => e.StartsWith("地域の特色"));
        Assert.Contains(r.Sources, s => s.Name.Contains("住民基本台帳"));
        Assert.DoesNotContain(r.Sources, s => s.Name.Contains("OpenStreetMap"));
    }

    sealed class FakeServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var url = req.RequestUri!.ToString();
            HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
            HttpResponseMessage Bytes(byte[] b) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(b) };
            if (url.Contains("reverse-geocoder")) return Task.FromResult(Ok("""{"results":{"muniCd":"13101","lv01Nm":"丸の内一丁目"}}"""));
            if (url.Contains("getelevation")) return Task.FromResult(Ok("""{"elevation":3.5,"hsrc":"1m（レーザ）"}"""));
            if (url.Contains("jinkou_jinkoudoutai-setaisuu"))
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                var html = """<a href="/main_content/pop.xlsx">【総計】令和8年住民基本台帳人口・世帯数、令和7年人口動態（市区町村別）</a><a href="/main_content/age.xlsx">【総計】令和8住民基本台帳年齢階級別人口（市区町村別）</a>""";
                return Task.FromResult(Bytes(Encoding.GetEncoding(932).GetBytes(html)));
            }
            if (url.EndsWith("pop.xlsx")) return Task.FromResult(Bytes(ToXlsx(PopulationRows())));
            if (url.EndsWith("age.xlsx")) return Task.FromResult(Bytes(ToXlsx(AgeRows())));
            if (url.Contains("heartrails")) return Task.FromResult(Ok("""{"response":{"station":[{"name":"東京","line":"JR山手線","distance":"100m"}]}}"""));
            if (url.Contains("disaportaldata")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("no") });
        }

        static byte[] ToXlsx(List<string?[]> rows)
        {
            var sb = new StringBuilder("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            for (int i = 0; i < rows.Count; i++)
            {
                sb.Append($"<row r=\"{i + 1}\">");
                for (int c = 0; c < rows[i].Length; c++)
                    if (rows[i][c] is { } v)
                        sb.Append($"<c r=\"{(c < 26 ? ((char)('A' + c)).ToString() : "A" + (char)('A' + c - 26))}{i + 1}\" t=\"inlineStr\"><is><t>{System.Security.SecurityElement.Escape(v)}</t></is></c>");
                sb.Append("</row>");
            }
            sb.Append("</sheetData></worksheet>");
            return Xlsx(sb.ToString(), "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"/>");
        }
    }
}
