using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.PublicData;

/// <summary>
/// 無料・APIキー不要で使える公開データの取得。
/// ・国土地理院 住所検索 API / 標高 API
/// ・Open-Meteo 過去気象 API (ERA5 再解析データ、CC BY 4.0)
/// ・OpenStreetMap Overpass API (周辺建物、ODbL)
/// 取得結果は %LOCALAPPDATA%\BuildingSim\cache に保存し、同じ条件なら再取得しない。
/// </summary>
public sealed partial class PublicDataClient : IDisposable
{
    public const string GsiAddressUrl = "https://msearch.gsi.go.jp/address-search/AddressSearch?q=";
    public const string GsiElevationUrl = "https://cyberjapandata2.gsi.go.jp/general/dem/scripts/getelevation.php";
    public const string OpenMeteoArchiveUrl = "https://archive-api.open-meteo.com/v1/archive";
    public const string OverpassUrl = "https://overpass-api.de/api/interpreter";

    readonly HttpClient http;
    readonly DataCache cache;
    public Action<string>? Log { get; set; }

    public PublicDataClient(DataCache? cache = null, HttpMessageHandler? handler = null)
    {
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(90);
        // Overpass などは User-Agent の無い要求を 406 で断るため、用途が分かる名前を付ける
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BuildingSim-Learning", "1.0"));
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(educational; non-commercial)"));
        this.cache = cache ?? new DataCache();
    }

    public void Dispose() => http.Dispose();

    // ------------------------------------------------------------ 国土地理院
    public async Task<List<GeoPoint>> SearchAddressAsync(string query, CancellationToken ct = default)
    {
        var url = GsiAddressUrl + Uri.EscapeDataString(query);
        var json = await GetStringCachedAsync("gsi-address", query, url, TimeSpan.FromDays(30), ct);
        return ParseGsiAddress(json);
    }

    public static List<GeoPoint> ParseGsiAddress(string json)
    {
        var list = new List<GeoPoint>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var f in doc.RootElement.EnumerateArray())
        {
            if (!f.TryGetProperty("geometry", out var g) || !g.TryGetProperty("coordinates", out var c) || c.GetArrayLength() < 2) continue;
            string title = f.TryGetProperty("properties", out var p) && p.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            list.Add(new GeoPoint(title, c[1].GetDouble(), c[0].GetDouble()));
        }
        return list;
    }

    /// <summary>標高 (m)。海上など取得できない地点は null。</summary>
    public async Task<(double? Elevation, string Source)> GetElevationAsync(double lat, double lon, CancellationToken ct = default)
    {
        var url = $"{GsiElevationUrl}?lon={F(lon)}&lat={F(lat)}&outtype=JSON";
        var json = await GetStringCachedAsync("gsi-elevation", $"{lat:0.00000},{lon:0.00000}", url, TimeSpan.FromDays(365), ct);
        return ParseGsiElevation(json);
    }

    public static (double? Elevation, string Source) ParseGsiElevation(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string src = root.TryGetProperty("hsrc", out var h) ? h.GetString() ?? "" : "";
        if (root.TryGetProperty("elevation", out var e) && e.ValueKind == JsonValueKind.Number) return (e.GetDouble(), src);
        return (null, src); // 範囲外は "-----" という文字列が返る
    }

    // ------------------------------------------------------------ Open-Meteo
    /// <summary>指定年の日別データを取得して月別に集計する。</summary>
    public async Task<ClimateData> GetClimateAsync(double lat, double lon, int year, CancellationToken ct = default)
    {
        var url = $"{OpenMeteoArchiveUrl}?latitude={F(lat)}&longitude={F(lon)}&start_date={year}-01-01&end_date={year}-12-31" +
                  "&daily=temperature_2m_mean,shortwave_radiation_sum,wind_speed_10m_mean,precipitation_sum&timezone=Asia%2FTokyo";
        var json = await GetStringCachedAsync("open-meteo", $"{lat:0.000},{lon:0.000},{year}", url, TimeSpan.FromDays(3650), ct);
        var data = ParseOpenMeteoDaily(json);
        data.Period = $"{year}年 (日別値の月平均)";
        return data;
    }

    public static ClimateData ParseOpenMeteoDaily(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.True)
            throw new InvalidOperationException("Open-Meteo: " + (root.TryGetProperty("reason", out var r) ? r.GetString() : "エラー"));
        var daily = root.GetProperty("daily");
        var times = daily.GetProperty("time").EnumerateArray().Select(x => DateTime.Parse(x.GetString()!, CultureInfo.InvariantCulture)).ToList();

        double[] MonthAvg(string name, Func<double, double> conv, bool sum)
        {
            var s = new double[12]; var n = new int[12];
            if (!daily.TryGetProperty(name, out var arr)) return Enumerable.Repeat(double.NaN, 12).ToArray();
            int i = 0;
            foreach (var v in arr.EnumerateArray())
            {
                if (v.ValueKind == JsonValueKind.Number) { int m = times[i].Month - 1; s[m] += conv(v.GetDouble()); n[m]++; }
                i++;
            }
            // 合計値の月は「日平均 × その月の日数」に換算 (欠測日があっても月量らしくなる)
            return Enumerable.Range(0, 12).Select(m => n[m] == 0 ? double.NaN
                : sum ? s[m] / n[m] * DateTime.DaysInMonth(2001, m + 1) : s[m] / n[m]).ToArray();
        }

        return new ClimateData
        {
            Source = "Open-Meteo 過去気象API (ERA5 再解析 / CC BY 4.0)",
            Latitude = root.TryGetProperty("latitude", out var la) ? la.GetDouble() : 0,
            Longitude = root.TryGetProperty("longitude", out var lo) ? lo.GetDouble() : 0,
            MeanTemp = MonthAvg("temperature_2m_mean", v => v, false),
            GhiKWhPerDay = MonthAvg("shortwave_radiation_sum", v => v / 3.6, false), // MJ/m² → kWh/m²
            WindMs = MonthAvg("wind_speed_10m_mean", v => v / 3.6, false),          // km/h → m/s
            PrecipMm = MonthAvg("precipitation_sum", v => v, true),
            FetchedAt = DateTime.Now,
        };
    }

    // ------------------------------------------------------------ OpenStreetMap
    public async Task<List<NeighborBuilding>> GetNeighborBuildingsAsync(double lat, double lon, double radiusM, CancellationToken ct = default)
    {
        var q = $"[out:json][timeout:60];way[\"building\"](around:{F(radiusM)},{F(lat)},{F(lon)});out tags geom;";
        var key = $"{lat:0.00000},{lon:0.00000},{radiusM:0}";
        var json = await cache.GetOrFetchAsync("overpass", key, TimeSpan.FromDays(30),
            () => PostOverpassAsync(q, $"半径 {radiusM:0} m の建物", ct), Log);
        return ParseOverpass(json, lat, lon);
    }

    public static List<NeighborBuilding> ParseOverpass(string json, double originLat, double originLon, double defaultHeight = 7)
    {
        var list = new List<NeighborBuilding>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("elements", out var elements)) return list;
        foreach (var el in elements.EnumerateArray())
        {
            if (!el.TryGetProperty("geometry", out var geom)) continue;
            var pts = new List<Vec2>();
            foreach (var g in geom.EnumerateArray())
                pts.Add(LocalProjection.ToLocal(g.GetProperty("lat").GetDouble(), g.GetProperty("lon").GetDouble(), originLat, originLon));
            if (pts.Count > 1 && (pts[0] - pts[^1]).Length < 0.01) pts.RemoveAt(pts.Count - 1); // 閉じた点を除く
            if (pts.Count < 3) continue;

            var nb = new NeighborBuilding { Id = el.TryGetProperty("id", out var id) ? id.GetInt64() : 0, Footprint = pts };
            el.TryGetProperty("tags", out var tags);
            string? Tag(string k) => tags.ValueKind == JsonValueKind.Object && tags.TryGetProperty(k, out var v) ? v.GetString() : null;
            nb.Name = Tag("name") ?? "";
            if (TryNum(Tag("height"), out var hgt)) { nb.Height = hgt; nb.HeightSource = "height タグ"; }
            else if (TryNum(Tag("building:levels"), out var lv)) { nb.Height = lv * 3.0; nb.HeightSource = $"階数 {lv:0}×3m"; }
            else { nb.Height = defaultHeight; nb.HeightSource = "既定値"; }
            if (nb.Height > 0.5) list.Add(nb);
        }
        return list;
    }

    static bool TryNum(string? s, out double v)
    {
        v = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = new string(s.Trim().TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray()); // "25 m" などに対応
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0;
    }

    // ------------------------------------------------------------ 共通
    async Task<string> GetStringCachedAsync(string kind, string key, string url, TimeSpan maxAge, CancellationToken ct) =>
        await cache.GetOrFetchAsync(kind, key, maxAge, async () =>
        {
            Log?.Invoke($"GET {url}");
            using var res = await http.GetAsync(url, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode}: {Trim(body)}");
            return body;
        }, Log);

    static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    static string Trim(string s) => s.Length > 200 ? s[..200] + "…" : s;
}

