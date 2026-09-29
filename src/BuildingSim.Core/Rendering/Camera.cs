using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.Rendering;

/// <summary>
/// 注視点のまわりを回る (オービット) カメラ。
/// Yaw = 注視点から見たカメラの方位 (北=0, 東=90)、Pitch = 見下ろし角。
/// </summary>
public sealed class Camera
{
    public Vec3 Target { get; set; } = new(0, 0, 10);
    public double Yaw { get; set; } = 150;
    public double Pitch { get; set; } = 25;
    public double Distance { get; set; } = 90;
    public double FovDeg { get; set; } = 40;
    public bool Orthographic { get; set; }

    public Camera Clone() => (Camera)MemberwiseClone();

    public Vec3 Position
    {
        get
        {
            double y = Yaw * Math.PI / 180, p = Pitch * Math.PI / 180;
            return Target + new Vec3(Math.Sin(y) * Math.Cos(p), Math.Cos(y) * Math.Cos(p), Math.Sin(p)) * Distance;
        }
    }

    /// <summary>右・上・前 の単位ベクトル。</summary>
    public (Vec3 Right, Vec3 Up, Vec3 Forward) Basis()
    {
        var f = (Target - Position).Normalized();
        var r = f.Cross(Vec3.UnitZ);
        if (r.Length < 1e-6) r = new Vec3(1, 0, 0); // 真上から見下ろすとき
        r = r.Normalized();
        return (r, r.Cross(f).Normalized(), f);
    }

    /// <summary>平行投影のときに画面の縦半分に写る長さ (m)。</summary>
    public double OrthoHalfHeight => Distance * Math.Tan(FovDeg * Math.PI / 360);

    /// <summary>建物全体が収まる位置に合わせる。</summary>
    public void Frame(Vec3 min, Vec3 max)
    {
        Target = (min + max) / 2;
        double radius = Math.Max((max - min).Length / 2, 1);
        Distance = radius / Math.Sin(FovDeg * Math.PI / 360) * 1.05;
    }

    public static Camera Preset(string name, Vec3 min, Vec3 max)
    {
        var c = new Camera();
        switch (name)
        {
            case "南東": c.Yaw = 135; c.Pitch = 25; break;
            case "南西": c.Yaw = 225; c.Pitch = 25; break;
            case "北東": c.Yaw = 45; c.Pitch = 25; break;
            case "北西": c.Yaw = 315; c.Pitch = 25; break;
            case "真上": c.Yaw = 180; c.Pitch = 89.9; break;
            case "鳥瞰": c.Yaw = 160; c.Pitch = 50; break;
            case "人の目線": c.Yaw = 170; c.Pitch = 3; break;
            default: c.Yaw = 150; c.Pitch = 25; break;
        }
        c.Frame(min, max);
        if (name == "人の目線") { c.Target = c.Target with { Z = Math.Min(c.Target.Z, 12) }; c.Distance *= 1.1; }
        return c;
    }
}
