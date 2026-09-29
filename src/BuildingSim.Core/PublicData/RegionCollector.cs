using System.Text.Json;

namespace BuildingSim.Core.PublicData;

/// <summary>
/// 住所 (緯度経度) から地域情報を集めて RegionReport にまとめる。
/// 情報源ごとに独立して取得し、失敗しても他は続ける (失敗した項目は Errors に残し、別紙にも明記する)。
/// </summary>
public static class RegionCollector
{
    public static async Task<RegionReport> CollectAsync(PublicDataClient client, string address, double lat, double lon,
        Action<string>? progress = null, CancellationToken ct = default)
    {
        var r = new RegionReport { Address = address, Latitude = lat, Longitude = lon, CollectedAt = DateTime.Now };
        async Task Step(string name, Func<Task> action)
        {
            progress?.Invoke($"{name} を取得しています…");
            try { await action(); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                r.Errors.Add($"{name}: {ex.Message}");
                progress?.Invoke($"{name} の取得に失敗: {ex.Message}");
            }
        }

        await Step("市区町村 (国土地理院 逆ジオコーダ)", async () =>
        {
            (r.MuniCode, r.Town) = await client.ReverseGeocodeAsync(lat, lon, ct);
            r.Sources.Add(new("国土地理院 逆ジオコーダ API", PublicDataClient.GsiReverseUrl, "緯度経度 → 市区町村コード・町字"));
        });
        await Step("標高 (国土地理院)", async () =>
        {
            (r.Elevation, r.ElevationSource) = await client.GetElevationAsync(lat, lon, ct);
            r.Sources.Add(new("国土地理院 標高 API", PublicDataClient.GsiElevationUrl, r.ElevationSource));
        });
        if (r.MuniCode.Length == 5)
        {
            await Step("人口・人口動態 (総務省 住民基本台帳)", async () =>
            {
                var links = await client.GetSoumuLinksAsync(ct);
                var popRows = XlsxReader.ReadFirstSheet(await client.GetXlsxAsync(links.PopulationXlsx, ct));
                var stats = PublicDataClient.ParseSoumuPopulation(popRows, r.MuniCode);
                var row = popRows.First(x => x[0] is { Length: 6 } c && c.StartsWith(r.MuniCode));
                r.Prefecture = row[1] ?? "";
                r.City = row[2] ?? "";
                PublicDataClient.ParseSoumuAge(XlsxReader.ReadFirstSheet(await client.GetXlsxAsync(links.AgeXlsx, ct)), r.MuniCode, stats);
                r.Population = stats;
                r.Sources.Add(new("総務省「住民基本台帳に基づく人口、人口動態及び世帯数」", PublicDataClient.SoumuPopulationPage, $"{stats.AsOf} 現在 / 人口動態 {stats.MovementPeriod}"));
            });
            await Step("人口の推移 (国勢調査・e-Stat 統計LOD)", async () =>
            {
                r.CensusHistory = await client.GetCensusHistoryAsync(r.MuniCode, ct);
                r.Sources.Add(new("総務省 国勢調査 (e-Stat 統計LOD「社会・人口統計体系」)", "https://data.e-stat.go.jp/lod/", "1990〜2015年の人口・年齢3区分・世帯数"));
            });
        }
        await Step("最寄り駅 (HeartRails Express)", async () =>
        {
            r.Stations = (await client.GetStationsAsync(lat, lon, ct)).Take(6).ToList();
            r.Sources.Add(new("HeartRails Express (駅・路線情報)", "https://express.heartrails.com/", "最寄り駅と直線距離 (民間の無料 API)"));
        });
        await Step("周辺施設・周辺環境 (OpenStreetMap)", async () =>
        {
            var json = await client.GetSurroundingsJsonAsync(lat, lon, ct);
            ApplySurroundings(r, json);
            r.Sources.Add(new("OpenStreetMap (Overpass API)", "https://www.openstreetmap.org/copyright", "© OpenStreetMap contributors / ODbL。施設の網羅性は地域で差がある"));
        });
        await Step("ハザード情報 (ハザードマップポータルサイト)", async () =>
        {
            foreach (var layer in HazardLayers)
            {
                var (at, around) = await client.SampleTileAsync(layer.Id, lat, lon, 15, 10, ct);
                r.Hazards.Add(ClassifyHazard(layer, at, around));
            }
            r.Sources.Add(new("国土交通省 ハザードマップポータルサイト (重ねるハザードマップ)", "https://disaportal.gsi.go.jp/", "洪水・高潮・津波の浸水想定、土砂災害警戒区域 (タイルの色から判定)"));
        });
        if (r.City.Length > 0)
            await Step("地域の特色 (Wikipedia / Wikidata)", async () =>
            {
                r.Profile = await client.GetRegionProfileAsync(r.Prefecture, r.City, ct);
                if (r.Profile != null)
                    r.Sources.Add(new($"Wikipedia「{r.Profile.WikiTitle}」/ Wikidata", r.Profile.WikiUrl, "CC BY-SA 4.0。概要文は Wikipedia の冒頭部分"));
            });

        r.Checklist = Checklist(r);
        progress?.Invoke(r.Errors.Count == 0 ? "地域情報の収集が終わりました。" : $"地域情報の収集が終わりました (取得できなかった項目 {r.Errors.Count} 件)。");
        return r;
    }

