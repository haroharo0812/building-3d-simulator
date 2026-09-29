using BuildingSim.Core.Geometry;
using BuildingSim.Core.Model;

namespace BuildingSim.Core.Schedule;

/// <summary>ある日の施工状況 (3D の施工ステップ図に使う)。</summary>
public sealed class ConstructionState
{
    public DateTime Date { get; init; }
    public double Dig { get; init; }            // 根切りの進み 0〜1
    public double Foundation { get; init; }
    public double FrameHeight { get; init; }    // 躯体が立ち上がった高さ (m)
    public bool FrameComplete { get; init; }
    public double Roof { get; init; }
    public double ExteriorHeight { get; init; } // 外装が仕上がった高さ (m、下から)
    public double ScaffoldHeight { get; init; } // 0 なら足場なし
    public List<string> Active { get; init; } = new();
    public double Progress { get; init; }       // 出来高 0〜1
}

/// <summary>工程表から「その日の建物の姿」を作る。</summary>
public static class ConstructionStage
{
    public static ConstructionState StateAt(BuildingModel m, ScheduleResult s, DateTime date, bool useActual)
    {
        int e = s.Calendar.ElapsedAt(date);
        double P(string id) => s[id] is { } t ? (useActual ? t.Actual : t.PlannedAt(e)) : 1;
        var p = m.Params;
        double top = m.WallTop;

        double frame;
        if (p.Structure == StructureType.Wood) frame = top * P("KW");
        else if (p.Structure == StructureType.Steel) frame = top * P("STL");
        else
        {
            frame = 0;
            for (int i = 0; i < p.Floors; i++)
            {
                double f = P($"K{i + 1}");
                frame += (m.Levels[i + 1] - m.Levels[i]) * f;
                if (f < 1) break;
            }
        }
        double scf = P("SCF") > 0 && P("SCFD") < 1 ? Math.Min(frame + 1.8, m.MaxHeight + 1.5) : 0;
        if (p.Structure == StructureType.Wood && P("SCF") > 0 && P("SCFD") < 1) scf = m.MaxHeight + 1.0;
        return new ConstructionState
        {
            Date = date,
            Dig = P("DIG"),
            Foundation = P("FND"),
            FrameHeight = frame,
            FrameComplete = frame >= top - 1e-6,
            Roof = P("ROOF"),
            ExteriorHeight = top * P("EXT"),
            ScaffoldHeight = scf,
            Active = useActual
                ? s.Tasks.Where(t => t.Actual > 0 && t.Actual < 1).Select(t => t.Name).ToList()
                : s.ActiveAt(date).Select(t => t.Name).ToList(),
            Progress = useActual ? s.EarnedValue : s.PlannedValueAt(date),
        };
    }

    public static uint StructureColor(StructureType t) => t switch
    {
        StructureType.RC => 0xFFB7B5AE,     // コンクリート打放し
        StructureType.Steel => 0xFF9A5B45,  // 錆止め塗装の鉄骨
        _ => 0xFFD6B98C,                    // 木材
    };

