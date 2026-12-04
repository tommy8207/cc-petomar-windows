using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CCPetomar;

// Úzka lišta CC na pravom okraji obrazovky (stále navrchu). Klik = vysunúť pás CC.
public class Lista : Form
{
    public Action Klik, KlikPlne;
    Color bodka = Color.FromArgb(154, 170, 180);
    int zmeskane;
    readonly Icon ikona;
    readonly ToolTip tip = new();
    Image logo;
    public Image Logo { set { logo = value; Vykresli(); } }

    public Lista()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(17, 27, 34);
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Size = new Size(LogicalToDeviceUnits(30), LogicalToDeviceUnits(250)); // v15: užšia lišta (predtým 46 × 290)
        try { ikona = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { }
        tip.SetToolTip(this, "CC Petomar – klik = otvoriť na polovicu, ⛶ = celé okno");
        MouseClick += (s, e) => { if (e.Button != MouseButtons.Left) return; if (VPlne(e.Y)) KlikPlne?.Invoke(); else Klik?.Invoke(); };
    }

    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x80 | 0x08000000 | 0x80000; return p; } // TOOLWINDOW | NOACTIVATE | LAYERED (v16: vyhladené okraje)
    }
    protected override bool ShowWithoutActivation => true;

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Vykresli(); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Vykresli(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) Vykresli(); }

    // v16: lišta sa kreslí do 32-bit obrázka s priehľadnosťou (vyhladené zaoblené okraje) a zobrazí cez UpdateLayeredWindow
    [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; public PT(int a, int b) { x = a; y = b; } }
    [StructLayout(LayoutKind.Sequential)] struct SZ { public int cx, cy; public SZ(int a, int b) { cx = a; cy = b; } }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte op, flags, alpha, fmt; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, IntPtr pDst, ref SZ sz, IntPtr src, ref PT pSrc, int key, ref BLEND b, int fl);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

    void Vykresli()
    {
        if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
        try
        {
            using var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                float r = LogicalToDeviceUnits(10);
                using (var gp = new GraphicsPath())
                {
                    gp.AddArc(0, 0, r * 2, r * 2, 180, 90);
                    gp.AddLine(r, 0, Width, 0);
                    gp.AddLine(Width, 0, Width, Height);
                    gp.AddLine(Width, Height, r, Height);
                    gp.AddArc(0, Height - r * 2, r * 2, r * 2, 90, 90);
                    gp.CloseFigure();
                    using var bb = new SolidBrush(BackColor);
                    g.FillPath(bb, gp);
                }
                Kresli(g);
            }
            IntPtr scr = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(scr), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hb);
            try
            {
                var sz = new SZ(Width, Height); var src = new PT(0, 0);
                var bl = new BLEND { op = 0, flags = 0, alpha = 255, fmt = 1 };
                UpdateLayeredWindow(Handle, scr, IntPtr.Zero, ref sz, mem, ref src, 0, ref bl, 2);
            }
            finally { SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(IntPtr.Zero, scr); }
        }
        catch (Exception e) { Program.Log("lista " + e.Message); }
    }

    // v17: pole ⛶ (celé okno) nad šípkou ‹ v spodnej časti lišty
    Rectangle PlneRect() { int s = LogicalToDeviceUnits(18); return new Rectangle((Width - s) / 2 + LogicalToDeviceUnits(1), Height - LogicalToDeviceUnits(62), s, s); }
    bool VPlne(int y) { var r = PlneRect(); return y >= r.Top - LogicalToDeviceUnits(6) && y <= r.Bottom + LogicalToDeviceUnits(5); }

    public void Nastav(string stav, int ms)
    {
        var c = stav == "voľný" ? Color.FromArgb(74, 222, 128)
              : stav == "zvoní" || stav == "v hovore" ? Color.FromArgb(242, 176, 76)
              : stav == "nedostupný" ? Color.FromArgb(248, 113, 113)
              : Color.FromArgb(154, 170, 180);
        if (c == bodka && ms == zmeskane) return;
        bodka = c; zmeskane = ms;
        tip.SetToolTip(this, "CC Petomar · " + (stav == "" ? "" : stav) + (ms > 0 ? " · zmeškané: " + ms : "") + " – klik = polovica, ⛶ = celé okno");
        Vykresli();
    }

    public void Umiestni(Rectangle wa, bool mimo)
    {
        Top = wa.Top + (wa.Height - Height) / 2;
        Left = mimo ? wa.Right : wa.Right - Width;
    }

    void Kresli(Graphics g)
    {
        int u = LogicalToDeviceUnits(1), w = Width;
        using (var p = new Pen(Color.FromArgb(43, 191, 193), 2 * u)) g.DrawLine(p, u, LogicalToDeviceUnits(10), u, Height - LogicalToDeviceUnits(10));
        int y = LogicalToDeviceUnits(8), ic = LogicalToDeviceUnits(22);
        if (ikona != null) g.DrawIcon(ikona, new Rectangle((w - ic) / 2, y, ic, ic));
        y += ic + LogicalToDeviceUnits(10);
        int d = LogicalToDeviceUnits(12);
        using (var b = new SolidBrush(bodka)) g.FillEllipse(b, (w - d) / 2, y, d, d);
        y += d + LogicalToDeviceUnits(10);
        if (zmeskane > 0)
        {
            int bw = LogicalToDeviceUnits(24), bh = LogicalToDeviceUnits(18);
            var rc = new Rectangle((w - bw) / 2, y, bw, bh);
            using (var b = new SolidBrush(Color.FromArgb(248, 113, 113))) g.FillEllipse(b, rc);
            using var f = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) g.DrawString(zmeskane > 99 ? "99" : zmeskane.ToString(), f, Brushes.White, rc, sf);
        }
        // malé logo Petomar – otočené zdola nahor
        int lh = LogicalToDeviceUnits(84), lt = LogicalToDeviceUnits(96);
        if (logo != null)
        {
            float dlz = lh, hr = Math.Min(w - 8 * u, dlz * logo.Height / logo.Width);
            dlz = Math.Min(dlz, hr * logo.Width / logo.Height);
            var st = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TranslateTransform(w / 2f, lt + lh / 2f);
            g.RotateTransform(-90);
            g.DrawImage(logo, -dlz / 2, -hr / 2, dlz, hr);
            g.Restore(st);
        }
        // ⛶ celé okno – štyri rohy
        {
            var pr = PlneRect(); int k = LogicalToDeviceUnits(6);
            using var pp = new Pen(Color.FromArgb(200, 214, 222), 1.8f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(pp, new[] { new Point(pr.Left, pr.Top + k), new Point(pr.Left, pr.Top), new Point(pr.Left + k, pr.Top) });
            g.DrawLines(pp, new[] { new Point(pr.Right - k, pr.Top), new Point(pr.Right, pr.Top), new Point(pr.Right, pr.Top + k) });
            g.DrawLines(pp, new[] { new Point(pr.Left, pr.Bottom - k), new Point(pr.Left, pr.Bottom), new Point(pr.Left + k, pr.Bottom) });
            g.DrawLines(pp, new[] { new Point(pr.Right - k, pr.Bottom), new Point(pr.Right, pr.Bottom), new Point(pr.Right, pr.Bottom - k) });
        }
        using var f2 = new Font("Segoe UI", 12f, FontStyle.Bold);
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) using (var sb = new SolidBrush(Color.FromArgb(43, 191, 193))) g.DrawString("‹", f2, sb, new RectangleF(0, Height - LogicalToDeviceUnits(32), w, LogicalToDeviceUnits(26)), sf);
    }
}