    // ================================================================== ハザード
    public sealed record HazardLayer(string Id, string Name, bool Depth);

    public static readonly HazardLayer[] HazardLayers =
    {
        new("01_flood_l2_shinsuishin_data", "洪水浸水想定区域 (想定最大規模)", true),
        new("03_hightide_l2_shinsuishin_data", "高潮浸水想定区域", true),
        new("04_tsunami_newlegend_data", "津波浸水想定", true),
        new("05_dosekiryukeikaikuiki", "土砂災害警戒区域 (土石流)", false),
        new("05_kyukeishakeikaikuiki", "土砂災害警戒区域 (急傾斜地の崩壊)", false),
        new("05_jisuberikeikaikuiki", "土砂災害警戒区域 (地すべり)", false),
    };

    /// <summary>浸水深の凡例 (ハザードマップポータルサイトの色区分)。</summary>
    public static readonly (byte R, byte G, byte B, string Label, HazardLevel Level)[] DepthLegend =
    {
        (255, 255, 179, "0.3m未満", HazardLevel.Low),
        (247, 245, 169, "0.3〜0.5m", HazardLevel.Low),
        (248, 225, 166, "0.5〜1.0m", HazardLevel.Medium),
        (255, 216, 192, "1.0〜3.0m", HazardLevel.Medium),
        (255, 183, 183, "3.0〜5.0m", HazardLevel.High),
        (255, 145, 145, "5.0〜10.0m", HazardLevel.High),
        (242, 133, 201, "10.0〜20.0m", HazardLevel.High),
        (220, 122, 220, "20.0m以上", HazardLevel.High),
    };

    /// <summary>1 画素の色 → (表示, 危険度, 並べ替え用の順位)。</summary>
    public static (string Label, HazardLevel Level, int Rank) ClassifyColor(HazardLayer layer, PngColor c)
    {
        if (c.Transparent) return ("区域外", HazardLevel.None, -1);
        if (!layer.Depth)
        {
            // 土砂災害: 赤系 = 特別警戒区域 (レッドゾーン)、黄・橙系 = 警戒区域 (イエローゾーン)
            bool red = c.R > 140 && c.G < 90;
            return red ? ("特別警戒区域 (レッドゾーン)", HazardLevel.High, 2) : ("警戒区域 (イエローゾーン)", HazardLevel.Medium, 1);
        }
        int best = -1, bestD = int.MaxValue;
        for (int i = 0; i < DepthLegend.Length; i++)
        {
            var l = DepthLegend[i];
            int d = (l.R - c.R) * (l.R - c.R) + (l.G - c.G) * (l.G - c.G) + (l.B - c.B) * (l.B - c.B);
            if (d < bestD) { bestD = d; best = i; }
        }
        if (bestD > 40 * 40) return ("区域内 (凡例外の色)", HazardLevel.Unknown, 0);
        return ("浸水深 " + DepthLegend[best].Label, DepthLegend[best].Level, best + 1);
    }

