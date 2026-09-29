using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using BuildingSim.Core.Geometry;
using BuildingSim.Core.Rendering;

namespace BuildingSim.App.Controls;

/// <summary>
/// ソフトウェアレンダラーで描いた 3D 画像を表示し、マウスで視点を動かせるコントロール。
///   左ドラッグ = 回転、右ドラッグ = 平行移動、ホイール = 拡大縮小、ダブルクリック = 全体表示。
/// 低スペックPC向けに、ドラッグ中は半分の解像度・影の精度を落として描き、離したら高品質で描き直す。
/// </summary>
public sealed class ViewportControl : Control
{
    Bitmap? frame;
    bool dirty = true, interacting;
    Point last;
    MouseButtons dragButton;
    readonly System.Windows.Forms.Timer settle = new() { Interval = 180 };

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Camera Camera { get; set; } = new();

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Mesh? Scene { get; private set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public RenderOptions Options { get; set; } = new();

    /// <summary>画像の上に重ねて描く (凡例・方位など)。</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Action<Graphics, Rectangle>? Overlay { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double LastRenderMs { get; private set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string EmptyMessage { get; set; } = "";

    public event EventHandler? Rendered;

    public ViewportControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(0xE8, 0xEE, 0xF2);
        settle.Tick += (_, _) => { settle.Stop(); interacting = false; Redraw(); };
    }

    public void SetScene(Mesh? mesh, bool reframe)
    {
        Scene = mesh;
        if (reframe && mesh != null && mesh.Tris.Count > 0) FrameAll();
        Redraw();
    }

    public void FrameAll()
    {
        if (Scene == null) return;
        var (min, max) = BuildingBounds();
        Camera.Frame(min, max);
    }

    public void SetView(string preset)
    {
        if (Scene == null) return;
        var (min, max) = BuildingBounds();
        bool ortho = Camera.Orthographic;
        Camera = Camera.Preset(preset, min, max);
        Camera.Orthographic = ortho;
        Redraw();
    }

    /// <summary>地面や遠くの周辺建物を除いた範囲 (全体表示の基準)。</summary>
    (Vec3, Vec3) BuildingBounds()
    {
        var tris = Scene!.Tris.Where(t => t.Kind is not (SurfaceKind.Ground or SurfaceKind.Neighbor)).ToList();
        if (tris.Count == 0) return Scene.Bounds();
        var m = new Mesh();
        m.Tris.AddRange(tris);
        return m.Bounds();
    }

    public void Redraw() { dirty = true; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (Scene == null || ClientSize.Width < 4 || ClientSize.Height < 4)
        {
            g.Clear(BackColor);
            TextRenderer.DrawText(g, EmptyMessage, Font, ClientRectangle, Color.DimGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        if (dirty || frame == null)
        {
            double scale = interacting ? 0.5 : 1.0;
            int w = Math.Max(8, (int)(ClientSize.Width * scale)), h = Math.Max(8, (int)(ClientSize.Height * scale));
            var opt = CloneOptions(Options);
            if (interacting) { opt.Supersample = 1; opt.ShadowResolution = Math.Min(opt.ShadowResolution, 1024); }
            var fb = SoftwareRenderer.Render(Scene, Camera, w, h, opt);
            LastRenderMs = fb.ElapsedMs;
            frame?.Dispose();
            frame = ToBitmap(fb);
            dirty = false;
            Rendered?.Invoke(this, EventArgs.Empty);
        }
        g.InterpolationMode = interacting ? System.Drawing.Drawing2D.InterpolationMode.Bilinear : System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.DrawImage(frame, ClientRectangle);
        Overlay?.Invoke(g, ClientRectangle);
    }

    /// <summary>画面と同じ視点で、指定サイズ・高品質の画像を作る (PNG 保存用)。</summary>
    public Bitmap RenderImage(int width, int height, int supersample = 2)
    {
        var opt = CloneOptions(Options);
        opt.Supersample = supersample;
        var bmp = ToBitmap(SoftwareRenderer.Render(Scene ?? new Mesh(), Camera, width, height, opt));
        if (Overlay != null)
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                Overlay(g, new Rectangle(0, 0, width, height));
            }
        return bmp;
    }

    static RenderOptions CloneOptions(RenderOptions o) => new()
    {
        Mode = o.Mode, Shadows = o.Shadows, SunDirection = o.SunDirection, ColorOverride = o.ColorOverride,
        FlatColors = o.FlatColors, Supersample = o.Supersample, ShadowResolution = o.ShadowResolution, Background = o.Background,
    };

    public static Bitmap ToBitmap(FrameBuffer fb)
    {
        var bmp = new Bitmap(fb.Width, fb.Height, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, fb.Width, fb.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < fb.Height; y++)
                Marshal.Copy(fb.Pixels, y * fb.Width, data.Scan0 + y * data.Stride, fb.Width);
        }
        finally { bmp.UnlockBits(data); }
        return bmp;
    }

    // ---------------------------------------------------------------- マウス操作
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        last = e.Location;
        dragButton = e.Button;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragButton == MouseButtons.None || Scene == null) return;
        int dx = e.X - last.X, dy = e.Y - last.Y;
        if (dx == 0 && dy == 0) return;
        last = e.Location;
        if (dragButton == MouseButtons.Left)
        {
            Camera.Yaw = (Camera.Yaw - dx * 0.45 + 360) % 360;
            Camera.Pitch = Math.Clamp(Camera.Pitch + dy * 0.35, -5, 89.9);
        }
        else
        {
            var (r, u, _) = Camera.Basis();
            double k = Camera.Distance * 0.0016;
            Camera.Target = Camera.Target - r * (dx * k) + u * (dy * k);
        }
        BeginInteraction();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        dragButton = MouseButtons.None;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Scene == null) return;
        Camera.Distance = Math.Clamp(Camera.Distance * Math.Pow(0.88, e.Delta / 120.0), 2, 5000);
        BeginInteraction();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        FrameAll();
        Redraw();
    }

    void BeginInteraction()
    {
        interacting = true;
        settle.Stop();
        settle.Start();
        Redraw();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { frame?.Dispose(); settle.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>GDI+ で描く図面・グラフ用のキャンバス。描画処理は Painter に渡す。</summary>
public sealed class DrawingCanvas : Control
{
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Action<Graphics, Rectangle>? Painter { get; set; }

    public DrawingCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        if (Painter == null) return;
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Painter(e.Graphics, ClientRectangle);
    }

    public Bitmap RenderImage(int width, int height)
    {
        var bmp = new Bitmap(width, height);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Painter?.Invoke(g, new Rectangle(0, 0, width, height));
        return bmp;
    }
}
