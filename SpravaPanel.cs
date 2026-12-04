namespace CCPetomar;

// v19: správa od kolegu pri zasunutej CC – panel sa vysunie z bočnej lišty a ostane, kým ho operátor nezavrie (✕)
// alebo neotvorí CC. Viac správ = najnovšia hore + „ďalšie: N“.
public class SpravaPanel : Form
{
    public Action Otvor;
    readonly List<(string od, string text, DateTime t)> spravy = new();
    readonly Label hlava = new(), od = new(), txt = new(), dalsie = new();
    readonly Button btOtvor = new(), btX = new();
    static readonly Color Pozadie = Color.FromArgb(27, 21, 48), Ram = Color.FromArgb(167, 139, 250),
        Text1 = Color.FromArgb(237, 242, 245), Text2 = Color.FromArgb(196, 181, 253);

    public SpravaPanel()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Pozadie;
        Padding = new Padding(1);
        int u(int x) => LogicalToDeviceUnits(x);
        Width = u(320);

        hlava.Text = "✉  SPRÁVA OD KOLEGU"; hlava.ForeColor = Text2; hlava.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        hlava.AutoSize = false; hlava.SetBounds(u(14), u(10), u(240), u(18));
        od.ForeColor = Text1; od.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold); od.AutoSize = false; od.AutoEllipsis = true;
        txt.ForeColor = Text1; txt.Font = new Font("Segoe UI", 10.5f); txt.AutoSize = false;
        dalsie.ForeColor = Text2; dalsie.Font = new Font("Segoe UI", 8.5f); dalsie.AutoSize = false;

        btX.Text = "✕"; btX.FlatStyle = FlatStyle.Flat; btX.FlatAppearance.BorderSize = 0; btX.ForeColor = Text2; btX.BackColor = Pozadie;
        btX.Font = new Font("Segoe UI", 10f, FontStyle.Bold); btX.Cursor = Cursors.Hand; btX.SetBounds(Width - u(40), u(6), u(32), u(28));
        btX.Click += (s, e) => Zavri();
        new ToolTip().SetToolTip(btX, "Schovať správu");

        btOtvor.Text = "Otvoriť CC"; btOtvor.FlatStyle = FlatStyle.Flat; btOtvor.FlatAppearance.BorderSize = 0;
        btOtvor.BackColor = Ram; btOtvor.ForeColor = Color.FromArgb(27, 21, 48); btOtvor.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        btOtvor.Cursor = Cursors.Hand;
        btOtvor.Click += (s, e) => { Zavri(); Otvor?.Invoke(); };

        Controls.AddRange(new Control[] { hlava, od, txt, dalsie, btX, btOtvor });
    }

    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x80 | 0x08000000; return p; } // TOOLWINDOW | NOACTIVATE
    }
    protected override bool ShowWithoutActivation => true;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(Ram, LogicalToDeviceUnits(2));
        e.Graphics.DrawRectangle(p, 1, 1, Width - 2, Height - 2);
    }

    public bool Ma => spravy.Count > 0;

    public void Pridaj(string kto, string text)
    {
        spravy.Insert(0, (kto, text, DateTime.Now));
        Rozloz();
    }

    void Rozloz()
    {
        if (spravy.Count == 0) return;
        int u(int x) => LogicalToDeviceUnits(x);
        var (kto, text, t) = spravy[0];
        hlava.Text = "✉  SPRÁVA OD KOLEGU  ·  " + t.ToString("HH:mm");
        od.Text = kto; od.SetBounds(u(14), u(30), Width - u(28), u(24));
        int tw = Width - u(28);
        var sz = TextRenderer.MeasureText(text, txt.Font, new Size(tw, int.MaxValue), TextFormatFlags.WordBreak);
        int th = Math.Min(sz.Height + u(4), u(140));
        txt.Text = text; txt.SetBounds(u(14), u(56), tw, th);
        int y = u(56) + th + u(6);
        dalsie.Visible = spravy.Count > 1;
        if (dalsie.Visible) { dalsie.Text = "ďalšie správy: " + (spravy.Count - 1) + " – zobrazia sa v CC"; dalsie.SetBounds(u(14), y, tw, u(18)); y += u(20); }
        btOtvor.SetBounds(Width - u(14) - u(110), y + u(2), u(110), u(32));
        Height = y + u(46);
        Invalidate();
    }

    // panel vedľa lišty (vľavo od nej), zarovnaný k jej hornému okraju
    public void Umiestni(Rectangle lista, Rectangle wa)
    {
        int top = Math.Max(wa.Top + LogicalToDeviceUnits(8), Math.Min(lista.Top, wa.Bottom - Height - LogicalToDeviceUnits(8)));
        Location = new Point(lista.Left - Width - LogicalToDeviceUnits(6), top);
    }

    public void Zavri()
    {
        spravy.Clear();
        Hide();
    }
}