    public static HazardResult ClassifyHazard(HazardLayer layer, PngColor at, List<PngColor> around)
    {
        var p = ClassifyColor(layer, at);
        var max = around.Select(c => ClassifyColor(layer, c)).DefaultIfEmpty(("区域外", HazardLevel.None, -1)).MaxBy(x => x.Item3);
        var level = p.Level != HazardLevel.None ? p.Level : max.Item2 != HazardLevel.None ? HazardLevel.Low : HazardLevel.None;
        string note = p.Level != HazardLevel.None ? "計画地が区域に含まれる。重要事項説明の対象になりうる"
                    : max.Item2 != HazardLevel.None ? "計画地は区域外だが、周囲約50m以内に区域がある"
                    : "計画地・周囲約50mとも区域外";
        return new HazardResult(layer.Name, p.Label, max.Item2 == HazardLevel.None ? "なし" : max.Item1, level, note);
    }

    // ================================================================== 周辺施設・周辺環境
    static readonly (string Category, Func<Dictionary<string, string>, bool> Match)[] FacilityRules =
    {
        ("小学校", t => T(t, "amenity") == "school" && Name(t).Contains("小学校")),
        ("中学校", t => T(t, "amenity") == "school" && Name(t).Contains("中学校")),
        ("幼稚園・保育所", t => T(t, "amenity") is "kindergarten" or "childcare"),
        ("病院", t => T(t, "amenity") == "hospital"),
        ("診療所", t => T(t, "amenity") is "clinic" or "doctors"),
        ("薬局", t => T(t, "amenity") == "pharmacy"),
        ("スーパー", t => T(t, "shop") == "supermarket"),
        ("コンビニ", t => T(t, "shop") == "convenience"),
        ("公園", t => T(t, "leisure") == "park"),
        ("郵便局", t => T(t, "amenity") == "post_office"),
        ("警察 (交番等)", t => T(t, "amenity") == "police"),
        ("消防署", t => T(t, "amenity") == "fire_station"),
        ("役所・出張所", t => T(t, "amenity") == "townhall"),
        ("図書館", t => T(t, "amenity") == "library"),
        ("公民館・集会所", t => T(t, "amenity") == "community_centre"),
    };

    /// <summary>重要事項説明や売買で「説明した方がよい」とされることがある周辺施設 (環境的瑕疵になりうるもの)。</summary>
    static readonly (string Kind, double MaxM, string Reason, Func<Dictionary<string, string>, bool> Match)[] NuisanceRules =
    {
        ("墓地", 500, "心理的な抵抗感を持つ人がいる", t => T(t, "landuse") == "cemetery" || T(t, "amenity") == "grave_yard"),
        ("火葬場", 500, "心理的な抵抗感・煙", t => T(t, "amenity") == "crematorium"),
        ("ごみ処理・処分場", 500, "臭気・車両の出入り", t => T(t, "amenity") == "waste_transfer_station" || T(t, "landuse") == "landfill"),
        ("下水処理場", 500, "臭気", t => T(t, "man_made") == "wastewater_plant"),
        ("変電所・発電所", 500, "騒音・電磁波への不安", t => T(t, "power") is "substation" or "plant"),
        ("高圧送電線", 150, "電磁波への不安・眺望", t => T(t, "power") == "line"),
        ("鉄道 (地上区間)", 100, "騒音・振動", t => T(t, "railway") == "rail"),
        ("高速道路・幹線道路", 100, "騒音・振動・排気ガス", t => T(t, "highway") is "motorway" or "trunk"),
        ("空港・飛行場", 3000, "航空機騒音", t => T(t, "aeroway") == "aerodrome"),
        ("工業地域・工場", 200, "騒音・臭気・大型車両", t => T(t, "landuse") == "industrial"),
        ("ガソリンスタンド", 100, "危険物・臭気", t => T(t, "amenity") == "fuel"),
        ("風俗・遊技施設", 300, "風紀・騒音", t => T(t, "amenity") is "nightclub" or "stripclub" or "gambling" || T(t, "leisure") == "adult_gaming_centre"),
        ("刑務所等", 500, "心理的な抵抗感", t => T(t, "amenity") == "prison"),
        ("軍事施設", 500, "騒音・心理的な抵抗感", t => T(t, "landuse") == "military"),
    };

