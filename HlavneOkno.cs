using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CCPetomar;

// Tri režimy okna:
//  Plne  – bežné okno CC
//  Pas   – pás CC na pravej polovici zvoleného monitora, nad všetkými oknami (pri hovore sa vysunie sám)
//  Lista – CC zbalené do lišty na pravom okraji zvoleného monitora (✕, minimalizovať alebo tlačidlo Lišta)
// Pás sa zasunie len na klik (Lišta / ✕ / –), nie samo.
public class HlavneOkno : Form
{
    enum Rezim { Plne, Pas, Lista }

    readonly WebView2 wv = new() { Dock = DockStyle.Fill };
    readonly NotifyIcon tray = new();
    readonly Lista lista = new();
    readonly SpravaPanel sprPanel = new();   // v19: správa vysunutá z lišty
    readonly System.Windows.Forms.Timer tmrSpat = new() { Interval = 10000 };
    readonly System.Windows.Forms.Timer tmrTop = new() { Interval = 4000 };
    readonly System.Windows.Forms.Timer tmrAkt = new() { Interval = 60 * 1000 }; // nová verzia programu – kontrola každú minútu
    ToolStripMenuItem miAuto, miMob;
    bool koniec, chybaStranka;
    int pokusy;
    readonly bool startLista;
    Rezim rezim = Rezim.Plne;
    Rectangle plne;
    bool plneMax;

    public bool Hovor { get; private set; }