    /// <summary>その日の状態の建物メッシュ (足場は線で表す)。</summary>
    public static Mesh BuildMesh(BuildingModel m, ConstructionState st)
    {
        var mesh = new Mesh();
        var p = m.Params;
        uint sc = StructureColor(p.Structure);
        double top = m.WallTop;

        // 根切り中は掘削範囲を土色で示す
        if (st.Dig > 0 && st.Foundation < 1)
        {
            var ring = m.WorldRings[0];
            double x0 = ring.Min(v => v.X) - 1, x1 = ring.Max(v => v.X) + 1, y0 = ring.Min(v => v.Y) - 1, y1 = ring.Max(v => v.Y) + 1;
            mesh.AddQuad(new(x0, y0, 0.03), new(x1, y0, 0.03), new(x1, y1, 0.03), new(x0, y1, 0.03), 0xFF8B6B4A, SurfaceKind.Slab);
        }

        foreach (var t in m.Mesh.Tris)
        {
            double zc = (t.A.Z + t.B.Z + t.C.Z) / 3;
            double zmax = Math.Max(t.A.Z, Math.Max(t.B.Z, t.C.Z));
            switch (t.Kind)
            {
                case SurfaceKind.Slab:
                    if (zc < 0.01) { if (st.Foundation >= 1) mesh.Tris.Add(t); }
                    else if (zc <= st.FrameHeight + 0.01) mesh.Tris.Add(t);
                    break;
                case SurfaceKind.Roof:
                    if (zmax > top + 0.01 || zc > top - 0.01)
                    {
                        // 屋根: 陸屋根は最上階の躯体と同時、勾配屋根は上棟 (躯体完了) で現れる
                        if (!st.FrameComplete) break;
                        uint rc = st.Roof >= 1 ? t.Color : p.Roof == RoofType.Flat ? sc : 0xFFC9A66B; // 下地 (野地板)
                        mesh.Tris.Add(t with { Color = rc });
                    }
                    break;
                default:
                    bool aboveTop = t.Kind == SurfaceKind.Wall && Math.Min(t.A.Z, Math.Min(t.B.Z, t.C.Z)) >= top - 1e-6; // 妻壁
                    if (aboveTop ? !st.FrameComplete : zc > st.FrameHeight + 0.01) break;
                    if (zc > st.ExteriorHeight + 0.01)
                    {
                        // 外装前: 壁は躯体の色、窓は開口 (暗い色)
                        uint c = t.Kind == SurfaceKind.Window ? 0xFF4A4E55 : sc;
                        mesh.Tris.Add(t with { Color = c });
                    }
                    else mesh.Tris.Add(t);
                    break;
            }
        }
        foreach (var e in m.Mesh.Edges)
        {
            double z = Math.Max(e.A.Z, e.B.Z);
            if (z <= Math.Max(st.FrameHeight, st.FrameComplete ? m.MaxHeight : 0) + 0.01 && (e.Kind != EdgeKind.Window || z <= st.ExteriorHeight + 0.01))
                mesh.Edges.Add(e);
        }
        if (st.ScaffoldHeight > 0) AddScaffold(mesh, m.WorldRings[0], st.ScaffoldHeight);
        return mesh;
    }

    /// <summary>外周から 1m 離れた位置に、1.8m 間隔の枠組足場を線で描く。</summary>
    static void AddScaffold(Mesh mesh, List<Vec2> ring, double height)
    {
        const double off = 1.0, pitch = 1.8;
        var o = new List<Vec2>();
        int n = ring.Count;
        for (int i = 0; i < n; i++)
        {
            var p0 = ring[(i + n - 1) % n]; var p1 = ring[i]; var p2 = ring[(i + 1) % n];
            var n1 = new Vec2((p1 - p0).Normalized().Y, -(p1 - p0).Normalized().X);
            var n2 = new Vec2((p2 - p1).Normalized().Y, -(p2 - p1).Normalized().X);
            var bis = (n1 + n2).Normalized();
            o.Add(p1 + bis * (off / Math.Max(0.3, bis.Dot(n1))));
        }
        for (int i = 0; i < n; i++)
        {
            var a = o[i]; var b = o[(i + 1) % n];
            double len = (b - a).Length;
            int cols = Math.Max(1, (int)Math.Round(len / pitch));
            for (int k = 0; k <= cols; k++)
            {
                var c = a + (b - a) * ((double)k / cols);
                mesh.AddEdge(c.At(0), c.At(height), EdgeKind.Window);
            }
            for (double z = pitch; z <= height + 1e-6; z += pitch) mesh.AddEdge(a.At(z), b.At(z), EdgeKind.Window);
            mesh.AddEdge(a.At(height), b.At(height), EdgeKind.Window);
        }
    }
}
