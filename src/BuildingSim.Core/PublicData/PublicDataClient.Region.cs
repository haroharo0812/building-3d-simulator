using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BuildingSim.Core.PublicData;

/// <summary>地域情報 (見積書の別紙) のための公開データ取得。すべて API キー不要。</summary>
public sealed partial class PublicDataClient
{
    public const string GsiReverseUrl = "https://mreversegeocoder.gsi.go.jp/reverse-geocoder/LonLatToAddress";
    public const string SoumuPopulationPage = "https://www.soumu.go.jp/main_sosiki/jichi_gyousei/daityo/jinkou_jinkoudoutai-setaisuu.html";
    public const string EStatLodSparql = "https://data.e-stat.go.jp/lod/sparql/alldata/query";
    public const string HeartRailsUrl = "https://express.heartrails.com/api/json?method=getStations";
    public const string HazardTileUrl = "https://disaportaldata.gsi.go.jp/raster/{0}/{1}/{2}/{3}.png";
    public const string GsiPaleTileUrl = "https://cyberjapandata.gsi.go.jp/xyz/pale/{1}/{2}/{3}.png";

    // ------------------------------------------------------------ 国土地理院 逆ジオコーダ
    public async Task<(string MuniCode, string Town)> ReverseGeocodeAsync(double lat, double lon, CancellationToken ct = default)
    {
        var url = $"{GsiReverseUrl}?lat={F(lat)}&lon={F(lon)}";
        return ParseReverseGeocode(await GetStringCachedAsync("gsi-reverse", $"{lat:0.00000},{lon:0.00000}", url, TimeSpan.FromDays(365), ct));
    }