    public HlavneOkno(bool startVListe)
    {
        startLista = startVListe;
        Text = Program.NAZOV;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { }
        MinimumSize = new Size(380, 400);
        var n = Program.Nast;
        Size = new Size(Math.Max(600, n.W), Math.Max(400, n.H));
        if (n.X >= 0 && n.Y >= 0 && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(n.X, n.Y, 200, 100))))
        { StartPosition = FormStartPosition.Manual; Location = new Point(n.X, n.Y); }
        else StartPosition = FormStartPosition.CenterScreen;
        plneMax = n.Max;
        if (n.Max) WindowState = FormWindowState.Maximized;
        if (startLista) Opacity = 0;
        BackColor = Color.FromArgb(10, 17, 22);
        Controls.Add(wv);

        lista.Klik = () => DoPasu(false);
        lista.Presun = () => { if (sprPanel.Visible) sprPanel.Umiestni(lista.Bounds, WA); };
        sprPanel.Otvor = () => DoPasu(false);

        // ikona pri hodinách
        tray.Icon = Icon ?? SystemIcons.Application;
        tray.Text = Program.NAZOV;
        tray.Visible = true;
        var m = new ContextMenuStrip();
        m.Items.Add("Otvoriť CC", null, (s, e) => DoPasu(false)).Font = new Font(m.Font, FontStyle.Bold);
        m.Items.Add("Otvoriť celé okno", null, (s, e) => DoPlna());
        miMob = new ToolStripMenuItem("Mobilný náhľad (šírka telefónu)") { Checked = n.Mobil };
        miMob.Click += (s, e) => PrepniMobil();
        m.Items.Add(miMob);
        m.Items.Add("Obnoviť stránku", null, (s, e) => Nacitaj());
        m.Items.Add(new ToolStripSeparator());
        miAuto = new ToolStripMenuItem("Spúšťať so systémom Windows") { Checked = n.Autostart, CheckOnClick = true };
        miAuto.CheckedChanged += (s, e) => { Program.Nast.Autostart = miAuto.Checked; Program.Nast.Uloz(); Program.Autostart(miAuto.Checked); };
        m.Items.Add(miAuto);
        var miMon = new ToolStripMenuItem("Lišta na monitore");
        miMon.DropDownItems.Add("…");
        miMon.DropDownOpening += (s, e) =>
        {
            miMon.DropDownItems.Clear();
            var cs = CielScreen();
            int i = 0;
            foreach (var sc in Screen.AllScreens.OrderBy(x => x.Bounds.X).ThenBy(x => x.Bounds.Y))
            {
                i++;
                var dn = sc.DeviceName;
                var it = new ToolStripMenuItem("Monitor " + i + (sc.Primary ? " (hlavný)" : "") + " – " + sc.Bounds.Width + "×" + sc.Bounds.Height) { Checked = dn == cs.DeviceName };
                it.Click += (s2, e2) => { Program.Nast.Monitor = dn; Program.Nast.Uloz(); Premiestni(); };
                miMon.DropDownItems.Add(it);
            }
        };
        m.Items.Add(miMon);
        m.Items.Add("Hľadať novú verziu", null, async (s, e) => await Program.Aktualizacia(this, true));
        m.Items.Add("Adresa servera…", null, (s, e) => ZmenServer());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("O programe (v" + Program.VERZIA + ")", null, (s, e) => Hlasenie("CC Petomar pre Windows, verzia v" + Program.VERZIA + "\nServer: " + Program.Nast.Server + "\nZáznam: " + Path.Combine(Program.Data, "zaznam.txt"), false));
        m.Items.Add("Ukončiť program", null, (s, e) =>
        {
            if (Otazka("Naozaj ukončiť CC Petomar?\n\nKým je program vypnutý, okno pri hovore nevyskočí a nezaznejú správy od kolegov.")) Ukonci();
        });
        tray.ContextMenuStrip = m;
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) DoPasu(false); };
        tray.BalloonTipClicked += (s, e) => DoPasu(false);

        tmrSpat.Tick += (s, e) => { tmrSpat.Stop(); Nacitaj(); };
        tmrTop.Tick += (s, e) => { tmrTop.Stop(); if (rezim == Rezim.Plne) TopMost = false; };
        tmrAkt.Tick += async (s, e) => await Program.Aktualizacia(this, false);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) => { try { BeginInvoke(new Action(Premiestni)); } catch { } };
        Load += async (s, e) => await Start();
        Shown += (s, e) =>
        {
            if (!startLista) return;
            ZapamatajPlne();
            Hide(); Opacity = 1;
            rezim = Rezim.Lista;
            UkazListu(false);
        };
    }

    // ---------- režimy okna ----------
    static Screen[] Monitory() => Screen.AllScreens.OrderBy(x => x.Bounds.X).ThenBy(x => x.Bounds.Y).ToArray();
    static Screen CielScreen() => Screen.AllScreens.FirstOrDefault(x => x.DeviceName == Program.Nast.Monitor) ?? Screen.PrimaryScreen;
    static Rectangle WA => CielScreen().WorkingArea;
    // pás = pol monitora; mobilný náhľad = šírka telefónu
    int PasW => Program.Nast.Mobil ? LogicalToDeviceUnits(412) : Math.Max(380, WA.Width / 2);
    Rectangle PasRect { get { var wa = WA; return new Rectangle(wa.Right - PasW, wa.Top, PasW, wa.Height); } }

    Animacia anim;
    Bitmap posledna;
    string monLog = "";          // posledná snímka okna – na plynulé vyrolovanie z lišty
    bool animuje;             // počas efektu sa ďalší prechod len zapamätá
    Action dalsi;

    void Premiestni()
    {
        var wa = WA;
        if (rezim == Rezim.Lista && lista.Visible) { lista.Umiestni(wa, false); if (sprPanel.Visible) sprPanel.Umiestni(lista.Bounds, wa); }
        if (rezim == Rezim.Pas && !animuje) { if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal; Bounds = PasRect; }
        PosliMonitory();
    }

    // v16: celé okno na zvolený monitor (aj maximalizované)
    void PlneNaMonitor()
    {
        var wa = WA; bool max = WindowState == FormWindowState.Maximized;
        if (Screen.FromHandle(Handle).DeviceName == CielScreen().DeviceName) return;
        WindowState = FormWindowState.Normal;
        var b = Bounds; int w = Math.Min(b.Width, wa.Width), h = Math.Min(b.Height, wa.Height);
        Bounds = new Rectangle(wa.X + Math.Max(0, (wa.Width - w) / 2), wa.Y + Math.Max(0, (wa.Height - h) / 2), w, h);
        if (max) WindowState = FormWindowState.Maximized;
        plne = Bounds;
    }

    // v16: okno v páse maximalizované inak než tlačidlom (pretiahnutie k hornému okraju, Win+↑) → prepnúť na celé okno,
    // aby ďalší klik na lištu / výber monitora vrátil pás (predtým ostalo maximalizované a monitory nefungovali)
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (rezim == Rezim.Pas && !animuje && WindowState == FormWindowState.Maximized)
        {
            rezim = Rezim.Plne; plneMax = true; TopMost = false;
            PosliMonitory();
            Program.Log("pas maximalizovany -> cele okno");
        }
    }

    void PrepniMobil()
    {
        Program.Nast.Mobil = !Program.Nast.Mobil; Program.Nast.Uloz();
        miMob.Checked = Program.Nast.Mobil;
        if (rezim == Rezim.Pas && !animuje) { if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal; Bounds = PasRect; }
        else if (rezim != Rezim.Pas) DoPasu(false);
        PosliMonitory();
    }

    void ZvolMonitor(int i)
    {
        var M = Monitory();
        if (i < 1 || i > M.Length) return;
        Program.Nast.Monitor = M[i - 1].DeviceName; Program.Nast.Uloz();
        if (rezim == Rezim.Plne && !animuje) PlneNaMonitor();
        Premiestni();
    }

    void PosliMonitory()
    {
        try
        {
            var M = Monitory(); var c = CielScreen();
            int akt = Array.FindIndex(M, x => x.DeviceName == c.DeviceName) + 1;
            var opis = string.Join("; ", M.Select(x => x.DeviceName + " " + x.Bounds.Width + "x" + x.Bounds.Height + (x.Primary ? " hlavny" : "")));
            if (opis != monLog) { monLog = opis; Program.Log("monitory (" + M.Length + "): " + opis); }
            wv.CoreWebView2?.ExecuteScriptAsync("window.__ccMon={n:" + M.Length + ",akt:" + akt + ",mob:" + (Program.Nast.Mobil ? "true" : "false") + ",plne:" + (rezim == Rezim.Plne ? "true" : "false") + "}");
        }
        catch { }
    }

    void ZapamatajPlne()
    {
        if (rezim != Rezim.Plne) return;
        plneMax = WindowState == FormWindowState.Maximized;
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        if (b.Width > 100) plne = b;
    }

    Rectangle PlneRect()
    {
        if (plneMax) return Screen.FromRectangle(plne.Width > 100 ? plne : WA).WorkingArea;
        if (plne.Width > 100) return plne;
        var wa = WA; return new Rectangle(wa.X + 40, wa.Y + 40, Math.Min(1280, wa.Width - 80), Math.Min(860, wa.Height - 80));
    }

    // posun malého okna (lišta) – plynulo, v rytme obrazovky
    void Posun(Form f, int z, int k, int ms, Action hotovo)
    {
        anim?.Zastav();
        f.Left = z;
        anim = Animacia.Spusti(this, ms, p => { double q = 1 - Math.Pow(1 - p, 3); f.Left = (int)Math.Round(z + (k - z) * q); }, hotovo);
    }

    void UkazListu(bool animuj)
    {
        var wa = WA;
        lista.Umiestni(wa, animuj);
        lista.Show();
        lista.TopMost = true;
        if (animuj) Posun(lista, wa.Right, wa.Right - lista.Width, 260, null);
    }

    Rectangle ListaRect(Rectangle wa)
    {
        lista.Umiestni(wa, false);
        return lista.Bounds;
    }

    // snímka okna (PArgb – najrýchlejšie kreslenie)
    Bitmap Snimka(Rectangle r)
    {
        var b = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        g.CopyFromScreen(r.Location, Point.Empty, r.Size);
        return b;
    }

    void Hotovo()
    {
        animuje = false;
        PosliMonitory();
        var d = dalsi; dalsi = null; d?.Invoke();
    }

    // ✕ / – / šípka → okno sa „vcucne“ do lišty
    void DoListy()
    {
        if (animuje) { dalsi = DoListy; return; }
        if (rezim == Rezim.Lista) return;
        anim?.Zastav();
        ZapamatajPlne();
        UlozPolohu();
        var cs = CielScreen(); var wa = cs.WorkingArea; var lr = ListaRect(wa);
        rezim = Rezim.Lista;
        Action poZbaleni = () =>
        {
            UkazListu(true);
            if (!Program.Nast.TipLista)
            {
                Program.Nast.TipLista = true; Program.Nast.Uloz();
                Balon("CC Petomar je vpravo na okraji obrazovky", "Klik na lištu CC = otvoriť. Pri hovore sa CC vysunie samo. Úplne ukončiť: pravý klik na ikonu CC pri hodinách → Ukončiť program.", ToolTipIcon.Info);
            }
            Hotovo();
        };
        var ms = Screen.FromHandle(Handle);
        bool efekt = Visible && WindowState != FormWindowState.Minimized && (ms.DeviceName == cs.DeviceName || cs.Bounds.X >= ms.Bounds.Right - 1);
        if (efekt)
        {
            try
            {
                var r = Rectangle.Intersect(Bounds, ms.Bounds);
                var bmp = Snimka(r);
                posledna?.Dispose(); posledna = (Bitmap)bmp.Clone();
                animuje = true;
                var g = new Genie(bmp, r, lr, wa.Right, false, poZbaleni);
                g.Show(); g.Update();
                Hide(); TopMost = false;
                return;
            }
            catch (Exception e) { Program.Log("genie " + e.Message); animuje = false; }
        }
        Hide(); TopMost = false;
        poZbaleni();
    }

    // z lišty → okno vyrolované z lišty (pás alebo celé okno)
    void ZListy(Rectangle ciel, bool navrch, Action koniec)
    {
        var wa = WA; var lr = lista.Visible ? lista.Bounds : ListaRect(wa);
        anim?.Zastav();
        lista.Hide();
        WindowState = FormWindowState.Normal;
        Bounds = ciel;                     // okno sa pripraví skryté v cieľovej veľkosti
        TopMost = navrch;
        Action ukaz = () =>
        {
            Show();
            // v17: okno skryté ako maximalizované sa pri Show() vracalo maximalizované → po zobrazení vynútiť cieľový rozmer
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            if (Bounds != ciel) Bounds = ciel;
            Win.DoPopredia(Handle); Activate();
            koniec?.Invoke();
            Hotovo();
        };
        if (posledna != null)
        {
            try
            {
                animuje = true;
                new Genie((Bitmap)posledna.Clone(), ciel, lr, wa.Right, true, ukaz).Show();
                return;
            }
            catch (Exception e) { Program.Log("genie spat " + e.Message); animuje = false; }
        }
        ukaz();
    }

    void UkazSpravu(string kto, string text)
    {
        try
        {
            sprPanel.Pridaj(kto, text);
            var wa = WA; var lr = lista.Visible ? lista.Bounds : ListaRect(wa);
            bool bol = sprPanel.Visible;
            sprPanel.Umiestni(lr, wa);
            if (!bol)
            {
                int ciel = sprPanel.Left;
                sprPanel.Left = wa.Right;
                sprPanel.Show();
                sprPanel.TopMost = true;
                Posun(sprPanel, wa.Right, ciel, 260, null);
            }
            else sprPanel.TopMost = true;
        }
        catch (Exception e) { Program.Log("sprava panel " + e.Message); }
    }

    void DoPasu(bool auto)
    {
        if (sprPanel.Visible) sprPanel.Zavri();
        if (auto) NaVrch();
        if (animuje) { dalsi = () => DoPasu(auto); return; }
        if (rezim == Rezim.Pas)
        {
            if (!animuje && (WindowState != FormWindowState.Normal || Bounds != PasRect)) { WindowState = FormWindowState.Normal; Bounds = PasRect; }
            if (!Visible) Show();
            TopMost = true; Win.DoPopredia(Handle); Activate();
            return;
        }
        if (rezim == Rezim.Plne)
        {
            // celé okno → pás (bez efektu)
            ZapamatajPlne();
            WindowState = FormWindowState.Normal;
            Bounds = PasRect; TopMost = true; rezim = Rezim.Pas;
            PosliMonitory();
            if (!Visible) Show();
            Win.DoPopredia(Handle); Activate();
            return;
        }
        rezim = Rezim.Pas;
        ZListy(PasRect, true, () => { if (auto) NaVrch(); });
    }

    void DoPlna()
    {
        if (sprPanel.Visible) sprPanel.Zavri();
        if (animuje) { dalsi = DoPlna; return; }
        if (rezim == Rezim.Lista)
        {
            rezim = Rezim.Plne;
            var c = PlneRect();
            ZListy(c, false, () => { if (plneMax) WindowState = FormWindowState.Maximized; });
            return;
        }
        if (rezim == Rezim.Pas)
        {
            TopMost = false;
            WindowState = FormWindowState.Normal;
            Bounds = PlneRect();
            if (plneMax) WindowState = FormWindowState.Maximized;
            rezim = Rezim.Plne;
            PosliMonitory();
        }
        if (!Visible) Show();
        Win.DoPopredia(Handle); Activate();
    }

    // obraz CC úplne hore (hlavička + karta hovoru)
    void NaVrch()
    {
        try { wv.CoreWebView2?.ExecuteScriptAsync("try{window.scrollTo(0,0)}catch(e){}"); } catch { }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0112) // WM_SYSCOMMAND
        {
            int c = (int)m.WParam & 0xFFF0;
            if (c == 0xF020) { DoListy(); return; }                       // minimalizovať → lišta
            if (c == 0xF030 && rezim == Rezim.Pas) { DoPlna(); return; }  // maximalizovať v páse → celé okno
        }
        base.WndProc(ref m);
    }

    // ---------- WebView2 ----------
    async Task Start()
    {
        try
        {
            var opt = new CoreWebView2EnvironmentOptions(
                "--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows");
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Program.Data, "WebView2"), opt);
            await wv.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (Otazka("V počítači chýba súčasť Microsoft Edge WebView2, ktorú CC potrebuje.\n\nOtvoriť stránku Microsoftu na jej stiahnutie? (Evergreen Bootstrapper → nainštalovať → znova spustiť CC Petomar)"))
                Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true });
            Ukonci(); return;
        }
        catch (Exception ex) { Program.Log("webview " + ex); Hlasenie("CC sa nepodarilo spustiť: " + ex.Message, true); Ukonci(); return; }

        var cw = wv.CoreWebView2;
        cw.Settings.UserAgent = cw.Settings.UserAgent + " CCPetomarApp/" + Program.VERZIA + " CCPetomarWin";
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.IsPasswordAutosaveEnabled = true;
        cw.Settings.IsGeneralAutofillEnabled = true;
        await cw.AddScriptToExecuteOnDocumentCreatedAsync(Skript.JS);
        cw.WebMessageReceived += Sprava;
        cw.NewWindowRequested += (s, e) => { e.Handled = true; try { Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true }); } catch { } };
        cw.NavigationCompleted += (s, e) =>
        {
            if (chybaStranka) return;
            if (e.IsSuccess) { pokusy = 0; PosliMonitory(); return; }
            // zrušené načítanie (stránka sa sama prepla / obnovila) nie je chyba
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled || e.WebErrorStatus == CoreWebView2WebErrorStatus.ValidAuthenticationCredentialsRequired) return;
            pokusy++;
            Program.Log("nacitanie zlyhalo " + e.WebErrorStatus + " (pokus " + pokusy + ")");
            if (pokusy <= 3) { tmrSpat.Interval = 2000; tmrSpat.Stop(); tmrSpat.Start(); return; }
            chybaStranka = true;
            cw.NavigateToString(Skript.Chyba(Program.Nast.Server));
            tmrSpat.Interval = 10000; tmrSpat.Stop(); tmrSpat.Start();
        };
        cw.ProcessFailed += (s, e) => { Program.Log("webview padol " + e.ProcessFailedKind); tmrSpat.Start(); };
        Nacitaj();
        _ = NacitajLogo();
        tmrAkt.Start();
        _ = Task.Delay(30000).ContinueWith(_ => BeginInvoke(new Action(async () => await Program.Aktualizacia(this, false))));
    }

    async Task NacitajLogo()
    {
        try
        {
            using var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var b = await h.GetByteArrayAsync(Program.Nast.Server.TrimEnd('/') + "/logo-dark.png");
            using var ms = new MemoryStream(b);
            using var im = Image.FromStream(ms);
            lista.Logo = new Bitmap(im);
        }
        catch (Exception e) { Program.Log("logo " + e.Message); }
    }

    void Nacitaj()
    {
        if (wv.CoreWebView2 == null) return;
        chybaStranka = false;
        try { wv.CoreWebView2.Navigate(Program.Nast.Server.TrimEnd('/') + "/cc"); } catch (Exception e) { Program.Log("navigate " + e.Message); tmrSpat.Start(); }
    }

    // správy zo stránky CC (vložený skript)
    void Sprava(object s, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var d = JsonDocument.Parse(e.WebMessageAsJson);
            var r = d.RootElement;
            string typ = r.TryGetProperty("typ", out var t) ? t.GetString() : "";
            string Str(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
            bool Bool(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
            switch (typ)
            {
                case "hovor":
                    Program.Log("hovor " + Str("f") + " " + Str("kto"));
                    Ukaz(true);
                    Balon(Str("f") == "int" ? "Volá kolega" : "Prichádza hovor", Str("kto"), ToolTipIcon.Info);
                    break;
                case "sprava":
                    Program.Log("sprava od " + Str("od"));
                    // v19: bez bubliny Windows; pri zasunutej CC sa správa vysunie z lišty (pri rozbalenej ju ukáže CC)
                    if (rezim == Rezim.Lista || !Visible) UkazSpravu(Str("od"), Str("text"));
                    break;
                case "lista":
                    DoListy();
                    break;
                case "obnov":
                    Nacitaj();
                    break;
                case "msip":
                    MicroSip(Str("cmd"));
                    break;
                case "mobil":
                    PrepniMobil();
                    break;
                case "plne": // v18: tlačidlo celé okno / polovica na pravom okraji CC (v19: celé okno = vždy maximalizované)
                    if (rezim == Rezim.Plne) DoPasu(false); else { plneMax = true; DoPlna(); }
                    break;
                case "monitor":
                    if (r.TryGetProperty("i", out var mi) && mi.ValueKind == JsonValueKind.Number) ZvolMonitor(mi.GetInt32());
                    break;
                case "stav":
                    Hovor = Bool("hovor");
                    MsZvonenie(Bool("zv"));
                    int ms = r.TryGetProperty("ms", out var mv) && mv.ValueKind == JsonValueKind.Number ? mv.GetInt32() : 0;
                    lista.Nastav(Str("st"), ms);
                    var ja = Str("meno");
                    var txt = Program.NAZOV + (ja != "" ? " · " + ja + " " + Str("ja") : "");
                    tray.Text = txt.Length > 63 ? txt[..63] : txt;
                    Text = txt;
                    break;
            }
        }
        catch (Exception ex) { Program.Log("sprava " + ex.Message); }
    }

    // v14: kým v CC zvoní hovor, okná MicroSIP, ktoré pri zvonení vyskočili, sa skryjú (hovor sa prijíma v CC).
    // Okná, ktoré boli viditeľné už pred zvonením, ostanú; ak MicroSIP vytiahol minimalizované hlavné okno, znova sa minimalizuje.
    readonly System.Windows.Forms.Timer tmrMs = new() { Interval = 200 };
    HashSet<IntPtr> msPred = new(), msMin = new();
    bool msZvoni; DateTime msDo;
    void MsZvonenie(bool zv)
    {
        if (zv && !msZvoni)
        {
            msPred = Win.MsOkna(out msMin);
            if (!tmrMs.Enabled) { tmrMs.Tick -= MsTick; tmrMs.Tick += MsTick; tmrMs.Start(); }
            Program.Log("msip skryvam okna pocas zvonenia");
        }
        if (!zv && msZvoni) msDo = DateTime.Now.AddSeconds(3);
        msZvoni = zv;
    }
    void MsTick(object s, EventArgs e)
    {
        try { Win.SkryMs(msPred, msMin); } catch { }
        if (!msZvoni && DateTime.Now > msDo) tmrMs.Stop();
    }

    // v13: ovládanie MicroSIP z CC – microsip.exe /answer | /hangupincoming | /hangupall
    static string msipCesta = "";
    void MicroSip(string cmd)
    {
        if (cmd != "answer" && cmd != "hangupincoming" && cmd != "hangupall") return;
        try
        {
            string exe = msipCesta;
            if (exe == "" || !File.Exists(exe))
            {
                exe = "";
                foreach (var p in Process.GetProcessesByName("microsip"))
                {
                    try { var f = p.MainModule?.FileName; if (!string.IsNullOrEmpty(f) && File.Exists(f)) { exe = f; break; } } catch { }
                }
                if (exe == "")
                {
                    var kand = new[] {
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicroSIP", "microsip.exe"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MicroSIP", "microsip.exe"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MicroSIP", "microsip.exe"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MicroSIP", "microsip.exe") };
                    foreach (var k in kand) if (File.Exists(k)) { exe = k; break; }
                }
                msipCesta = exe;
            }
            if (exe == "")
            {
                Program.Log("msip: microsip.exe nenajdeny");
                Balon("MicroSIP sa nenašiel", "Zdvihnite hovor priamo v MicroSIP.", ToolTipIcon.Warning);
                return;
            }
            Program.Log("msip /" + cmd + " " + exe);
            Process.Start(new ProcessStartInfo(exe, "/" + cmd) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
        }
        catch (Exception ex) { Program.Log("msip " + ex.Message); Balon("MicroSIP", "Nepodarilo sa: " + ex.Message, ToolTipIcon.Warning); }
    }

    void Balon(string nadpis, string text, ToolTipIcon ic)
    {
        try { tray.ShowBalloonTip(8000, nadpis, string.IsNullOrWhiteSpace(text) ? " " : text, ic); } catch { }
    }

    // popredie = hovor: z lišty sa vysunie pás nad všetky okná; celé okno sa dá navrch
    public void Ukaz(bool popredie)
    {
        if (!popredie) { DoPasu(false); return; }
        NaVrch();
        if (rezim == Rezim.Plne)
        {
            if (!Visible) Show();
            TopMost = true;
            tmrTop.Stop(); tmrTop.Start();
            Win.DoPopredia(Handle); Activate();
        }
        else DoPasu(true);
        Blikaj();
    }

    void Blikaj() { try { Win.Blikaj(Handle); } catch { } }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!koniec && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            DoListy();
            return;
        }
        UlozPolohu();
        tray.Visible = false;
        base.OnFormClosing(e);
    }

    void UlozPolohu()
    {
        var n = Program.Nast;
        ZapamatajPlne();
        n.Max = plneMax;
        if (plne.Width > 100) { n.X = plne.X; n.Y = plne.Y; n.W = plne.Width; n.H = plne.Height; }
        n.Uloz();
    }

    public void Ukonci()
    {
        koniec = true;
        try { tray.Visible = false; lista.Close(); sprPanel.Close(); } catch { }
        Close();
        Application.Exit();
    }

    public void Hlasenie(string t, bool chyba)
    {
        using var o = new Form { TopMost = true, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1, 1), Opacity = 0 };
        o.Show();
        MessageBox.Show(o, t, Program.NAZOV, MessageBoxButtons.OK, chyba ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    public bool Otazka(string t)
    {
        using var o = new Form { TopMost = true, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1, 1), Opacity = 0 };
        o.Show();
        return MessageBox.Show(o, t, Program.NAZOV, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    }

    void ZmenServer()
    {
        using var f = new Form { Text = "Adresa servera CC", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(440, 130), MaximizeBox = false, MinimizeBox = false, TopMost = true };
        var l = new Label { Text = "Adresa cc-servera (vo firme: http://192.168.250.181:3000)", Left = 12, Top = 12, Width = 416 };
        var tb = new TextBox { Text = Program.Nast.Server, Left = 12, Top = 38, Width = 416 };
        var ok = new Button { Text = "Uložiť", Left = 252, Top = 84, Width = 84, DialogResult = DialogResult.OK };
        var zr = new Button { Text = "Zrušiť", Left = 344, Top = 84, Width = 84, DialogResult = DialogResult.Cancel };
        f.Controls.AddRange(new Control[] { l, tb, ok, zr }); f.AcceptButton = ok; f.CancelButton = zr;
        if (f.ShowDialog() != DialogResult.OK) return;
        var v = tb.Text.Trim().TrimEnd('/');
        if (!v.StartsWith("http://") && !v.StartsWith("https://")) v = "http://" + v;
        Program.Nast.Server = v; Program.Nast.Uloz(); Nacitaj();
    }
}

