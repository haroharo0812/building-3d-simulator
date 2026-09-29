using BuildingSim.Core.Geometry;

namespace BuildingSim.Core.Model;

/// <summary>
/// 平面形状 (回転前のローカル座標。中心が原点、正面 = -y 側)。
/// Rings[0] は外周 (反時計回り)、それ以外は中庭などの穴 (時計回り)。
/// Parts は床・屋根を張るための凸多角形への分割 (反時計回り)。
/// </summary>
public sealed class Footprint
{
    public List<List<Vec2>> Rings { get; } = new();
    public List<List<Vec2>> Parts { get; } = new();

    public double Area => Rings.Sum(r => Polygon2.SignedArea(r));

    public static Footprint Create(BuildingParameters p)
    {
        double w = p.Width, d = p.Depth, hw = w / 2, hd = d / 2;
        double t = p.WingRatio * Math.Min(w, d);
        var f = new Footprint();
        switch (p.Shape)
        {
            case FootprintShape.LShape:
                // 正面 (南) に全幅の棟、西側に北へ伸びる翼
                f.Rings.Add(new() { new(-hw, -hd), new(hw, -hd), new(hw, -hd + t), new(-hw + t, -hd + t), new(-hw + t, hd), new(-hw, hd) });
                f.Parts.Add(Rect(-hw, -hd, hw, -hd + t));
                f.Parts.Add(Rect(-hw, -hd + t, -hw + t, hd));
                break;
            case FootprintShape.UShape:
                // 北側が開いたコの字
                t = Math.Min(t, w / 2 - 1);
                f.Rings.Add(new() { new(-hw, -hd), new(hw, -hd), new(hw, hd), new(hw - t, hd), new(hw - t, -hd + t), new(-hw + t, -hd + t), new(-hw + t, hd), new(-hw, hd) });
                f.Parts.Add(Rect(-hw, -hd, hw, -hd + t));
                f.Parts.Add(Rect(-hw, -hd + t, -hw + t, hd));
                f.Parts.Add(Rect(hw - t, -hd + t, hw, hd));
                break;
            case FootprintShape.Courtyard:
                t = Math.Min(t, Math.Min(w, d) / 2 - 1);
                f.Rings.Add(Rect(-hw, -hd, hw, hd));
                var hole = Rect(-hw + t, -hd + t, hw - t, hd - t);
                hole.Reverse(); // 穴は時計回り
                f.Rings.Add(hole);
                f.Parts.Add(Rect(-hw, -hd, hw, -hd + t));
                f.Parts.Add(Rect(-hw, hd - t, hw, hd));
                f.Parts.Add(Rect(-hw, -hd + t, -hw + t, hd - t));
                f.Parts.Add(Rect(hw - t, -hd + t, hw, hd - t));
                break;
            case FootprintShape.Ellipse:
                const int n = 32;
                var ring = new List<Vec2>();
                for (int i = 0; i < n; i++)
                {
                    // 正面中央 (-y) から始めて反時計回り
                    var a = -Math.PI / 2 + 2 * Math.PI * i / n;
                    ring.Add(new(hw * Math.Cos(a), hd * Math.Sin(a)));
                }
                f.Rings.Add(ring);
                f.Parts.Add(ring);
                break;
            default:
                f.Rings.Add(Rect(-hw, -hd, hw, hd));
                f.Parts.Add(Rect(-hw, -hd, hw, hd));
                break;
        }
        return f;
    }

    static List<Vec2> Rect(double x0, double y0, double x1, double y1) =>
        new() { new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1) };

    public static bool IsAxisRect(List<Vec2> p) =>
        p.Count == 4 && Math.Abs(p[0].Y - p[1].Y) < 1e-9 && Math.Abs(p[1].X - p[2].X) < 1e-9 &&
        Math.Abs(p[2].Y - p[3].Y) < 1e-9 && Math.Abs(p[3].X - p[0].X) < 1e-9;
}