    public static (string MuniCode, string Town) ParseReverseGeocode(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var r) || r.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("逆ジオコーダ: この地点の市区町村が見つかりません (海上・国外など)");
        return (r.GetProperty("muniCd").GetString() ?? "", r.TryGetProperty("lv01Nm", out var t) ? t.GetString() ?? "" : "");
    }

    // ------------------------------------------------------------ 総務省 住民基本台帳
    public sealed record SoumuLinks(string PopulationXlsx, string AgeXlsx, string AsOf);

    public async Task<SoumuLinks> GetSoumuLinksAsync(CancellationToken ct = default)
    {
        var html = await cache.GetOrFetchAsync("soumu-index", SoumuPopulationPage, TimeSpan.FromDays(7), async () =>
        {
            Log?.Invoke($"GET {SoumuPopulationPage}");
            var bytes = await http.GetByteArrayAsync(SoumuPopulationPage, ct);
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932).GetString(bytes); // 総務省のページは Shift_JIS
        }, Log);
        return ParseSoumuLinks(html);
    }

    /// <summary>「【総計】…人口・世帯数…（市区町村別）」と「【総計】…年齢階級別人口（市区町村別）」の xlsx を探す。</summary>
    public static SoumuLinks ParseSoumuLinks(string html)
    {
        string? pop = null, age = null, asOf = "";
        foreach (Match m in Regex.Matches(html, "<a[^>]+href=\"([^\"]+\\.xlsx)\"[^>]*>(.*?)</a>", RegexOptions.Singleline))
        {
            var text = Regex.Replace(m.Groups[2].Value, "<[^>]+>", "").Trim();
            if (!text.Contains("【総計】") || !text.Contains("市区町村別")) continue;
            var url = m.Groups[1].Value.StartsWith("http") ? m.Groups[1].Value : "https://www.soumu.go.jp" + m.Groups[1].Value;
            if (text.Contains("年齢階級別")) age ??= url;
            else if (text.Contains("人口・世帯数")) pop ??= url;
        }
        var d = Regex.Match(html, "(令和\\d+年\\d+月\\d+日)現在");
        if (d.Success) asOf = d.Groups[1].Value;
        if (pop == null || age == null) throw new InvalidOperationException("総務省のページから市区町村別の統計表が見つかりません (ページ構成が変わった可能性)");
        return new SoumuLinks(pop, age, asOf);
    }

    public async Task<byte[]> GetXlsxAsync(string url, CancellationToken ct = default) =>
        (await cache.GetOrFetchBytesAsync("xlsx", url, TimeSpan.FromDays(60), async () =>
        {
            Log?.Invoke($"GET {url}");
            return await http.GetByteArrayAsync(url, ct);
        }, Log))!;

    /// <summary>人口・世帯数・人口動態の表から、市区町村コード (5桁) の行と全国の行を読む。</summary>
    public static PopulationStats ParseSoumuPopulation(List<string?[]> rows, string muniCode)
    {
        var s = new PopulationStats();
        var title = rows.Count > 0 ? rows[0][0] ?? "" : "";
        var m = Regex.Match(title, "(令和\\d+年\\d+月\\d+日)");
        s.AsOf = m.Success ? m.Groups[1].Value : "";
        var p = Regex.Match(title, "(令和\\d+年)（1月1日から同年12月31日まで）");
        s.MovementPeriod = p.Success ? p.Groups[1].Value + " (1月1日〜12月31日)" : "";
        string?[]? row = rows.FirstOrDefault(r => r[0] is { Length: 6 } c && c.StartsWith(muniCode));
        if (row == null) throw new InvalidOperationException($"市区町村コード {muniCode} が総務省の表にありません");
        var nat = rows.FirstOrDefault(r => r[1] == "合計");
        s.Male = L(row[3]); s.Female = L(row[4]); s.Total = L(row[5]); s.Households = L(row[6]);
        s.MovedIn = L(row[9]); s.Births = L(row[10]); s.MovedOut = L(row[15]); s.Deaths = L(row[16]);
        s.Change = L(row[19]); s.ChangeRate = D(row[20]); s.NaturalChange = L(row[21]); s.NaturalRate = D(row[22]);
        s.SocialChange = L(row[23]); s.SocialRate = D(row[24]);
        if (nat != null)
        {
            s.NationalChangeRate = D(nat[20]); s.NationalNaturalRate = D(nat[22]); s.NationalSocialRate = D(nat[24]);
            s.NationalPersonsPerHousehold = L(nat[6]) > 0 ? (double)L(nat[5]) / L(nat[6]) : 0;
        }
        return s;
    }

    /// <summary>年齢階級別人口の表 (性別 = 計 の行) を stats に入れる。</summary>
    public static void ParseSoumuAge(List<string?[]> rows, string muniCode, PopulationStats s)
    {
        var row = rows.FirstOrDefault(r => r[0] is { Length: 6 } c && c.StartsWith(muniCode) && r[3] == "計");
        if (row != null) s.AgeGroups = Enumerable.Range(5, 21).Select(i => L(row[i])).ToArray();
        var nat = rows.FirstOrDefault(r => r[1] == "合計" && r[3] == "計");
        if (nat != null)
        {
            var g = Enumerable.Range(5, 21).Select(i => L(nat[i])).ToArray();
            s.NationalAgedRatio = g.Sum() > 0 ? (double)g.Skip(13).Sum() / g.Sum() : 0;
            s.NationalUnder15Ratio = g.Sum() > 0 ? (double)g.Take(3).Sum() / g.Sum() : 0;
        }
    }

    // ------------------------------------------------------------ e-Stat 統計LOD (国勢調査の推移)
    public async Task<List<CensusPoint>> GetCensusHistoryAsync(string muniCode, CancellationToken ct = default)
    {
        const string prefix = "http://data.e-stat.go.jp/lod/ontology/g00200502/code/indicator-";
        var q = $$"""
            SELECT DISTINCT ?ind ?y ?v WHERE {
             ?area <http://purl.org/dc/terms/identifier> "{{muniCode}}" ; a <http://data.e-stat.go.jp/lod/terms/sacs#StandardAreaCode> .
             ?obs <http://purl.org/linked-data/cube#dataSet> <http://data.e-stat.go.jp/lod/dataset/g00200502/d00200502am> ;
                  <http://purl.org/linked-data/sdmx/2009/dimension#refArea> ?area ;
                  <http://data.e-stat.go.jp/lod/ontology/g00200502/dimension/indicator> ?ind ;
                  <http://data.e-stat.go.jp/lod/ontology/crossDomain/dimension/timePeriod> ?y ;
                  <http://purl.org/linked-data/sdmx/2009/measure#obsValue> ?v .
             VALUES ?ind { <{{prefix}}A1101> <{{prefix}}A1301> <{{prefix}}A1302> <{{prefix}}A1303> <{{prefix}}A7101> }
            }
            """;
        var json = await cache.GetOrFetchAsync("estat-lod", muniCode, TimeSpan.FromDays(180), async () =>
        {
            Log?.Invoke($"POST {EStatLodSparql} (国勢調査 {muniCode})");
            using var req = new HttpRequestMessage(HttpMethod.Post, EStatLodSparql)
            {
                Content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("query", q) }),
            };
            req.Headers.Accept.ParseAdd("application/sparql-results+json");
            using var res = await http.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode || !body.TrimStart().StartsWith("{")) throw new HttpRequestException($"e-Stat LOD {(int)res.StatusCode}: {Trim(body)}");
            return body;
        }, Log);
        return ParseCensusSparql(json);
    }

    public static List<CensusPoint> ParseCensusSparql(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var map = new Dictionary<int, Dictionary<string, long>>();
        // e-Stat の SPARQL は変数名を大文字 (IND, Y, V) で返すので、大文字小文字を区別せずに読む
        static string? Val(JsonElement b, string name) =>
            b.EnumerateObject().FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value is { ValueKind: JsonValueKind.Object } o
                ? o.GetProperty("value").GetString() : null;
        foreach (var b in doc.RootElement.GetProperty("results").GetProperty("bindings").EnumerateArray())
        {
            var ind = Val(b, "ind")?.Split('-')[^1];
            if (ind == null || !int.TryParse(Val(b, "y"), out var y)) continue;
            if (!double.TryParse(Val(b, "v"), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
            if (!map.TryGetValue(y, out var d)) map[y] = d = new();
            d[ind] = (long)v;
        }
        return map.Where(kv => kv.Value.ContainsKey("A1101")).OrderBy(kv => kv.Key)
            .Select(kv => new CensusPoint(kv.Key, kv.Value["A1101"], kv.Value.GetValueOrDefault("A1301"), kv.Value.GetValueOrDefault("A1302"),
                                          kv.Value.GetValueOrDefault("A1303"), kv.Value.GetValueOrDefault("A7101")))
            .ToList();
    }

    // ------------------------------------------------------------ 最寄り駅 (HeartRails Express)
    public async Task<List<StationAccess>> GetStationsAsync(double lat, double lon, CancellationToken ct = default)
    {
        var url = $"{HeartRailsUrl}&x={F(lon)}&y={F(lat)}";
        return ParseHeartRails(await GetStringCachedAsync("heartrails", $"{lat:0.00000},{lon:0.00000}", url, TimeSpan.FromDays(90), ct));
    }

    public static List<StationAccess> ParseHeartRails(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.GetProperty("response").TryGetProperty("station", out var arr)) return new();
        var items = arr.EnumerateArray().Select(s => (
            Name: s.GetProperty("name").GetString() ?? "",
            Line: s.GetProperty("line").GetString() ?? "",
            Dist: ParseDistance(s.GetProperty("distance").GetString()))).ToList();
        return items.GroupBy(i => i.Name)
            .Select(g => new StationAccess(g.Key + "駅", string.Join("・", g.Select(i => i.Line).Distinct()), g.Min(i => i.Dist)))
            .OrderBy(s => s.DistanceM).ToList();
    }

    static double ParseDistance(string? s)
    {
        if (string.IsNullOrEmpty(s)) return double.NaN;
        var m = Regex.Match(s, "([0-9.]+)\\s*(km|m)");
        if (!m.Success) return double.NaN;
        double v = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return m.Groups[2].Value == "km" ? v * 1000 : v;
    }

    // ------------------------------------------------------------ 周辺施設・周辺環境 (OpenStreetMap)
    public async Task<string> GetSurroundingsJsonAsync(double lat, double lon, CancellationToken ct = default)
    {
        string A(int r) => $"(around:{r},{F(lat)},{F(lon)})";
        var q = "[out:json][timeout:90];(" +
            $"nwr[\"amenity\"~\"^(school|kindergarten|childcare|hospital|clinic|doctors|pharmacy|police|fire_station|townhall|library|post_office|community_centre)$\"]{A(1000)};" +
            $"nwr[\"shop\"~\"^(supermarket|convenience)$\"]{A(1000)};" +
            $"nwr[\"leisure\"=\"park\"]{A(1000)};" +
            $"nwr[\"tourism\"~\"^(attraction|museum|viewpoint)$\"]{A(1000)};" +
            $"nwr[\"historic\"]{A(1000)};" +
            $"node[\"highway\"=\"bus_stop\"]{A(400)};" +
            $"nwr[\"landuse\"~\"^(cemetery|landfill|industrial|military)$\"]{A(500)};" +
            $"nwr[\"amenity\"~\"^(grave_yard|crematorium|waste_transfer_station|fuel|nightclub|stripclub|gambling|prison)$\"]{A(500)};" +
            $"nwr[\"leisure\"=\"adult_gaming_centre\"]{A(500)};" +
            $"nwr[\"man_made\"=\"wastewater_plant\"]{A(500)};" +
            $"nwr[\"power\"~\"^(substation|plant)$\"]{A(500)};" +
            $"way[\"power\"=\"line\"]{A(150)};" +
            $"way[\"railway\"=\"rail\"][\"tunnel\"!=\"yes\"]{A(100)};" +
            $"way[\"highway\"~\"^(motorway|trunk)$\"][\"tunnel\"!=\"yes\"]{A(100)};" +
            $"nwr[\"aeroway\"=\"aerodrome\"]{A(3000)};" +
            ");out tags geom;";
        return await cache.GetOrFetchAsync("overpass-region", $"{lat:0.00000},{lon:0.00000}", TimeSpan.FromDays(30),
            () => PostOverpassAsync(q, "周辺施設・周辺環境", ct), Log);
    }

    /// <summary>Overpass の予備サーバー (本家が混んでいるとき用)。</summary>
    public static readonly string[] OverpassMirrors = { OverpassUrl, "https://overpass.private.coffee/api/interpreter" };

    /// <summary>
    /// Overpass への問い合わせ。混雑 (429/504) のときは少し待って再試行し、それでもだめなら予備サーバーに切り替える。
    /// </summary>
    async Task<string> PostOverpassAsync(string query, string what, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var url in OverpassMirrors)
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Log?.Invoke($"POST {url} ({what}{(attempt > 0 ? $"、再試行 {attempt}" : "")})");
                using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("data", query) });
                using var res = await http.PostAsync(url, content, ct);
                var body = await res.Content.ReadAsStringAsync(ct);
                if (res.IsSuccessStatusCode && body.TrimStart().StartsWith("{")) return body;
                last = new HttpRequestException($"Overpass {(int)res.StatusCode}: {Trim(body)}");
                if ((int)res.StatusCode is not (429 or 502 or 503 or 504)) break;
                await Task.Delay(TimeSpan.FromSeconds(5 * (attempt + 1)), ct);
            }
        throw last!;
    }

    // ------------------------------------------------------------ ハザードマップ (重ねるハザードマップのタイル)
    /// <summary>地図タイル (PNG) を取得する。タイルが無い (= 区域なし) ときは null。</summary>
    public async Task<byte[]?> GetTileAsync(string urlFormat, string layer, int z, int x, int y, CancellationToken ct = default)
    {
        var url = string.Format(urlFormat, layer, z, x, y);
        return await cache.GetOrFetchBytesAsync("tile", url, TimeSpan.FromDays(90), async () =>
        {
            using var res = await http.GetAsync(url, ct);
            if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            res.EnsureSuccessStatusCode();
            return await res.Content.ReadAsByteArrayAsync(ct);
        }, Log);
    }

    /// <summary>地点と周囲 radiusPx ピクセルの色を集める (タイル境界をまたいでもよい)。</summary>
    public async Task<(PngColor AtPoint, List<PngColor> Around)> SampleTileAsync(string layer, double lat, double lon, int z, int radiusPx, CancellationToken ct = default)
    {
        var (px, py) = TileMath.ToPixel(lat, lon, z);
        var tiles = new Dictionary<(int, int), PngDecoder.Image?>();
        async Task<PngColor> At(int gx, int gy)
        {
            var key = (gx >> 8, gy >> 8);
            if (!tiles.TryGetValue(key, out var img))
            {
                var bytes = await GetTileAsync(HazardTileUrl, layer, z, key.Item1, key.Item2, ct);
                img = bytes == null ? null : PngDecoder.Decode(bytes);
                tiles[key] = img;
            }
            if (img == null) return default;
            var (r, g, b, a) = img.Pixel(gx & 255, gy & 255);
            return new PngColor(r, g, b, a);
        }
        int cx = (int)px, cy = (int)py;
        var around = new List<PngColor>();
        for (int dy = -radiusPx; dy <= radiusPx; dy += 2)
            for (int dx = -radiusPx; dx <= radiusPx; dx += 2)
                if (dx * dx + dy * dy <= radiusPx * radiusPx) around.Add(await At(cx + dx, cy + dy));
        return (await At(cx, cy), around);
    }

    // ------------------------------------------------------------ Wikipedia / Wikidata (地域の特色)
    public async Task<RegionProfile?> GetRegionProfileAsync(string prefecture, string city, CancellationToken ct = default)
    {
        var searchUrl = "https://ja.wikipedia.org/w/api.php?action=query&list=search&srlimit=5&format=json&srsearch=" + Uri.EscapeDataString($"{city} {prefecture}");
        var title = PickWikiTitle(await GetStringCachedAsync("wiki-search", $"{prefecture}{city}", searchUrl, TimeSpan.FromDays(90), ct), city);
        if (title == null) return null;
        var sumUrl = "https://ja.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(title.Replace(' ', '_'));
        var profile = ParseWikiSummary(await GetStringCachedAsync("wiki-summary", title, sumUrl, TimeSpan.FromDays(90), ct), out var qid);
        try
        {
            // 要約 (summary) は最初の段落だけのことが多いので、冒頭節の全文 (TextExtracts) があればそちらを使う
            var exUrl = "https://ja.wikipedia.org/w/api.php?action=query&prop=extracts&exintro=1&explaintext=1&redirects=1&format=json&titles=" + Uri.EscapeDataString(title);
            var intro = ParseWikiIntro(await GetStringCachedAsync("wiki-intro", title, exUrl, TimeSpan.FromDays(90), ct));
            if (intro.Length > profile.Extract.Length) profile.Extract = intro;
        }
        catch (Exception ex) { Log?.Invoke($"Wikipedia 冒頭節の取得に失敗 (要約を使います): {ex.Message}"); }
        if (qid != null)
        {
            try
            {
                var wdUrl = $"https://www.wikidata.org/wiki/Special:EntityData/{qid}.json";
                ApplyWikidata(await GetStringCachedAsync("wikidata", qid, wdUrl, TimeSpan.FromDays(90), ct), qid, profile);
            }
            catch (Exception ex) { Log?.Invoke($"Wikidata の取得に失敗: {ex.Message}"); }
        }
        return profile;
    }

    /// <summary>検索結果のうち、市区町村名で始まる記事を選ぶ (同名の区は「中央区 (札幌市)」のような題名になる)。</summary>
    public static string? PickWikiTitle(string json, string city)
    {
        using var doc = JsonDocument.Parse(json);
        var titles = doc.RootElement.GetProperty("query").GetProperty("search").EnumerateArray()
            .Select(s => s.GetProperty("title").GetString() ?? "").ToList();
        // 政令市の区は「札幌市中央区」→「中央区 (札幌市)」
        var m = Regex.Match(city, "^(.+?市)(.+区)$");
        if (m.Success)
        {
            string wardName = m.Groups[2].Value, parent = m.Groups[1].Value;
            var ward = titles.FirstOrDefault(t => t.StartsWith(wardName) && t.Contains(parent)) // 中央区 (札幌市)
                    ?? titles.FirstOrDefault(t => t == wardName);                               // 安佐南区 (同名の区が無い場合)
            if (ward != null) return ward;
        }
        return titles.FirstOrDefault(t => t == city) ?? titles.FirstOrDefault(t => t.StartsWith(city)) ?? titles.FirstOrDefault();
    }

    public static RegionProfile ParseWikiSummary(string json, out string? qid)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        qid = r.TryGetProperty("wikibase_item", out var q) ? q.GetString() : null;
        return new RegionProfile
        {
            WikiTitle = r.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "",
            Extract = r.TryGetProperty("extract", out var e) ? e.GetString() ?? "" : "",
            WikiUrl = r.TryGetProperty("content_urls", out var cu) && cu.TryGetProperty("desktop", out var d) && d.TryGetProperty("page", out var pg) ? pg.GetString() ?? "" : "",
        };
    }

    /// <summary>冒頭節のテキスト。長すぎる場合は maxChars 字前後の文の切れ目で切る (A4 1 ページに収めるため)。</summary>
    public static string ParseWikiIntro(string json, int maxChars = 650)
    {
        using var doc = JsonDocument.Parse(json);
        var pages = doc.RootElement.GetProperty("query").GetProperty("pages");
        var text = pages.EnumerateObject().Select(p => p.Value.TryGetProperty("extract", out var e) ? e.GetString() ?? "" : "").FirstOrDefault() ?? "";
        text = Regex.Replace(text.Trim(), "\n{2,}", "\n");
        if (text.Length <= maxChars) return text;
        int cut = text.LastIndexOf('。', maxChars);
        return cut > maxChars / 2 ? text[..(cut + 1)] : text[..maxChars] + "…";
    }

    public static void ApplyWikidata(string json, string qid, RegionProfile p)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.GetProperty("entities").TryGetProperty(qid, out var ent) || !ent.TryGetProperty("claims", out var claims)) return;
        if (claims.TryGetProperty("P856", out var site))
            p.OfficialSite = site.EnumerateArray().Select(c => c.GetProperty("mainsnak")).Where(s => s.TryGetProperty("datavalue", out _))
                .Select(s => s.GetProperty("datavalue").GetProperty("value").GetString() ?? "").FirstOrDefault(v => v.Length > 0) ?? "";
        if (claims.TryGetProperty("P2046", out var area))
            foreach (var c in area.EnumerateArray())
            {
                if (!c.GetProperty("mainsnak").TryGetProperty("datavalue", out var dv)) continue;
                var v = dv.GetProperty("value");
                var unit = v.GetProperty("unit").GetString() ?? "";
                if (!double.TryParse(v.GetProperty("amount").GetString()?.TrimStart('+'), NumberStyles.Float, CultureInfo.InvariantCulture, out var a)) continue;
                if (unit.EndsWith("Q712226")) { p.AreaKm2 = a; break; }          // 平方キロメートル
                if (unit.EndsWith("Q35852")) { p.AreaKm2 = a / 100; break; }      // ヘクタール
            }
    }

    static long L(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (long)Math.Round(v) : 0;
    static double D(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
}

public readonly record struct PngColor(byte R, byte G, byte B, byte A)
{
    public bool Transparent => A < 128;
}
