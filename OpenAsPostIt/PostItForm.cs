using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using static OpenAsPostIt.NativeMethods;

namespace OpenAsPostIt;

/// <summary>
/// Fenêtre "post-it" : image sans bordure, toujours au-dessus par défaut,
/// transparence par pixel (PNG alpha) + opacité globale réglable, mode traversant.
///
/// Le zoom est illimité : on mémorise la position/taille "logiques" de l'image à l'écran
/// (qui peuvent être gigantesques) et la fenêtre ne couvre que la partie visible.
/// </summary>
internal sealed class PostItForm : Form
{
    private const int MinSide = 32;                 // taille minimale (plus petit côté)
    private const double MaxSide = 100_000_000;     // simple garde-fou numérique

    private readonly string _path;
    private readonly Bitmap _source;                // image d'origine (ARGB 32 bits)

    // Rectangle logique de l'image à l'écran (en pixels physiques, valeurs entières)
    private double _lx, _ly, _lw, _lh;

    // Partie effectivement affichée (= taille de la fenêtre)
    private Rectangle _visible;

    // Cache : partie visible déjà rendue
    private Bitmap? _cache;
    private IntPtr _hBitmap = IntPtr.Zero;
    private double _cLw, _cLh, _cOffX, _cOffY;

    private int _opacityPercent = 100;

    // Hook souris : capte la molette quand le curseur est au-dessus du post-it,
    // sans dépendre du routage de Windows (fiable même après un redimensionnement)
    private IntPtr _mouseHook = IntPtr.Zero;
    private LowLevelMouseProc? _mouseHookProc;

    // Déplacement à la souris
    private bool _dragging;
    private Point _dragStartCursor;
    private double _dragStartX, _dragStartY;

    // Menu contextuel
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _topItem;
    private readonly ToolStripMenuItem _clickThroughItem;
    private readonly Label _opacityLabel;
    private readonly TrackBar _opacitySlider;
    private readonly Label _zoomLabel;
    private readonly TrackBar _zoomSlider;
    private bool _settingZoomSlider;     // vrai quand c'est le code qui déplace le curseur
    private bool _zoomSliderDriving;     // vrai quand c'est l'utilisateur qui déplace le curseur

    // Le curseur de zoom est logarithmique : de la taille minimale (32 px) jusqu'à 10 000 %.
    // (La molette, elle, n'a aucune limite.)
    private const int ZoomSliderSteps = 1000;
    private const double ZoomSliderMaxScale = 100.0;

    // Tray icon (visible uniquement en mode traversant)
    private NotifyIcon? _tray;
    private Icon? _trayIcon;
    private IntPtr _trayHIcon = IntPtr.Zero;