/// <summary>取得結果のファイルキャッシュ。</summary>
public sealed class DataCache
{
    public string Directory { get; }

    public DataCache(string? dir = null)
    {
        Directory = dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BuildingSim", "cache");
        System.IO.Directory.CreateDirectory(Directory);
    }

    public string PathFor(string kind, string key)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return Path.Combine(Directory, $"{kind}-{hash}.json");
    }

    public async Task<string> GetOrFetchAsync(string kind, string key, TimeSpan maxAge, Func<Task<string>> fetch, Action<string>? log = null)
    {
        var path = PathFor(kind, key);
        if (File.Exists(path) && DateTime.Now - File.GetLastWriteTime(path) < maxAge)
        {
            log?.Invoke($"キャッシュを使用: {Path.GetFileName(path)}");
            return await File.ReadAllTextAsync(path);
        }
        var body = await fetch();
        await File.WriteAllTextAsync(path, body, Encoding.UTF8);
        return body;
    }

    /// <summary>バイナリ (xlsx・地図タイル) のキャッシュ。fetch が null を返したら「データなし」として空ファイルで覚える。</summary>
    public async Task<byte[]?> GetOrFetchBytesAsync(string kind, string key, TimeSpan maxAge, Func<Task<byte[]?>> fetch, Action<string>? log = null)
    {
        var path = Path.ChangeExtension(PathFor(kind, key), ".bin");
        if (File.Exists(path) && DateTime.Now - File.GetLastWriteTime(path) < maxAge)
        {
            var b = await File.ReadAllBytesAsync(path);
            return b.Length == 0 ? null : b;
        }
        var body = await fetch();
        await File.WriteAllBytesAsync(path, body ?? Array.Empty<byte>());
        return body;
    }

    public int Clear()
    {
        int n = 0;
        foreach (var f in System.IO.Directory.GetFiles(Directory).Where(p => p.EndsWith(".json") || p.EndsWith(".bin"))) { File.Delete(f); n++; }
        return n;
    }
}
