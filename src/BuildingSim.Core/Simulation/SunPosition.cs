using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.Simulation;

/// <summary>太陽位置。方位角は北=0 から時計回り、高度は水平=0。</summary>
public readonly record struct SunAngles(double AltitudeDeg, double AzimuthDeg)
{
    public bool AboveHorizon => AltitudeDeg > 0;

    /// <summary>地点から太陽へ向かう単位ベクトル (x=東, y=北, z=上)。</summary>
    public Vec3 Direction
    {
        get
        {
            double alt = AltitudeDeg * Math.PI / 180, az = AzimuthDeg * Math.PI / 180;
            return new Vec3(Math.Sin(az) * Math.Cos(alt), Math.Cos(az) * Math.Cos(alt), Math.Sin(alt));
        }
    }
}

/// <summary>
/// NOAA (米国海洋大気庁) が公開している簡易式による太陽位置計算。精度は ±0.5° 程度で学習用には十分。
/// 時刻は「日本標準時 (UTC+9)」などの地方標準時で与える。
/// </summary>
public static class SunPosition
{
    public static SunAngles Compute(DateTime localStandardTime, double latitude, double longitude, double timeZoneHours = 9)
    {
        var (eqTime, decl) = Orbit(localStandardTime);
        double minutes = localStandardTime.Hour * 60 + localStandardTime.Minute + localStandardTime.Second / 60.0;
        double trueSolarMin = minutes + eqTime + 4 * longitude - 60 * timeZoneHours;
        return FromHourAngle(trueSolarMin / 4 - 180, decl, latitude);
    }

    /// <summary>真太陽時 (南中 = 12:00) で指定する。日影規制は真太陽時の 8〜16 時で測る。</summary>
    public static SunAngles ComputeTrueSolar(DateTime date, double trueSolarHours, double latitude)
    {
        var (_, decl) = Orbit(date.Date.AddHours(12));
        return FromHourAngle(trueSolarHours * 15 - 180, decl, latitude);
    }

    /// <summary>真太陽時 → 地方標準時の差 (分)。</summary>
    public static double TrueSolarOffsetMinutes(DateTime date, double longitude, double timeZoneHours = 9)
    {
        var (eqTime, _) = Orbit(date.Date.AddHours(12));
        return eqTime + 4 * longitude - 60 * timeZoneHours;
    }

    /// <summary>均時差 (分) と赤緯 (rad)。</summary>
    public static (double EqTimeMinutes, double DeclinationRad) Orbit(DateTime t)
    {
        int days = DateTime.IsLeapYear(t.Year) ? 366 : 365;
        double g = 2 * Math.PI / days * (t.DayOfYear - 1 + (t.Hour - 12) / 24.0);
        double eq = 229.18 * (0.000075 + 0.001868 * Math.Cos(g) - 0.032077 * Math.Sin(g)
                             - 0.014615 * Math.Cos(2 * g) - 0.040849 * Math.Sin(2 * g));
        double decl = 0.006918 - 0.399912 * Math.Cos(g) + 0.070257 * Math.Sin(g)
                      - 0.006758 * Math.Cos(2 * g) + 0.000907 * Math.Sin(2 * g)
                      - 0.002697 * Math.Cos(3 * g) + 0.00148 * Math.Sin(3 * g);
        return (eq, decl);
    }

    static SunAngles FromHourAngle(double hourAngleDeg, double decl, double latitude)
    {
        double ha = hourAngleDeg * Math.PI / 180, lat = latitude * Math.PI / 180;
        double cosZ = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(ha);
        cosZ = Math.Clamp(cosZ, -1, 1);
        double alt = 90 - Math.Acos(cosZ) * 180 / Math.PI;
        double az = Math.Atan2(Math.Sin(ha), Math.Cos(ha) * Math.Sin(lat) - Math.Tan(decl) * Math.Cos(lat)) * 180 / Math.PI + 180;
        return new SunAngles(alt, (az + 360) % 360);
    }

    /// <summary>その日の日の出・日の入り (地方標準時の時)。白夜・極夜では null。</summary>
    public static (double Sunrise, double Sunset)? SunriseSunset(DateTime date, double latitude, double longitude, double tz = 9)
    {
        var (_, decl) = Orbit(date.Date.AddHours(12));
        double lat = latitude * Math.PI / 180;
        double cosH = (Math.Cos(90.833 * Math.PI / 180) - Math.Sin(lat) * Math.Sin(decl)) / (Math.Cos(lat) * Math.Cos(decl));
        if (cosH < -1 || cosH > 1) return null;
        double h = Math.Acos(cosH) * 180 / Math.PI / 15; // 時間
        double noon = 12 - TrueSolarOffsetMinutes(date, longitude, tz) / 60;
        return (noon - h, noon + h);
    }
}
