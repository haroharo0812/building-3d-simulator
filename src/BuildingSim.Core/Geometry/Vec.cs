namespace BuildingSim.Core.Geometry;

/// <summary>3次元ベクトル。座標系は x=東, y=北, z=上 (単位 m)。</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static readonly Vec3 Zero = new(0, 0, 0);
    public static readonly Vec3 UnitZ = new(0, 0, 1);

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator *(double s, Vec3 a) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator /(Vec3 a, double s) => new(a.X / s, a.Y / s, a.Z / s);

    public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vec3 Cross(Vec3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    public Vec3 Normalized()
    {
        var len = Length;
        return len < 1e-12 ? Zero : this / len;
    }

    public static Vec3 Lerp(Vec3 a, Vec3 b, double t) => a + (b - a) * t;
    public Vec2 XY => new(X, Y);
    public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
}

/// <summary>平面 (x=東, y=北) 上の2次元ベクトル。</summary>
public readonly record struct Vec2(double X, double Y)
{
    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);
    public double Dot(Vec2 b) => X * b.X + Y * b.Y;
    public double Cross(Vec2 b) => X * b.Y - Y * b.X;
    public double Length => Math.Sqrt(X * X + Y * Y);
    public Vec2 Normalized() { var l = Length; return l < 1e-12 ? this : new(X / l, Y / l); }
    public Vec3 At(double z) => new(X, Y, z);

    /// <summary>原点まわりに反時計回りに回転する (度)。</summary>
    public Vec2 Rotate(double degrees)
    {
        var r = degrees * Math.PI / 180;
        var c = Math.Cos(r); var s = Math.Sin(r);
        return new(X * c - Y * s, X * s + Y * c);
    }
}

/// <summary>2次元多角形の汎用処理。</summary>
public static class Polygon2
{
    /// <summary>符号付き面積。反時計回りで正。</summary>
    public static double SignedArea(IReadOnlyList<Vec2> p)
    {
        double a = 0;
        for (int i = 0; i < p.Count; i++)
        {
            var q = p[(i + 1) % p.Count];
            a += p[i].X * q.Y - q.X * p[i].Y;
        }
        return a / 2;
    }

    public static bool Contains(IReadOnlyList<Vec2> poly, Vec2 pt)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > pt.Y) != (b.Y > pt.Y) &&
                pt.X < (b.X - a.X) * (pt.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>耳切り法による単純多角形の三角形分割 (穴なし)。戻り値は頂点インデックスの3つ組。</summary>
    public static List<(int A, int B, int C)> Triangulate(IReadOnlyList<Vec2> poly)
    {
        var result = new List<(int, int, int)>();
        int n = poly.Count;
        if (n < 3) return result;
        var idx = Enumerable.Range(0, n).ToList();
        if (SignedArea(poly) < 0) idx.Reverse();

        int guard = 0;
        while (idx.Count > 3 && guard++ < 10000)
        {
            bool clipped = false;
            for (int i = 0; i < idx.Count; i++)
            {
                int ia = idx[(i + idx.Count - 1) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                var a = poly[ia]; var b = poly[ib]; var c = poly[ic];
                if ((b - a).Cross(c - b) <= 1e-12) continue; // 凹頂点
                bool anyInside = false;
                foreach (var k in idx)
                {
                    if (k == ia || k == ib || k == ic) continue;
                    if (PointInTriangle(poly[k], a, b, c)) { anyInside = true; break; }
                }
                if (anyInside) continue;
                result.Add((ia, ib, ic));
                idx.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped) break; // 自己交差などで耳が見つからない場合は打ち切り
        }
        if (idx.Count == 3) result.Add((idx[0], idx[1], idx[2]));
        return result;
    }

    static bool PointInTriangle(Vec2 p, Vec2 a, Vec2 b, Vec2 c)
    {
        double d1 = (b - a).Cross(p - a), d2 = (c - b).Cross(p - b), d3 = (a - c).Cross(p - c);
        return d1 >= -1e-12 && d2 >= -1e-12 && d3 >= -1e-12;
    }
}
