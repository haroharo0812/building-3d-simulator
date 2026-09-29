using System.Net;
using BuildingSim.Core.PublicData;

namespace BuildingSim.Tests;

/// <summary>公開APIの応答の解釈 (ネットに繋がずに、実際の応答と同じ形の JSON で確認する)。</summary>
public class PublicDataTests
{
    [Fact]
    public void 国土地理院の住所検索結果を読める()
    {
        const string json = """[{"geometry":{"coordinates":[139.767197,35.681561],"type":"Point"},"type":"Feature","properties":{"addressCode":"","title":"東京都千代田区丸の内"}}]""";
        var r = PublicDataClient.ParseGsiAddress(json);
        Assert.Single(r);
        Assert.Equal("東京都千代田区丸の内", r[0].Title);
        Assert.Equal(35.681561, r[0].Latitude);
        Assert.Equal(139.767197, r[0].Longitude);
        Assert.Empty(PublicDataClient.ParseGsiAddress("[]"));
    }

    [Fact]
    public void 国土地理院の標高と範囲外を読める()
    {
        var ok = PublicDataClient.ParseGsiElevation("""{"elevation":3.6,"hsrc":"1m（レーザ）"}""");
        Assert.Equal(3.6, ok.Elevation);
        Assert.Equal("1m（レーザ）", ok.Source);
        var sea = PublicDataClient.ParseGsiElevation("""{"elevation":"-----","hsrc":"-----"}""");
        Assert.Null(sea.Elevation);
    }

    [Fact]
    public void OpenMeteoの日別値を月別に集計し単位を換算する()
    {
        const string json = """
        {"latitude":35.67,"longitude":139.8,"daily_units":{},"daily":{
          "time":["2025-01-01","2025-01-02","2025-02-01"],
          "temperature_2m_mean":[7.0,5.0,9.0],
          "shortwave_radiation_sum":[36.0,18.0,null],
          "wind_speed_10m_mean":[36.0,0.0,18.0],
          "precipitation_sum":[1.0,3.0,0.0]}}
        """;
        var c = PublicDataClient.ParseOpenMeteoDaily(json);
        Assert.Equal(6.0, c.MeanTemp[0], 9);
        Assert.Equal(7.5, c.GhiKWhPerDay[0], 9);       // (10 + 5) / 2 kWh
        Assert.True(double.IsNaN(c.GhiKWhPerDay[1]));  // null のみの月は欠測
        Assert.Equal(5.0, c.WindMs[0], 9);             // (10 + 0) / 2 m/s
        Assert.Equal(2.0 * 31, c.PrecipMm[0], 9);      // 日平均 2mm × 31日
        Assert.True(double.IsNaN(c.MeanTemp[5]));
        Assert.False(c.HasSolar);
    }

    [Fact]
    public void OpenMeteoのエラー応答は例外にする()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            PublicDataClient.ParseOpenMeteoDaily("""{"error":true,"reason":"Parameter 'start_date' is out of allowed range"}"""));
        Assert.Contains("out of allowed range", ex.Message);
    }

    [Fact]
    public void Overpassの建物を敷地座標に変換し高さを推定する()
    {
        double lat = 35.0, lon = 135.0;
        double dLat = 10 / 110574.0, dLon = 10 / (111320 * Math.Cos(35 * Math.PI / 180));
        string P(double y, double x) => $$"""{"lat":{{lat + y * dLat}},"lon":{{lon + x * dLon}}}""";
        string sq = $"[{P(1, 1)},{P(1, 2)},{P(2, 2)},{P(2, 1)},{P(1, 1)}]";
        string json = $$"""
        {"elements":[
          {"type":"way","id":1,"tags":{"building":"yes","height":"25 m","name":"Aビル"},"geometry":{{sq}}},
          {"type":"way","id":2,"tags":{"building":"yes","building:levels":"4"},"geometry":{{sq}}},
          {"type":"way","id":3,"tags":{"building":"house"},"geometry":{{sq}}},
          {"type":"way","id":4,"tags":{"building":"yes"},"geometry":[{{P(0, 0)}},{{P(0, 1)}}]}
        ]}
        """;
        var list = PublicDataClient.ParseOverpass(json, lat, lon);
        Assert.Equal(3, list.Count);
        Assert.Equal(25, list[0].Height);
        Assert.Equal("Aビル", list[0].Name);
        Assert.Equal(12, list[1].Height);
        Assert.Equal("既定値", list[2].HeightSource);
        Assert.Equal(4, list[0].Footprint.Count);            // 閉じ点は除く
        Assert.Equal(10, list[0].Footprint[0].X, 1);
        Assert.Equal(10, list[0].Footprint[0].Y, 1);
        Assert.Equal(100, list[0].Area, 0);
    }

    [Fact]
    public void 緯度経度とローカル座標は往復できる()
    {
        var p = LocalProjection.ToLocal(35.001, 135.002, 35, 135);
        var (la, lo) = LocalProjection.ToLatLon(p, 35, 135);
        Assert.Equal(35.001, la, 9);
        Assert.Equal(135.002, lo, 9);
        Assert.InRange(p.Y, 110, 111);
    }

    [Fact]
    public void 内蔵気象は最寄りの都市を返す()
    {
        var c = BuiltInClimate.Nearest(34.7, 135.5);
        Assert.Contains("大阪", c.Source);
        Assert.True(c.HasSolar);
        Assert.True(c.MeanTemp[7] > c.MeanTemp[0]);
        Assert.Contains("那覇", BuiltInClimate.Nearest(26.3, 127.8).Source);
    }

    [Fact]
    public async Task 取得結果はキャッシュされ2回目は通信しない()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var handler = new CountingHandler("""[{"geometry":{"coordinates":[135.5,34.7]},"properties":{"title":"大阪市"}}]""");
        using var client = new PublicDataClient(new DataCache(dir), handler);
        var a = await client.SearchAddressAsync("大阪市");
        var b = await client.SearchAddressAsync("大阪市");
        Assert.Equal(1, handler.Calls);
        Assert.Equal(a[0], b[0]);
        Assert.Contains("User-Agent", handler.LastHeaders);
        Assert.Contains("msearch.gsi.go.jp", handler.LastUrl);
    }

    [Fact]
    public async Task 通信エラーは例外として伝わりキャッシュされない()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var handler = new CountingHandler("busy", HttpStatusCode.TooManyRequests);
        using var client = new PublicDataClient(new DataCache(dir), handler);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetNeighborBuildingsAsync(35, 135, 100));
        Assert.Empty(Directory.GetFiles(dir));
    }

    sealed class CountingHandler(string body, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls;
        public string LastHeaders = "", LastUrl = "";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastUrl = request.RequestUri!.ToString();
            LastHeaders = request.Headers.ToString();
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }
}