static class Win
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO f);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    public static void Snimok() { try { DwmFlush(); } catch { } }

    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

    public static IntPtr Popredie() => GetForegroundWindow();

    // v14: okná procesu microsip.exe
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] static extern uint ProcId(IntPtr h, out uint pid);
    static List<IntPtr> MsVsetky()
    {
        var pids = new HashSet<uint>();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("microsip")) { pids.Add((uint)p.Id); p.Dispose(); }
        var L = new List<IntPtr>();
        if (pids.Count == 0) return L;
        EnumWindows((h, l) => { ProcId(h, out var pid); if (pids.Contains(pid)) L.Add(h); return true; }, IntPtr.Zero);
        return L;
    }
    public static HashSet<IntPtr> MsOkna(out HashSet<IntPtr> min)
    {
        var vid = new HashSet<IntPtr>(); min = new HashSet<IntPtr>();
        foreach (var h in MsVsetky()) { if (!IsWindowVisible(h)) continue; if (IsIconic(h)) min.Add(h); else vid.Add(h); }
        return vid;
    }
    public static void SkryMs(HashSet<IntPtr> pred, HashSet<IntPtr> min)
    {
        foreach (var h in MsVsetky())
        {
            if (!IsWindowVisible(h) || pred.Contains(h)) continue;
            if (min.Contains(h)) { if (!IsIconic(h)) ShowWindow(h, 6); } // SW_MINIMIZE
            else ShowWindow(h, 0); // SW_HIDE
        }
    }

    public static void DoPopredia(IntPtr h)
    {
        try
        {
            var fg = GetForegroundWindow();
            uint a = GetWindowThreadProcessId(fg, IntPtr.Zero), b = GetCurrentThreadId();
            bool spoj = a != 0 && a != b && AttachThreadInput(a, b, true);
            ShowWindow(h, 5); // SW_SHOW
            BringWindowToTop(h);
            SetForegroundWindow(h);
            if (spoj) AttachThreadInput(a, b, false);
        }
        catch { }
    }

    public static void Blikaj(IntPtr h)
    {
        var f = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = h, dwFlags = 3 | 12, uCount = 0, dwTimeout = 0 };
        FlashWindowEx(ref f);
    }
}
