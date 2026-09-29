using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.PublicData;

public sealed record GeoPoint(string Title, double Latitude, double Longitude);

/// <summary>月別の気象データ (1〜12月)。</summary>
public sealed class ClimateData
{
    public string Source { get; set; } = "";
    public string Period { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    /// <summary>月平均気温 (℃)。</summary>
    public double[] MeanTemp { get; set; } = new double[12];
    /// <summary>水平面全天日射量の日平均 (kWh/m²/日)。欠測は NaN。</summary>
    public double[] GhiKWhPerDay { get; set; } = new double[12];
    /// <summary>平均風速 (m/s)。欠測は NaN。</summary>
    public double[] WindMs { get; set; } = new double[12];
    /// <summary>月降水量 (mm)。欠測は NaN。</summary>
    public double[] PrecipMm { get; set; } = new double[12];
    public DateTime FetchedAt { get; set; } = DateTime.Now;

    public bool HasSolar => GhiKWhPerDay.All(v => !double.IsNaN(v) && v > 0);
}

/// <summary>周辺建物 (OpenStreetMap など)。座標は敷地中心を原点としたメートル。</summary>
public sealed class NeighborBuilding
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public List<Vec2> Footprint { get; set; } = new();
    public double Height { get; set; }
    /// <summary>高さの根拠 ("height タグ" / "階数×3m" / "既定値")。</summary>
    public string HeightSource { get; set; } = "";
    public double Area => Math.Abs(Polygon2.SignedArea(Footprint));
}

/// <summary>緯度経度 ⇔ 敷地のローカル座標 (m) の変換。数百 m 程度の範囲なら平面近似で十分。</summary>
public static class LocalProjection
{
    const double MetersPerDegLat = 110_574;
    const double MetersPerDegLonAtEquator = 111_320;

    public static Vec2 ToLocal(double lat, double lon, double originLat, double originLon) =>
        new((lon - originLon) * MetersPerDegLonAtEquator * Math.Cos(originLat * Math.PI / 180),
            (lat - originLat) * MetersPerDegLat);

    public static (double Lat, double Lon) ToLatLon(Vec2 p, double originLat, double originLon) =>
        (originLat + p.Y / MetersPerDegLat,
         originLon + p.X / (MetersPerDegLonAtEquator * Math.Cos(originLat * Math.PI / 180)));
}

/// <summary>
/// ネットに繋がらないときのための主要都市の概略気象値 (気象庁の平年値 1991-2020 を丸めた学習用の目安)。
/// 日射量は公開されている全天日射量の平年値の傾向をもとにした概略値。
/// </summary>
public static class BuiltInClimate
{
    public sealed record City(string Name, double Lat, double Lon, double[] Temp, double[] Ghi);

    public static IReadOnlyList<City> Cities { get; } = new List<City>
    {
        new("札幌", 43.0621, 141.3544,
            new[] { -3.2, -2.7, 1.1, 7.3, 13.0, 17.0, 21.1, 22.3, 18.6, 12.1, 5.2, -0.9 },
            new[] { 1.8, 2.7, 3.8, 4.6, 5.0, 4.9, 4.4, 4.1, 3.6, 2.7, 1.8, 1.5 }),
        new("仙台", 38.2682, 140.8694,
            new[] { 2.0, 2.4, 5.5, 10.7, 15.6, 19.2, 22.9, 24.4, 21.2, 15.7, 9.8, 4.5 },
            new[] { 2.3, 3.0, 3.8, 4.6, 4.8, 4.2, 4.0, 4.2, 3.4, 2.8, 2.2, 2.0 }),
        new("東京 (千代田区)", 35.6812, 139.7671,
            new[] { 5.4, 6.1, 9.4, 14.3, 18.8, 21.9, 25.7, 26.9, 23.3, 18.0, 12.5, 7.7 },
            new[] { 2.4, 3.0, 3.5, 4.2, 4.5, 3.8, 4.2, 4.4, 3.3, 2.7, 2.3, 2.1 }),
        new("名古屋", 35.1709, 136.8815,
            new[] { 4.8, 5.5, 9.2, 14.6, 19.4, 23.0, 26.9, 28.2, 24.5, 18.6, 12.6, 7.2 },
            new[] { 2.5, 3.2, 3.9, 4.6, 4.9, 4.2, 4.5, 4.8, 3.7, 3.1, 2.5, 2.2 }),
        new("大阪", 34.7025, 135.4959,
            new[] { 6.2, 6.6, 9.9, 15.2, 20.0, 23.6, 27.7, 29.0, 25.2, 19.5, 13.8, 8.7 },
            new[] { 2.4, 3.1, 3.8, 4.6, 4.9, 4.3, 4.6, 5.0, 3.8, 3.1, 2.5, 2.2 }),
        new("広島", 34.3966, 132.4596,
            new[] { 5.4, 6.2, 9.4, 14.7, 19.4, 23.1, 27.2, 28.5, 24.7, 18.8, 12.8, 7.6 },
            new[] { 2.4, 3.1, 3.9, 4.7, 5.0, 4.3, 4.5, 5.0, 3.9, 3.3, 2.5, 2.2 }),
        new("福岡", 33.5902, 130.4207,
            new[] { 6.9, 7.8, 10.8, 15.4, 19.9, 23.3, 27.4, 28.4, 24.7, 19.6, 14.2, 9.1 },
            new[] { 2.2, 2.9, 3.7, 4.6, 4.9, 4.2, 4.6, 4.9, 3.9, 3.4, 2.5, 2.1 }),
        new("那覇", 26.2124, 127.6809,
            new[] { 17.3, 17.5, 19.1, 21.5, 24.2, 27.2, 29.1, 29.0, 27.9, 25.5, 22.5, 19.0 },
            new[] { 2.4, 2.8, 3.4, 4.1, 4.3, 4.7, 5.6, 5.3, 4.8, 3.9, 3.0, 2.5 }),
    };

    public static ClimateData ToClimate(City c) => new()
    {
        Source = "内蔵の概略値 (気象庁平年値を丸めた学習用の目安)",
        Period = "平年値 1991-2020 (概略)",
        Latitude = c.Lat,
        Longitude = c.Lon,
        MeanTemp = (double[])c.Temp.Clone(),
        GhiKWhPerDay = (double[])c.Ghi.Clone(),
        WindMs = Enumerable.Repeat(double.NaN, 12).ToArray(),
        PrecipMm = Enumerable.Repeat(double.NaN, 12).ToArray(),
    };

    /// <summary>一番近い内蔵都市の値を返す。</summary>
    public static ClimateData Nearest(double lat, double lon)
    {
        var c = Cities.MinBy(x => Math.Pow(x.Lat - lat, 2) + Math.Pow((x.Lon - lon) * Math.Cos(lat * Math.PI / 180), 2))!;
        var d = ToClimate(c);
        d.Source += $" / 最寄り: {c.Name}";
        return d;
    }
}