    public PostItForm(string path)
    {
        _path = path;

        // Chargement sans verrouiller le fichier, conversion en ARGB 32 bits
        using (var fs = File.OpenRead(path))
        using (var img = Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false))
        {
            _source = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(_source);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height));
        }

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        Text = $"Post-it – {Path.GetFileName(path)}";
        Icon = AppIcon.Load();

        // Taille initiale : taille réelle, limitée à 80 % de la zone de travail, au moins 32 px
        Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        double fit = Math.Min(1.0, Math.Min(wa.Width * 0.8 / _source.Width, wa.Height * 0.8 / _source.Height));
        double w = _source.Width * fit, h = _source.Height * fit;
        double up = Math.Max(1.0, MinSide / Math.Min(w, h));
        _lw = Math.Max(1, Math.Round(w * up));
        _lh = Math.Max(1, Math.Round(h * up));
        _lx = wa.Left + Math.Round((wa.Width - _lw) / 2);
        _ly = wa.Top + Math.Round((wa.Height - _lh) / 2);
        Bounds = new Rectangle((int)_lx, (int)_ly, (int)_lw, (int)_lh);

        // ---- Menu contextuel ----
        _topItem = new ToolStripMenuItem("Toujours au-dessus") { CheckOnClick = true, Checked = true };
        _topItem.CheckedChanged += (_, _) => TopMost = _topItem.Checked;

        _opacityLabel = new Label
        {
            AutoSize = false, Width = 170, Height = 20,
            TextAlign = ContentAlignment.MiddleLeft, Text = "Opacité : 100 %"
        };
        _opacitySlider = new TrackBar
        {
            AutoSize = false, Width = 170, Height = 28,
            BackColor = Control.DefaultBackColor,
            Minimum = 10, Maximum = 100, Value = 100,
            TickStyle = TickStyle.None, SmallChange = 5, LargeChange = 10
        };
        _opacitySlider.ValueChanged += (_, _) => SetOpacity(_opacitySlider.Value);

        _zoomLabel = new Label
        {
            AutoSize = false, Width = 170, Height = 20,
            TextAlign = ContentAlignment.MiddleLeft, Text = "Zoom : 100 %"
        };
        _zoomSlider = new TrackBar
        {
            AutoSize = false, Width = 170, Height = 28,
            BackColor = Control.DefaultBackColor,
            Minimum = 0, Maximum = ZoomSliderSteps, Value = 0,
            TickStyle = TickStyle.None, SmallChange = 10, LargeChange = 50
        };
        _zoomSlider.ValueChanged += (_, _) => OnZoomSliderChanged();

        var resetSize = new ToolStripMenuItem("Taille d'origine");
        resetSize.Click += (_, _) => ZoomWidth(_source.Width);

        _clickThroughItem = new ToolStripMenuItem("Mode traversant (souris)");
        _clickThroughItem.Click += (_, _) => SetClickThrough(true);

        var closeItem = new ToolStripMenuItem("Fermer");
        closeItem.Click += (_, _) => Close();

        _menu.Items.Add(_topItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(resetSize);
        _menu.Items.Add(new ToolStripControlHost(_zoomLabel) { Margin = new Padding(8, 2, 8, 0) });
        _menu.Items.Add(new ToolStripControlHost(_zoomSlider) { Margin = new Padding(4, 0, 4, 2) });
        _menu.Items.Add(new ToolStripControlHost(_opacityLabel) { Margin = new Padding(8, 2, 8, 0) });
        _menu.Items.Add(new ToolStripControlHost(_opacitySlider) { Margin = new Padding(4, 0, 4, 2) });
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_clickThroughItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(closeItem);
        ContextMenuStrip = _menu;

        UpdateZoomUi();
    }

    // ------------------------------------------------------------------
    //  Fenêtre en couches (layered) : alpha par pixel + opacité globale
    // ------------------------------------------------------------------
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED;
            return cp;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Relayout();
        InstallMouseHook();
    }

    /// <summary>
    /// Calcule la partie visible du rectangle logique, la rend si nécessaire,
    /// puis positionne la fenêtre.
    /// </summary>
    private void Relayout()
    {
        if (!IsHandleCreated) return;

        Rectangle screen = SystemInformation.VirtualScreen;
        double x0 = Math.Max(_lx, screen.Left), y0 = Math.Max(_ly, screen.Top);
        double x1 = Math.Min(_lx + _lw, screen.Right), y1 = Math.Min(_ly + _lh, screen.Bottom);
        if (x1 <= x0 || y1 <= y0) return;   // ne devrait pas arriver (voir ClampPosition)

        var vis = new Rectangle((int)x0, (int)y0, (int)(x1 - x0), (int)(y1 - y0));
        double offX = vis.X - _lx, offY = vis.Y - _ly;

        bool reuse = _cache != null
            && _cLw == _lw && _cLh == _lh && _cOffX == offX && _cOffY == offY
            && _cache.Width == vis.Width && _cache.Height == vis.Height;

        if (!reuse && !Render(vis, offX, offY)) return;

        _visible = vis;
        Present(vis.Location);
    }

    /// <summary>Dessine la partie visible de l'image à l'échelle courante.</summary>
    private bool Render(Rectangle vis, double offX, double offY)
    {
        double scaleX = _lw / _source.Width, scaleY = _lh / _source.Height;
        bool pixelated = Math.Min(scaleX, scaleY) >= 3;   // fort zoom : pixels nets

        Bitmap? bmp = null;
        IntPtr handle;
        try
        {
            bmp = new Bitmap(vis.Width, vis.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var attrs = new ImageAttributes())
            {
                attrs.SetWrapMode(WrapMode.TileFlipXY);   // évite les franges sur les bords
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = pixelated ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = pixelated ? PixelOffsetMode.Half : PixelOffsetMode.HighQuality;
                g.DrawImage(_source,
                    new Rectangle(0, 0, vis.Width, vis.Height),
                    (float)(offX / scaleX), (float)(offY / scaleY),
                    (float)(vis.Width / scaleX), (float)(vis.Height / scaleY),
                    GraphicsUnit.Pixel, attrs);
            }
            handle = bmp.GetHbitmap(Color.FromArgb(0));
        }
        catch (Exception ex) when (ex is OutOfMemoryException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            bmp?.Dispose();
            return false;
        }

        _cache?.Dispose();
        if (_hBitmap != IntPtr.Zero) DeleteObject(_hBitmap);
        _cache = bmp;
        _hBitmap = handle;
        _cLw = _lw; _cLh = _lh; _cOffX = offX; _cOffY = offY;
        return true;
    }

    /// <summary>Envoie le bitmap en cache à DWM avec l'opacité courante.</summary>
    private void Present(Point location)
    {
        if (_cache == null || _hBitmap == IntPtr.Zero) return;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr old = SelectObject(memDc, _hBitmap);
        try
        {
            var size = new SIZE { cx = _cache.Width, cy = _cache.Height };
            var dst = new POINT { X = location.X, Y = location.Y };
            var src = new POINT();
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Round(_opacityPercent * 255 / 100.0),
                AlphaFormat = AC_SRC_ALPHA
            };
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void SetOpacity(int percent)
    {
        percent = Math.Clamp(percent, 10, 100);
        _opacityPercent = percent;
        _opacityLabel.Text = $"Opacité : {percent} %";
        if (_opacitySlider.Value != percent) _opacitySlider.Value = percent;
        Present(_visible.Location);
    }

    // ------------------------------------------------------------------
    //  Zoom (illimité, minimum 32 px) et position
    // ------------------------------------------------------------------

    /// <summary>
    /// Donne à l'image la largeur demandée en conservant le ratio.
    /// Le point d'ancrage (écran) reste fixe : la souris pour la molette, sinon le centre visible.
    /// </summary>
    private void ZoomWidth(double requestedWidth, Point? anchorScreen = null)
    {
        double ratio = (double)_source.Width / _source.Height;
        double w = Math.Round(requestedWidth), h = Math.Round(w / ratio);

        // Taille minimale : 32 px sur le plus petit côté
        if (h < MinSide) { h = MinSide; w = Math.Round(h * ratio); }
        if (w < MinSide) { w = MinSide; h = Math.Round(w / ratio); }

        // Seul garde-fou : éviter des valeurs numériquement absurdes
        if (w > MaxSide || h > MaxSide)
        {
            double k = MaxSide / Math.Max(w, h);
            w = Math.Round(w * k); h = Math.Round(h * k);
        }

        Point anchor = anchorScreen ?? new Point(_visible.Left + _visible.Width / 2, _visible.Top + _visible.Height / 2);
        double fx = _lw > 0 ? Math.Clamp((anchor.X - _lx) / _lw, 0, 1) : 0.5;
        double fy = _lh > 0 ? Math.Clamp((anchor.Y - _ly) / _lh, 0, 1) : 0.5;

        _lw = w; _lh = h;
        _lx = Math.Round(anchor.X - fx * w);
        _ly = Math.Round(anchor.Y - fy * h);
        ClampPosition();
        Relayout();
        UpdateZoomUi();
    }

    // ------------------------------------------------------------------
    //  Curseur de zoom (échelle logarithmique)
    // ------------------------------------------------------------------
    private double MinScale => MinSide / (double)Math.Min(_source.Width, _source.Height);
    private double SliderMaxScale => Math.Max(ZoomSliderMaxScale, MinScale * 2);

    private void OnZoomSliderChanged()
    {
        if (_settingZoomSlider) return;

        double lnMin = Math.Log(MinScale), lnMax = Math.Log(SliderMaxScale);
        double scale = Math.Exp(lnMin + _zoomSlider.Value / (double)ZoomSliderSteps * (lnMax - lnMin));

        _zoomSliderDriving = true;
        try { ZoomWidth(_source.Width * scale); }   // ancrage : centre de la partie visible
        finally { _zoomSliderDriving = false; }
    }

    /// <summary>Met à jour le libellé et la position du curseur selon le zoom courant.</summary>
    private void UpdateZoomUi()
    {
        double scale = _lw / _source.Width;
        double percent = scale * 100;
        _zoomLabel.Text = $"Zoom : {percent.ToString(percent >= 10 ? "0" : "0.0")} %";

        if (_zoomSliderDriving) return;   // ne pas faire "sauter" le curseur pendant qu'on le tire

        double lnMin = Math.Log(MinScale), lnMax = Math.Log(SliderMaxScale);
        double t = (Math.Log(Math.Max(scale, 1e-9)) - lnMin) / (lnMax - lnMin);
        int value = (int)Math.Clamp(Math.Round(t * ZoomSliderSteps), 0, ZoomSliderSteps);

        _settingZoomSlider = true;
        try { if (_zoomSlider.Value != value) _zoomSlider.Value = value; }
        finally { _settingZoomSlider = false; }
    }

    /// <summary>Garde toujours au moins 32 px de l'image visibles à l'écran.</summary>
    private void ClampPosition()
    {
        Rectangle s = SystemInformation.VirtualScreen;
        _lx = Math.Clamp(_lx, s.Left - _lw + MinSide, s.Right - MinSide);
        _ly = Math.Clamp(_ly, s.Top - _lh + MinSide, s.Bottom - MinSide);
    }

    // ------------------------------------------------------------------
    //  Interactions souris / clavier
    // ------------------------------------------------------------------
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _dragging = true;
            _dragStartCursor = Cursor.Position;
            _dragStartX = _lx;
            _dragStartY = _ly;
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;

        Point p = Cursor.Position;
        _lx = _dragStartX + (p.X - _dragStartCursor.X);
        _ly = _dragStartY + (p.Y - _dragStartCursor.Y);
        ClampPosition();
        Relayout();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            _dragging = false;
            Capture = false;
        }
    }

    // Repli si le hook n'a pas pu être installé
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_mouseHook == IntPtr.Zero)
            HandleWheel(e.Delta, Cursor.Position, (ModifierKeys & Keys.Control) == Keys.Control);
    }

    private void HandleWheel(int delta, Point cursor, bool ctrl)
    {
        if (IsDisposed) return;

        if (ctrl)
        {
            // Ctrl + molette : opacité
            SetOpacity(_opacityPercent + Math.Sign(delta) * 5);
        }
        else
        {
            // Molette : zoom / dézoom centré sur la souris
            ZoomWidth(_lw * Math.Pow(1.1, delta / 120.0), cursor);
        }
    }

    // ------------------------------------------------------------------
    //  Hook souris (molette uniquement)
    // ------------------------------------------------------------------
    private void InstallMouseHook()
    {
        if (_mouseHook != IntPtr.Zero) return;
        _mouseHookProc = MouseHookCallback;
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseHookProc, GetModuleHandle(null), 0);
    }

    private void UninstallMouseHook()
    {
        if (_mouseHook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEWHEEL && IsHandleCreated)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            var pt = new Point(info.pt.X, info.pt.Y);

            // Le curseur doit être sur notre fenêtre, et celle-ci doit être la fenêtre visible
            // à cet endroit (pas masquée par une autre ; ignorée en mode traversant).
            if (_visible.Contains(pt) && GetAncestor(WindowFromPoint(info.pt), GA_ROOT) == Handle)
            {
                int delta = (short)((info.mouseData >> 16) & 0xFFFF);
                bool ctrl = (Control.ModifierKeys & Keys.Control) == Keys.Control;

                // On rend la main tout de suite au système : le dessin se fait ensuite
                BeginInvoke(new Action(() => HandleWheel(delta, pt, ctrl)));
                return (IntPtr)1;   // molette consommée
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Close();
    }

    protected override void WndProc(ref Message m)
    {
        // On gère nous-mêmes la taille : on ignore le redimensionnement automatique DPI
        if (m.Msg == WM_DPICHANGED) return;
        base.WndProc(ref m);
    }

    // ------------------------------------------------------------------
    //  Mode traversant + tray icon
    // ------------------------------------------------------------------
    private void SetClickThrough(bool enable)
    {
        _clickThroughItem.Checked = enable;

        int ex = GetWindowLong(Handle, GWL_EXSTYLE);
        ex = enable ? (ex | WS_EX_TRANSPARENT) : (ex & ~WS_EX_TRANSPARENT);
        SetWindowLong(Handle, GWL_EXSTYLE, ex);

        if (enable) ShowTray(); else HideTray();
    }

    private void ShowTray()
    {
        if (_tray != null) { _tray.Visible = true; return; }

        // Icône = miniature de l'image, pour distinguer plusieurs post-it
        using (var thumb = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                double s = Math.Min(32.0 / _source.Width, 32.0 / _source.Height);
                int w = Math.Max(1, (int)(_source.Width * s)), h = Math.Max(1, (int)(_source.Height * s));
                g.DrawImage(_source, (32 - w) / 2, (32 - h) / 2, w, h);
            }
            _trayHIcon = thumb.GetHicon();
            _trayIcon = Icon.FromHandle(_trayHIcon);
        }

        var disable = new ToolStripMenuItem("Désactiver le mode traversant");
        disable.Font = new Font(disable.Font, FontStyle.Bold);
        disable.Click += (_, _) => SetClickThrough(false);

        var close = new ToolStripMenuItem("Fermer ce post-it");
        close.Click += (_, _) => Close();

        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add(disable);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(close);

        string name = Path.GetFileName(_path);
        string tip = $"Post-it : {name}";
        _tray = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = tip.Length > 63 ? tip[..63] : tip,
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => SetClickThrough(false);
        _tray.ShowBalloonTip(3000, "Post-it en mode traversant",
            "Double-clic (ou clic droit) sur cette icône pour le désactiver.", ToolTipIcon.Info);
    }

    private void HideTray()
    {
        if (_tray != null) _tray.Visible = false;
    }

    // ------------------------------------------------------------------
    //  Nettoyage
    // ------------------------------------------------------------------
    protected override void Dispose(bool disposing)
    {
        UninstallMouseHook();
        if (disposing)
        {
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            _trayIcon?.Dispose();
            _cache?.Dispose();
            _source.Dispose();
            _menu.Dispose();
        }
        if (_trayHIcon != IntPtr.Zero) { DestroyIcon(_trayHIcon); _trayHIcon = IntPtr.Zero; }
        if (_hBitmap != IntPtr.Zero) { DeleteObject(_hBitmap); _hBitmap = IntPtr.Zero; }
        base.Dispose(disposing);
    }
}
