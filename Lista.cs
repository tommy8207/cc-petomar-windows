using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CCPetomar;

// Úzka lišta CC na pravom okraji obrazovky (stále navrchu). Klik = vysunúť pás CC.
public class Lista : Form
{
    public Action Klik;
    public Action Presun;   // v20: lišta sa dá ťahať hore/dole po okraji monitora
    bool dole, tahaj; int y0, top0; Rectangle waPosl;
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
        tip.SetToolTip(this, "CC Petomar – klik = otvoriť · ťahaním hore/dole presuniete");
        // v20: klik = otvoriť; ťahanie (> 5 px) = presun hore/dole po okraji, poloha sa zapamätá
        MouseDown += (s, e) => { if (e.Button != MouseButtons.Left) return; dole = true; tahaj = false; y0 = Cursor.Position.Y; top0 = Top; };
        MouseMove += (s, e) =>
        {
            if (!dole) return;
            int dy = Cursor.Position.Y - y0;
            if (!tahaj && Math.Abs(dy) < LogicalToDeviceUnits(5)) return;
            tahaj = true; Cursor = Cursors.SizeNS;
            var wa = waPosl.IsEmpty ? Screen.FromControl(this).WorkingArea : waPosl;
            Top = Math.Max(wa.Top, Math.Min(wa.Bottom - Height, top0 + dy));
            Presun?.Invoke();
        };
        MouseUp += (s, e) =>
        {
            if (e.Button != MouseButtons.Left || !dole) return;
            dole = false; Cursor = Cursors.Hand;
            if (tahaj)
            {
                tahaj = false;
                var wa = waPosl.IsEmpty ? Screen.FromControl(this).WorkingArea : waPosl;
                double vol = wa.Height - Height;
                Program.Nast.ListaY = vol > 0 ? Math.Round((Top - wa.Top) / vol, 4) : 0.5;
                Program.Nast.Uloz();
            }
            else Klik?.Invoke();
        };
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

    public void Nastav(string stav, int ms)
    {
        var c = stav == "voľný" ? Color.FromArgb(74, 222, 128)
              : stav == "zvoní" || stav == "v hovore" ? Color.FromArgb(242, 176, 76)
              : stav == "nedostupný" ? Color.FromArgb(248, 113, 113)
              : Color.FromArgb(154, 170, 180);
        if (c == bodka && ms == zmeskane) return;
        bodka = c; zmeskane = ms;
        tip.SetToolTip(this, "CC Petomar · " + (stav == "" ? "" : stav) + (ms > 0 ? " · zmeškané hovory: " + ms : "") + " – klik = otvoriť · ťahaním hore/dole presuniete");
        Vykresli();
    }

    public void Umiestni(Rectangle wa, bool mimo)
    {
        waPosl = wa;
        double f = Program.Nast.ListaY; if (f < 0 || f > 1) f = 0.5;   // v20: zapamätaná poloha (0 = hore, 1 = dole)
        Top = wa.Top + (int)Math.Round((wa.Height - Height) * f);
        Left = mimo ? wa.Right : wa.Right - Width;
    }

    // v20: zmeškaný hovor = sýto červený kruh s bielym slúchadlom a šípkou ↙ (ako v telefóne) + biely štítok s počtom
    static string ikonyFont;
    static string IkonyFont()
    {
        if (ikonyFont != null) return ikonyFont;
        using var fc = new System.Drawing.Text.InstalledFontCollection();
        foreach (var n in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }) if (fc.Families.Any(f => f.Name == n)) return ikonyFont = n;
        return ikonyFont = "";
    }
    void KresliZmeskane(Graphics g, int w, int y, int u)
    {
        int d = LogicalToDeviceUnits(24);
        var kr = new Rectangle((w - d) / 2, y, d, d);
        using (var b = new SolidBrush(Color.FromArgb(220, 20, 40))) g.FillEllipse(b, kr);
        using (var p = new Pen(Color.FromArgb(255, 255, 255), 1.2f * u)) g.DrawEllipse(p, kr);
        // slúchadlo
        string fnt = IkonyFont();
        var rs = new RectangleF(kr.Left - u, kr.Top + 3 * u, kr.Width, kr.Height);
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            if (fnt != "") { using var fi = new Font(fnt, 8.5f); g.DrawString("\uE717", fi, Brushes.White, rs, sf); }
            else { using var fi = new Font("Segoe UI Symbol", 9f, FontStyle.Bold); g.DrawString("\u2706", fi, Brushes.White, rs, sf); }
        }
        // šípka ↙ vpravo hore (zmeškaný)
        float ax0 = kr.Right - 7 * u, ay0 = kr.Top + 4 * u, ax1 = kr.Right - 12f * u, ay1 = kr.Top + 9f * u;
        using (var p = new Pen(Color.White, 1.6f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawLine(p, ax0, ay0, ax1, ay1);
            g.DrawLines(p, new[] { new PointF(ax1, ay1 - 3.5f * u), new PointF(ax1, ay1), new PointF(ax1 + 3.5f * u, ay1) });
        }
        // počet – biely štítok s červeným číslom pod kruhom
        string t = zmeskane > 99 ? "99+" : zmeskane.ToString();
        int bh = LogicalToDeviceUnits(14), bw = Math.Min(w - 2 * u, LogicalToDeviceUnits(t.Length > 1 ? 24 : 18));
        var rc = new Rectangle((w - bw) / 2, kr.Bottom - 3 * u, bw, bh);
        using (var gp = new GraphicsPath())
        {
            int r = bh; gp.AddArc(rc.Left, rc.Top, r, r, 90, 180); gp.AddArc(rc.Right - r, rc.Top, r, r, 270, 180); gp.CloseFigure();
            g.FillPath(Brushes.White, gp);
            using var p = new Pen(Color.FromArgb(220, 20, 40), 1.2f * u); g.DrawPath(p, gp);
        }
        using var fc2 = new Font("Segoe UI", 7f, FontStyle.Bold);
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        using (var b = new SolidBrush(Color.FromArgb(220, 20, 40))) g.DrawString(t, fc2, b, new RectangleF(rc.Left, rc.Top + 0.5f * u, rc.Width, rc.Height), sf);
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
        if (zmeskane > 0) KresliZmeskane(g, w, y, u);
        // malé logo Petomar – otočené zdola nahor
        int lh = LogicalToDeviceUnits(100), lt = LogicalToDeviceUnits(100);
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
        using var f2 = new Font("Segoe UI", 12f, FontStyle.Bold);
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) using (var sb = new SolidBrush(Color.FromArgb(43, 191, 193))) g.DrawString("‹", f2, sb, new RectangleF(0, Height - LogicalToDeviceUnits(32), w, LogicalToDeviceUnits(26)), sf);
    }
}