    public static void ApplySurroundings(RegionReport r, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var elements = doc.RootElement.GetProperty("elements").EnumerateArray()
            .Select(e => (Tags: Tags(e), Dist: Distance(e, r.Latitude, r.Longitude)))
            .Where(e => !double.IsNaN(e.Dist)).ToList();

        r.Facilities = FacilityRules.Select(rule =>
        {
            var hits = elements.Where(e => rule.Match(e.Tags)).OrderBy(e => e.Dist).ToList();
            var n = hits.FirstOrDefault();
            return new FacilityCategory(rule.Category, hits.Count == 0 ? null : Display(n.Tags, rule.Category), hits.Count == 0 ? null : n.Dist, hits.Count(h => h.Dist <= 1000));
        }).ToList();
        r.BusStopsWithin400m = elements.Count(e => T(e.Tags, "highway") == "bus_stop" && e.Dist <= 400);

        r.Landmarks = elements
            .Where(e => (T(e.Tags, "tourism") is "attraction" or "museum" or "viewpoint" || e.Tags.ContainsKey("historic")) && Name(e.Tags).Length > 0)
            .GroupBy(e => Name(e.Tags)).Select(g => g.OrderBy(x => x.Dist).First())
            .OrderBy(e => e.Dist).Take(10)
            .Select(e => new Landmark(Name(e.Tags), LandmarkKind(e.Tags), e.Dist)).ToList();

        r.Nuisances = NuisanceRules.SelectMany(rule => elements
                .Where(e => rule.Match(e.Tags) && e.Dist <= rule.MaxM)
                .OrderBy(e => e.Dist).Take(1)
                .Select(e => new NuisanceItem(rule.Kind, Display(e.Tags, rule.Kind), e.Dist, rule.Reason)))
            .OrderBy(n => n.DistanceM).ToList();
    }

    static string LandmarkKind(Dictionary<string, string> t) => T(t, "tourism") switch
    {
        "museum" => "博物館・美術館",
        "viewpoint" => "展望地",
        "attraction" => "観光名所",
        _ => "史跡・歴史的建造物",
    };

    static string Display(Dictionary<string, string> t, string fallback)
    {
        var n = Name(t);
        return n.Length > 0 ? n : $"({fallback}・名称なし)";
    }

    static string T(Dictionary<string, string> t, string k) => t.TryGetValue(k, out var v) ? v : "";
    static string Name(Dictionary<string, string> t) => t.TryGetValue("name:ja", out var j) ? j : t.TryGetValue("name", out var n) ? n : "";

    static Dictionary<string, string> Tags(JsonElement e)
    {
        var d = new Dictionary<string, string>();
        if (e.TryGetProperty("tags", out var tags))
            foreach (var p in tags.EnumerateObject()) d[p.Name] = p.Value.GetString() ?? "";
        return d;
    }

    /// <summary>要素 (点・線・面・リレーション) までの最短距離 (m)。面の内側なら 0。</summary>
    public static double Distance(JsonElement e, double lat, double lon)
    {
        if (e.TryGetProperty("lat", out var la) && e.TryGetProperty("lon", out var lo))
            return Haversine(lat, lon, la.GetDouble(), lo.GetDouble());
        var lines = new List<List<(double Lat, double Lon)>>();
        if (e.TryGetProperty("geometry", out var g)) lines.Add(Points(g));
        if (e.TryGetProperty("members", out var members))
            foreach (var m in members.EnumerateArray())
                if (m.TryGetProperty("geometry", out var mg)) lines.Add(Points(mg));
        lines.RemoveAll(l => l.Count == 0);
        if (lines.Count == 0) return double.NaN;

        // 平面近似 (m) で点と線分の距離を測る
        double kx = 111320 * Math.Cos(lat * Math.PI / 180), ky = 110574;
        double best = double.MaxValue;
        foreach (var line in lines)
        {
            var pts = line.Select(p => ((p.Lon - lon) * kx, (p.Lat - lat) * ky)).ToList();
            bool closed = pts.Count > 3 && pts[0] == pts[^1];
            if (closed && Inside(pts)) return 0;
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i]; var b = pts[Math.Min(i + 1, pts.Count - 1)];
                best = Math.Min(best, SegDist(a, b));
            }
        }
        return best;
    }

    static List<(double, double)> Points(JsonElement g) =>
        g.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object).Select(p => (p.GetProperty("lat").GetDouble(), p.GetProperty("lon").GetDouble())).ToList();

    static double SegDist((double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
        double t = len2 < 1e-9 ? 0 : Math.Clamp(-(a.X * dx + a.Y * dy) / len2, 0, 1);
        double x = a.X + dx * t, y = a.Y + dy * t;
        return Math.Sqrt(x * x + y * y);
    }

    static bool Inside(List<(double X, double Y)> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > 0) != (b.Y > 0) && 0 < (b.X - a.X) * (0 - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    public static double Haversine(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371008.8;
        double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dp = p2 - p1, dl = (lon2 - lon1) * Math.PI / 180;
        double h = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    // ================================================================== 数字で見る地域の特徴
    /// <summary>集めた統計を全国と比べて、地域の特徴を短い文にする。</summary>
    public static List<string> Characteristics(RegionReport r)
    {
        var list = new List<string>();
        var p = r.Population;
        if (r.CensusHistory.Count >= 2)
        {
            var a = r.CensusHistory[0]; var b = r.CensusHistory[^1];
            double g = (double)b.Total / a.Total - 1;
            list.Add($"国勢調査の人口は {a.Year}年 {a.Total:#,0} 人 → {b.Year}年 {b.Total:#,0} 人 ({g:+0.0%;-0.0%})。" +
                     (g > 0.2 ? "長期的に人口が大きく増えてきた地域です。" : g > 0 ? "緩やかに増えてきた地域です。" : g > -0.1 ? "ほぼ横ばいの地域です。" : "人口が減ってきた地域です。"));
        }
        if (p != null)
        {
            string social = p.SocialChange >= 0 ? $"転入が転出を {p.SocialChange:#,0} 人上回る「転入超過」" : $"転出が転入を {-p.SocialChange:#,0} 人上回る「転出超過」";
            string natural = p.NaturalChange >= 0 ? $"出生が死亡を {p.NaturalChange:#,0} 人上回る「自然増」" : $"死亡が出生を {-p.NaturalChange:#,0} 人上回る「自然減」";
            list.Add($"{p.MovementPeriod}は{natural}、{social}でした (人口の増減率 {p.ChangeRate:+0.00;-0.00}%、全国 {p.NationalChangeRate:+0.00;-0.00}%)。");
            double agedDiff = (p.AgedRatio - p.NationalAgedRatio) * 100;
            list.Add($"高齢化率は {p.AgedRatio:P1} で、全国 ({p.NationalAgedRatio:P1}) より {Math.Abs(agedDiff):0.0} ポイント{(agedDiff < 0 ? "低い" : "高い")}。" +
                     $"年少人口の割合は {p.Under15Ratio:P1} (全国 {p.NationalUnder15Ratio:P1})。");
            if (p.NationalPersonsPerHousehold > 0)
                list.Add($"1世帯あたりの人数は {p.PersonsPerHousehold:0.00} 人 (全国 {p.NationalPersonsPerHousehold:0.00} 人)。" +
                         (p.PersonsPerHousehold < p.NationalPersonsPerHousehold - 0.15 ? "単身・少人数の世帯が多い地域です。"
                          : p.PersonsPerHousehold > p.NationalPersonsPerHousehold + 0.15 ? "家族世帯が多い地域です。" : "全国並みの世帯構成です。"));
            if (r.Profile?.AreaKm2 is > 0 and var area)
            {
                double dens = p.Total / area;
                list.Add($"人口密度は {dens:#,0} 人/km²。" + (dens >= 10000 ? "大都市の都心部並みの高密度です。" : dens >= 4000 ? "市街地が広がる地域です。"
                    : dens >= 1000 ? "市街地と郊外が混在する地域です。" : "郊外・農村部の性格が強い地域です。"));
            }
        }
        if (r.Stations.FirstOrDefault() is { } s)
        {
            int lines = r.Stations.SelectMany(x => x.Lines.Split('・')).Distinct().Count();
            list.Add($"最寄りの{s.Name}まで徒歩約 {s.WalkMinutes} 分。周辺の駅で {lines} 路線が利用できます。");
        }
        var conv = r.Facilities.FirstOrDefault(f => f.Category == "コンビニ");
        var sup = r.Facilities.FirstOrDefault(f => f.Category == "スーパー");
        if (conv != null && sup != null)
            list.Add($"半径1km以内にスーパー {sup.CountWithin1km} 店・コンビニ {conv.CountWithin1km} 店 (OpenStreetMap 登録分)。" +
                     (sup.CountWithin1km + conv.CountWithin1km >= 20 ? "日常の買い物に便利な地域です。" : sup.CountWithin1km == 0 ? "スーパーが近くに無く、車での買い物が前提になりそうです。" : ""));
        return list;
    }

    // ================================================================== 自動では確認できない項目
    /// <summary>
    /// 宅地建物取引で説明が必要になりうる事項のうち、無料の公開 API では確認できないもの。
    /// 「確認済み」にはせず、どこで確認するかを示す。
    /// </summary>
    public static List<ChecklistItem> Checklist(RegionReport r)
    {
        string city = r.City.Length > 0 ? r.MunicipalityName : "所在地の市区町村";
        return new List<ChecklistItem>
        {
            new("都市計画・建築の制限 (用途地域、建ぺい率・容積率、高さ・日影規制、防火地域)", $"{city}の都市計画課・都市計画図 / 国土交通省「不動産情報ライブラリ」", "要確認"),
            new("接道状況・私道負担・セットバック", $"{city}の道路台帳・建築指導課、現地調査", "要確認"),
            new("人の死に関する事案 (心理的瑕疵)", "売主・管理会社への聞き取り (国土交通省「宅地建物取引業者による人の死の告知に関するガイドライン」)", "要確認 (公的データなし)"),
            new("土壌汚染 (要措置区域・形質変更時要届出区域)", "都道府県・政令市の土壌汚染対策法の区域台帳、土地の履歴 (地歴)", "要確認"),
            new("埋蔵文化財包蔵地", $"{city}の教育委員会 (文化財担当)", "要確認"),
            new("液状化・大規模盛土造成地", $"{city}の液状化ハザードマップ・大規模盛土造成地マップ", "要確認"),
            new("過去の浸水実績", $"{city}の浸水実績図・水害履歴", "要確認"),
            new("騒音・振動・臭気・電波障害などの生活環境", "現地調査 (時間帯・曜日を変えて)", "要確認"),
            new("近隣の建築計画・紛争", $"{city}の建築計画の標識・近隣への聞き取り", "要確認"),
            new("境界・越境物", "法務局の地積測量図・現地の境界標", "要確認"),
        };
    }
}
