using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ScyroxTray;

/// <summary>
/// Panel flotante del tray, dibujado a medida segun el diseño de referencia
/// (Assets/Visual ref/tray-svgs-v2 y menu-settings-svg, replicados en GDI+):
///   fila superior: boton "Settings" (izq) y bateria (der);
///   pildora con el par elegido (menor=verde izq, mayor=azul der);
///   fila inferior: boton "Iniciar con Windows" (izq) y "Exit" (der).
/// El boton Settings abre el panel "Settings" (modo edicion): la tarjeta crece hacia arriba.
/// La ventana tiene siempre el tamano de la tarjeta abierta y lo que sobra es transparente, asi
/// que animar no la mueve ni la redimensiona.
/// Se cierra al perder el foco. Sin timers en reposo.
/// </summary>
public sealed class MenuForm : Form
{
    public Func<int, bool>? ApplyHz;         // aplicar al mouse; devuelve true si se confirmo
    public event Action? PairChanged;        // persistir Low/High/Active (edicion)
    public event Action? SettingsRequested;             // el panel se abrio y ya esta dibujado: leer el mouse
    public event Action<SettingRow, int>? OptionSelected; // aplicar una opcion de DPI, LOD o Sleep
    public event Action? StartupToggled;
    public event Action? ExitRequested;

    // Estado que setea TrayApp antes de mostrar.
    public int Low = 500;      // par: lado izquierdo (menor)
    public int High = 4000;    // par: lado derecho (mayor)
    public int Active = 500;   // lado aplicado (preferencia, == Low o == High)
    public int AppliedHz = 500; // lo que el mouse tiene realmente (runtime)
    public bool WiredCapped;   // true: cableado limitado a 1000 Hz -> etiqueta "(wired)"
    public bool Wired;         // enlace cableado: 2000/4000/8000 deshabilitados en el panel
    public bool StartupEnabled;
    public int? BatteryPercent;
    public bool Charging;

    // Filas DPI, LOD y Sleep, segun la ultima lectura del mouse.
    public bool SettingsLoaded { get; private set; } // false: sin lectura valida (sin marcar ni aspecto deshabilitado)
    public int? Dpi, LodTenths, SleepMin;            // null: ninguna opcion marcada
    public bool DpiEnabled, LodEnabled, SleepEnabled; // false: no clickeable
    private int _loadedAt; // momento de la ultima lectura, para ignorar clicks anteriores

    private Theme _t = Theme.Current();
    private float _s = 1f; // factor DPI
    private GlassBackdrop? _backdrop; // null: fondo solido

    private enum Hit { None, Settings, PillLow, PillHigh, Startup, Exit }
    private Hit _hover = Hit.None;
    private int _hoverHz;  // boton del panel bajo el cursor (0 = ninguno)

    private (SettingRow row, int value)? _hoverOption; // opcion de DPI/LOD/Sleep bajo el cursor

    private enum Side { Low, High }
    private Side _editingSide = Side.Low;
    private bool _editMode;

    // Animacion del panel: para ajustarla alcanza con estos valores.
    private const int OpenMs = 280;   // apertura completa, rebote incluido
    private const int BounceMs = 80;  // parte final de OpenMs: vuelta del rebote
    private const int BouncePx = 3;   // cuanto se pasa antes de volver (px @96dpi)
    private const int CloseMs = 180;

    private readonly System.Windows.Forms.Timer _animTimer = new() { Interval = 10 }; // solo corre al animar
    private readonly Stopwatch _animClock = new();
    private float _reveal;     // alto visible del panel, en px reales: 0 = cerrado
    private float _animFrom;   // _reveal al empezar la animacion
    private float _animMs;     // duracion sin contar el rebote

    // Geometria en px reales, fijada al mostrar el menu.
    private int _closedY;      // borde superior de la tarjeta cerrada, relativo a la ventana
    private int _bounce;       // rebote, limitado por el lugar disponible arriba
    private int _shift;        // cuanto baja la tarjeta al abrir si el panel no entra arriba (casi siempre 0)
    private LayeredSurface? _surface;

    // Layout base en px @96dpi (tarjeta cerrada).
    private const int CardW = 248;
    private const int CardH = 163;
    private const int PanelH = 250;

    private static readonly int[] PanelHz = { 125, 250, 500, 1000, 2000, 4000, 8000 };

    private static readonly (SettingRow row, int y, (int value, string label)[] options)[] OptionRows =
    {
        (SettingRow.Dpi, 121, new[] { (400, "400"), (800, "800"), (1600, "1600"), (3200, "3200") }),
        (SettingRow.Lod, 165, new[] { (7, "0.7 mm"), (10, "1 mm"), (20, "2 mm") }), // decimas de mm
        (SettingRow.Sleep, 209, new[] { (1, "1 min"), (5, "5 min"), (10, "10 min"), (30, "30 min") }),
    };

    public MenuForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        // OnPaint publica el cuadro completo con UpdateLayeredWindow: no hay nada que borrar antes.
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
        // Un segundo toque rapido en Settings es otro click, no un doble click.
        SetStyle(ControlStyles.StandardDoubleClick, false);
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        _s = DeviceDpi / 96f;
        ClientSize = new Size(Sc(CardW), Sc(CardH));

        Deactivate += (_, _) => OnDeactivated();
        _animTimer.Tick += (_, _) => Animate();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CS_DROPSHADOW = 0x00020000;
            const int WS_EX_LAYERED = 0x00080000;
            var cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            cp.ExStyle |= WS_EX_LAYERED;
            return cp;
        }
    }

    private int Sc(float v) => (int)Math.Round(v * _s);

    public void ShowAtCursor()
    {
        var pos = Cursor.Position;
        var wa = Screen.FromPoint(pos).WorkingArea;

        _t = Theme.Current();
        BackColor = _t.CardBg;
        _s = DpiAt(pos) / 96f;
        ResetPanel();

        int w = Sc(CardW), h = Sc(CardH), panel = Sc(PanelH);
        int x = pos.X - w;
        int y = pos.Y - h;
        if (x < wa.Left) x = pos.X;
        if (y < wa.Top) y = pos.Y;
        x = Math.Min(Math.Max(x, wa.Left), wa.Right - w);
        y = ClampY(y, h, wa);

        // La ventana ocupa desde ya la zona del panel y del rebote, sin salirse por arriba.
        int room = y - wa.Top - panel;
        _shift = Math.Max(0, -room);
        _bounce = Math.Clamp(room, 0, Sc(BouncePx));
        _closedY = panel + _bounce - _shift;
        Bounds = new Rectangle(x, y - _closedY, w, panel + _bounce + h);

        // Antes de Show(), para no capturar el propio menu.
        ReleaseGraphics();
        _backdrop = GlassBackdrop.Capture(Bounds, _t.CardBg);
        _surface = new LayeredSurface(Width, Height);
        Render();

        Show();
        Activate();
        SetForegroundWindow(Handle);
    }

    /// <summary>DPI del monitor donde se va a abrir: el de la ventana es el del monitor anterior.</summary>
    private int DpiAt(Point p) =>
        GetDpiForMonitor(MonitorFromPoint(p, 2 /* el mas cercano */), 0, out uint dpi, out _) == 0 ? (int)dpi : DeviceDpi;

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true; // el tamano ya se calculo para el monitor de destino
        base.OnDpiChanged(e);
    }

    private static int ClampY(int y, int height, Rectangle workingArea) =>
        Math.Min(Math.Max(y, workingArea.Top), workingArea.Bottom - height);

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        ResetPanel(); // la proxima vez abre cerrado, sin importar como se oculto
        ReleaseGraphics();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _animTimer.Dispose();
            ReleaseGraphics();
        }
        base.Dispose(disposing);
    }

    private void ReleaseGraphics()
    {
        _backdrop?.Dispose();
        _backdrop = null;
        _surface?.Dispose();
        _surface = null;
    }

    private void OnDeactivated()
    {
        // Click fuera del menu: si estaba en edicion, guarda antes de cerrar.
        if (_editMode)
        {
            _editMode = false;
            PairChanged?.Invoke();
        }
        Hide();
    }

    // ---- modo edicion: transiciones ----

    private bool Animating => _animTimer.Enabled;

    /// <summary>Borde superior de la barra de Settings, relativo a la ventana.</summary>
    private int CardY => _closedY + (int)Math.Round(_shift * OpenFraction);

    private float OpenFraction => Math.Min(1f, _reveal / Sc(PanelH));

    private void ToggleEdit()
    {
        if (_editMode) ExitEdit();
        else EnterEdit();
    }

    private void EnterEdit()
    {
        _editMode = true;
        _editingSide = Side.Low; // por defecto queda seleccionado el lado izquierdo
        if (_reveal == 0) SetSettings(null); // si se reabre a medio cerrar, lo que se ve no cambia de golpe
        StartAnimation();
    }

    private void ExitEdit()
    {
        _editMode = false;
        PairChanged?.Invoke(); // se guarda al salir
        StartAnimation();
    }

    /// <summary>Va desde donde este el panel hasta abierto o cerrado, segun _editMode.</summary>
    private void StartAnimation()
    {
        float panel = Sc(PanelH);
        float distance = Math.Abs((_editMode ? panel : 0) - _reveal);
        _animFrom = _reveal;
        _animMs = Math.Min(1f, distance / panel) * (_editMode ? OpenMs - BounceMs : CloseMs);
        _animClock.Restart();
        _animTimer.Start();
        Render();
    }

    private void Animate()
    {
        float ms = (float)_animClock.Elapsed.TotalMilliseconds;
        float target = _editMode ? Sc(PanelH) : 0;
        float peak = _editMode ? target + _bounce : target;

        if (ms < _animMs)
        {
            float left = 1 - ms / _animMs;
            _reveal = peak + (_animFrom - peak) * left * left * left; // desacelera hasta frenar
        }
        else if (_editMode && ms < _animMs + BounceMs)
        {
            float k = (ms - _animMs) / BounceMs;
            _reveal = peak - _bounce * k * k * (3 - 2 * k);
        }
        else
        {
            _animTimer.Stop();
            _reveal = target;
            UpdateHover(PointToClient(Cursor.Position)); // el panel recien ahora responde
            Render();
            if (_editMode) SettingsRequested?.Invoke(); // bloquea la interfaz: por eso va al final
            return;
        }
        Render();
    }

    private void ResetPanel()
    {
        _animTimer.Stop();
        _reveal = 0;
        _editMode = false;
        _editingSide = Side.Low;
        _hover = Hit.None; _hoverHz = 0; _hoverOption = null;
    }

    // ---- hit testing (coords del card, relativas a su origen) ----
    private RectangleF SettingsRect() => new(Sc(11), Sc(11), Sc(96), Sc(36));
    private RectangleF PillRect() => new(Sc(13), Sc(64), Sc(222), Sc(36));
    private RectangleF PillLowRect() { var p = PillRect(); return new(p.X, p.Y, p.Width / 2, p.Height); }
    private RectangleF PillHighRect() { var p = PillRect(); return new(p.X + p.Width / 2, p.Y, p.Width / 2, p.Height); }
    private RectangleF StartupRect() => new(Sc(11), Sc(117), Sc(36), Sc(36));
    private RectangleF ExitRect() => new(Sc(189), Sc(117), Sc(48), Sc(36));

    /// <summary>Rect de un boton del panel (coords del panel, relativas a su origen).</summary>
    private RectangleF ChipRect(int col, int y) => new(Sc(59 + 45 * col), Sc(y), Sc(41), Sc(28));

    /// <summary>Polling Rate ocupa dos lineas de hasta 4 botones.</summary>
    private RectangleF HzChipRect(int index) => ChipRect(index % 4, index < 4 ? 41 : 77);

    private bool WiredDisabled(int hz) => Wired && hz > ScyroxDevice.WiredMaxHz;

    private int PanelHzAt(Point p)
    {
        if (!_editMode || Animating) return 0;
        p.Y -= CardY - Sc(PanelH);
        for (int i = 0; i < PanelHz.Length; i++)
            if (HzChipRect(i).Contains(p) && !WiredDisabled(PanelHz[i])) return PanelHz[i];
        return 0;
    }

    private int? RowValue(SettingRow row) => row switch
    {
        SettingRow.Dpi => Dpi,
        SettingRow.Lod => LodTenths,
        _ => SleepMin,
    };

    private bool RowEnabled(SettingRow row) => SettingsLoaded && row switch
    {
        SettingRow.Dpi => DpiEnabled,
        SettingRow.Lod => LodEnabled,
        _ => SleepEnabled,
    };

    /// <summary>Opcion clickeable de DPI, LOD o Sleep bajo el punto.</summary>
    private (SettingRow row, int value)? OptionAt(Point p)
    {
        if (!_editMode || Animating) return null;
        p.Y -= CardY - Sc(PanelH);
        foreach (var (row, y, options) in OptionRows)
        {
            if (!RowEnabled(row)) continue;
            for (int i = 0; i < options.Length; i++)
                if (ChipRect(i, y).Contains(p)) return (row, options[i].value);
        }
        return null;
    }

    private Hit HitTest(Point pAbs)
    {
        var p = new Point(pAbs.X, pAbs.Y - CardY); // a coords del card
        if (SettingsRect().Contains(p)) return Hit.Settings;
        // Aplicar una frecuencia bloquea la interfaz: la pildora espera a que termine la animacion.
        if (!Animating && PillLowRect().Contains(p)) return Hit.PillLow;
        if (!Animating && PillHighRect().Contains(p)) return Hit.PillHigh;
        if (StartupRect().Contains(p)) return Hit.Startup;
        if (ExitRect().Contains(p)) return Hit.Exit;
        return Hit.None;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateHover(e.Location);
    }

    private void UpdateHover(Point p)
    {
        int hz = PanelHzAt(p);
        var opt = OptionAt(p);
        var h = hz != 0 || opt != null ? Hit.None : HitTest(p);
        bool hand = hz != 0 || opt != null || h != Hit.None;
        Cursor = hand ? Cursors.Hand : Cursors.Default;
        if (h != _hover || hz != _hoverHz || opt != _hoverOption)
        {
            _hover = h; _hoverHz = hz; _hoverOption = opt;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != Hit.None || _hoverHz != 0 || _hoverOption != null)
        {
            _hover = Hit.None; _hoverHz = 0; _hoverOption = null;
            Invalidate();
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);

        if (_editMode)
        {
            int hz = PanelHzAt(e.Location);
            if (hz != 0) { AssignValue(hz); return; }
            if (OptionAt(e.Location) is { } opt)
            {
                // Un click hecho mientras se leia el mouse llega despues de la lectura: no cuenta.
                if (GetMessageTime() - _loadedAt >= 0) OptionSelected?.Invoke(opt.row, opt.value);
                return;
            }
        }

        switch (HitTest(e.Location))
        {
            case Hit.Settings:
                ToggleEdit();
                break;
            case Hit.PillLow:
                if (_editMode) { _editingSide = Side.Low; Invalidate(); }
                else TapApply(Low);
                break;
            case Hit.PillHigh:
                if (_editMode) { _editingSide = Side.High; Invalidate(); }
                else TapApply(High);
                break;
            case Hit.Startup:
                StartupToggled?.Invoke();
                Invalidate();
                break;
            case Hit.Exit:
                ExitRequested?.Invoke();
                break;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            if (_editMode) ExitEdit();
            else Hide();
        }
    }

    /// <summary>Modo normal: tocar un lado aplica esa frecuencia (si se confirma).</summary>
    private void TapApply(int hz)
    {
        if (ApplyHz?.Invoke(hz) == true)
        {
            Active = hz;
            AppliedHz = hz;
        }
        Invalidate();
    }

    /// <summary>Paso 2 de la edicion: asigna una frecuencia al lado en edicion.</summary>
    private void AssignValue(int hz)
    {
        int oldEditingVal = _editingSide == Side.Low ? Low : High;
        int otherVal = _editingSide == Side.Low ? High : Low;

        if (hz == otherVal) return;        // el valor del otro lado esta deshabilitado
        if (hz == oldEditingVal) return;   // ya es el valor actual del lado: no-op

        bool editedWasActive = Active == oldEditingVal;

        // nuevo par ordenado (menor=izq, mayor=der).
        int a = _editingSide == Side.Low ? hz : Low;
        int b = _editingSide == Side.Low ? High : hz;
        int nLow = Math.Min(a, b), nHigh = Math.Max(a, b);

        if (editedWasActive)
        {
            // Se aplica primero; si falla, no se cambia nada (par, Active ni AppliedHz).
            if (ApplyHz?.Invoke(hz) != true) { Invalidate(); return; }
            Low = nLow; High = nHigh;
            Active = hz;        // la nueva frecuencia pasa a ser la activa aunque haya swap
            AppliedHz = hz;
            PairChanged?.Invoke();
        }
        else
        {
            // El lado inactivo: solo cambia el par; el lado activo conserva su valor.
            Low = nLow; High = nHigh;
            Active = otherVal;
            PairChanged?.Invoke();
        }

        Invalidate();
    }

    /// <summary>Muestra los valores leidos del mouse, o ninguno (null) si no hay lectura valida.</summary>
    public void SetSettings(MouseSettings? settings)
    {
        SettingsLoaded = settings != null;
        Dpi = settings?.Dpi;
        LodTenths = settings?.LodTenths;
        SleepMin = settings?.SleepMin;
        _loadedAt = Environment.TickCount;
        Invalidate();
    }

    // ---- painting ----
    protected override void OnPaint(PaintEventArgs e) => Render();

    /// <summary>Dibuja el menu y lo publica de una vez: contorno y contenido cambian juntos.</summary>
    private void Render()
    {
        if (_surface == null) return;

        int cardY = CardY;
        int reveal = (int)Math.Round(_reveal);
        var visible = new Rectangle(0, cardY - reveal, Sc(CardW), reveal + Sc(CardH));

        using (var g = _surface.CreateGraphics())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(_t.CardBg);
            _backdrop?.Draw(g, Location);

            // El contenido no se mueve: el borde superior lo va descubriendo.
            if (reveal > 0)
            {
                var panel = g.Save();
                g.TranslateTransform(0, cardY - Sc(PanelH));
                DrawPanel(g);
                g.Restore(panel);
            }

            var card = g.Save();
            g.TranslateTransform(0, cardY);
            if (reveal > 0) DrawDivider(g, 0);
            DrawSettingsButton(g);
            DrawBattery(g);
            DrawDivider(g, Sc(55));
            DrawPill(g);
            DrawDivider(g, Sc(108));
            DrawStartupButton(g);
            DrawExit(g);
            g.Restore(card);

            g.TranslateTransform(0, visible.Y);
            DrawCardBorder(g, visible.Height);
        }

        using var outline = Rounded(visible, Sc(8));
        _surface.Publish(Handle, Location, outline);
    }

    /// <summary>Borde de la tarjeta, con un reflejo tenue en el borde superior.</summary>
    private void DrawCardBorder(Graphics g, int height)
    {
        using var pen = new Pen(_t.Border, 1);
        using var path = Rounded(new Rectangle(0, 0, Sc(CardW) - 1, height - 1), Sc(8));
        g.DrawPath(pen, path);

        using var shine = new Pen(Color.FromArgb(28, Color.White), 1);
        g.DrawLine(shine, Sc(8), 1, Sc(CardW) - Sc(8), 1);
    }

    private void DrawPanel(Graphics g)
    {
        // Textos: DrawString suma ~1/6 em de margen, por eso x=13 para un origen en ~14.6.
        using (var titleFont = AppFonts.SemiBold(10.5f * _s))
            DrawPanelText(g, "Settings", titleFont, 22);

        using var font = AppFonts.SemiBold(9f * _s);
        DrawPanelText(g, "Polling", font, 67);
        DrawPanelText(g, "Rate", font, 79);
        DrawPanelText(g, "DPI", font, 135);
        DrawPanelText(g, "LOD", font, 179);
        DrawPanelText(g, "Sleep", font, 223);

        DrawDivider(g, Sc(113));
        DrawDivider(g, Sc(157));
        DrawDivider(g, Sc(201));

        // Inter es mas ancha que Segoe UI: 8.25 px deja en "4000 Hz" el mismo margen que antes.
        using var hzFont = AppFonts.SemiBold(8.25f * _s);
        // Las demas filas tienen lugar para 9 px: por debajo, "1600" se confunde con "1800".
        using var optionFont = AppFonts.SemiBold(Math.Max(9f, 8.25f * _s));
        // NoWrap + NoClip: "4000 Hz" entra justo en el boton; no debe partirse ni perder letras.
        using var cf = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.NoClip)
            { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.None };
        for (int i = 0; i < PanelHz.Length; i++)
            DrawHzChip(g, PanelHz[i], HzChipRect(i), hzFont, cf);
        foreach (var (row, y, options) in OptionRows)
            for (int i = 0; i < options.Length; i++)
                DrawOptionChip(g, row, options[i].value, options[i].label, ChipRect(i, y), optionFont, cf);
    }

    /// <summary>Texto del panel alineado a la izquierda y centrado verticalmente en centerY.</summary>
    private void DrawPanelText(Graphics g, string text, Font font, int centerY)
    {
        using var b = new SolidBrush(_t.Text);
        using var sf = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, b, new RectangleF(Sc(13), Sc(centerY - 10), Sc(100), Sc(20)), sf);
    }

    private void DrawHzChip(Graphics g, int hz, RectangleF r, Font font, StringFormat cf)
    {
        bool isLow = hz == Low, isHigh = hz == High;
        bool editingCurrent = (_editingSide == Side.Low && isLow) || (_editingSide == Side.High && isHigh);
        bool otherSide = (_editingSide == Side.Low && isHigh) || (_editingSide == Side.High && isLow);
        bool wiredOff = WiredDisabled(hz);

        Color bg = isLow ? _t.ThumbGreen : isHigh ? _t.ThumbBlue : _t.PillBg;
        Color txt = (isLow || isHigh) ? Color.White : _t.Muted;

        if (wiredOff) // cableado: > 1000 Hz no disponible, gris y no clickeable
        {
            (bg, txt) = UnavailableColors();
            editingCurrent = false;
        }
        else if (otherSide) // deshabilitado (no se puede repetir): atenuado
        {
            (bg, txt) = Dimmed(bg, txt);
        }
        else if (!isLow && !isHigh && _hoverHz == hz)
        {
            bg = _t.Hover;
        }

        DrawChip(g, $"{hz} Hz", r, bg, txt, editingCurrent, font, cf);
    }

    /// <summary>Opcion de DPI, LOD o Sleep: a lo sumo una elegida por fila, en verde.</summary>
    private void DrawOptionChip(Graphics g, SettingRow row, int value, string label, RectangleF r, Font font, StringFormat cf)
    {
        bool selected = SettingsLoaded && RowValue(row) == value;
        Color bg = selected ? _t.ThumbGreen : _t.PillBg;
        Color txt = selected ? Color.White : _t.Muted;

        if (SettingsLoaded && !RowEnabled(row)) // solo lectura: valor actual atenuado, resto gris
            (bg, txt) = selected ? Dimmed(bg, txt) : UnavailableColors();
        else if (!selected && _hoverOption == (row, value))
            bg = _t.Hover;

        DrawChip(g, label, r, bg, txt, false, font, cf);
    }

    /// <summary>Colores de un valor elegido que no se puede tocar.</summary>
    private static (Color bg, Color txt) Dimmed(Color bg, Color txt) =>
        (Color.FromArgb(110, bg), Color.FromArgb(150, txt));

    /// <summary>Colores de una opcion no disponible.</summary>
    private (Color bg, Color txt) UnavailableColors() =>
        (Color.FromArgb(60, _t.Muted), Color.FromArgb(120, _t.Muted));

    private void DrawChip(Graphics g, string label, RectangleF r, Color bg, Color txt, bool ring, Font font, StringFormat cf)
    {
        using (var b = new SolidBrush(bg))
        using (var p = Rounded(r, r.Height / 2f))
            g.FillPath(b, p);

        if (ring) // marca el valor actual del lado en edicion
        {
            using var pen = new Pen(Color.FromArgb(220, Color.White), _s);
            using var rp = Rounded(new RectangleF(r.X + _s, r.Y + _s, r.Width - 2 * _s, r.Height - 2 * _s), r.Height / 2f - _s);
            g.DrawPath(pen, rp);
        }

        using var tbr = new SolidBrush(txt);
        g.DrawString(label, font, tbr, r, cf);
    }

    private void DrawDivider(Graphics g, int y)
    {
        using var p = new Pen(_t.Border, 1);
        g.DrawLine(p, Sc(13), y, Sc(CardW) - Sc(13), y);
    }

    private void DrawSettingsButton(Graphics g)
    {
        var r = SettingsRect();
        if (_hover == Hit.Settings || _editMode) // abierto queda con fondo
        {
            using var hb = new SolidBrush(_t.Hover);
            using var hp = Rounded(r, Sc(8));
            g.FillPath(hb, hp);
        }

        var st = g.Save();
        g.TranslateTransform(r.X, r.Y);
        g.ScaleTransform(_s, _s);

        // engranaje: translate(6,9) scale(0.75) sobre viewBox 24.
        var sg = g.Save();
        g.TranslateTransform(6f, 9f);
        g.ScaleTransform(0.75f, 0.75f);
        DrawGear(g, _t.Text, 2f);
        g.Restore(sg);

        // texto: origen en x=30.7; DrawString suma ~1/6 em de margen a la izquierda.
        using (var font = AppFonts.SemiBold(10f))
        using (var tb = new SolidBrush(_t.Text))
        using (var sf = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center })
            g.DrawString("Settings", font, tb, new RectangleF(29f, 0f, 48f, 36f), sf);

        // flecha ^ : translate(77,12) scale(0.5) sobre path "M6 15l6-6 6 6". Gira 180 a medida que se abre el panel.
        var sa = g.Save();
        g.TranslateTransform(77f, 12f);
        g.ScaleTransform(0.5f, 0.5f);
        if (_reveal > 0)
        {
            g.TranslateTransform(12f, 12f);
            g.RotateTransform(180f * OpenFraction);
            g.TranslateTransform(-12f, -12f);
        }
        using (var pen = new Pen(_t.Text, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { new PointF(6, 15), new PointF(12, 9), new PointF(18, 15) });
        g.Restore(sa);

        g.Restore(st);
    }

    // Contorno del engranaje de los SVG de referencia (viewBox 24), con los arcos
    // convertidos a curvas Bezier: punto inicial y 3 puntos (x, y) por tramo.
    private static readonly float[] GearOutline =
    {
        12.22f, 2f, 12.07f, 2f, 11.93f, 2f, 11.78f, 2f, 10.68f, 2f, 9.78f, 2.9f,
        9.78f, 4f, 9.78f, 4.06f, 9.78f, 4.12f, 9.78f, 4.18f, 9.78f, 4.89f, 9.4f, 5.55f,
        8.78f, 5.91f, 8.64f, 5.99f, 8.49f, 6.08f, 8.35f, 6.16f, 7.73f, 6.52f, 6.97f, 6.52f,
        6.35f, 6.16f, 6.3f, 6.13f, 6.25f, 6.11f, 6.2f, 6.08f, 5.24f, 5.53f, 4.02f, 5.86f,
        3.47f, 6.81f, 3.4f, 6.94f, 3.32f, 7.06f, 3.25f, 7.19f, 2.7f, 8.15f, 3.03f, 9.37f,
        3.98f, 9.92f, 4.03f, 9.95f, 4.08f, 9.99f, 4.13f, 10.02f, 4.75f, 10.38f, 5.13f, 11.03f,
        5.13f, 11.74f, 5.13f, 11.91f, 5.13f, 12.08f, 5.13f, 12.25f, 5.13f, 12.97f, 4.75f, 13.63f,
        4.13f, 13.99f, 4.08f, 14.02f, 4.03f, 14.05f, 3.98f, 14.08f, 3.03f, 14.63f, 2.7f, 15.85f,
        3.25f, 16.81f, 3.32f, 16.94f, 3.4f, 17.06f, 3.47f, 17.19f, 4.02f, 18.14f, 5.24f, 18.47f,
        6.2f, 17.92f, 6.25f, 17.89f, 6.3f, 17.87f, 6.35f, 17.84f, 6.97f, 17.48f, 7.73f, 17.48f,
        8.35f, 17.84f, 8.49f, 17.92f, 8.64f, 18.01f, 8.78f, 18.09f, 9.4f, 18.45f, 9.78f, 19.11f,
        9.78f, 19.82f, 9.78f, 19.88f, 9.78f, 19.94f, 9.78f, 20f, 9.78f, 21.1f, 10.68f, 22f,
        11.78f, 22f, 11.93f, 22f, 12.07f, 22f, 12.22f, 22f, 13.32f, 22f, 14.22f, 21.1f,
        14.22f, 20f, 14.22f, 19.94f, 14.22f, 19.88f, 14.22f, 19.82f, 14.22f, 19.11f, 14.6f, 18.45f,
        15.22f, 18.09f, 15.36f, 18.01f, 15.51f, 17.92f, 15.65f, 17.84f, 16.27f, 17.48f, 17.03f, 17.48f,
        17.65f, 17.84f, 17.7f, 17.87f, 17.75f, 17.89f, 17.8f, 17.92f, 18.76f, 18.47f, 19.98f, 18.14f,
        20.53f, 17.19f, 20.6f, 17.06f, 20.68f, 16.93f, 20.75f, 16.8f, 21.3f, 15.84f, 20.97f, 14.62f,
        20.02f, 14.07f, 19.97f, 14.04f, 19.92f, 14.02f, 19.87f, 13.99f, 19.25f, 13.63f, 18.87f, 12.97f,
        18.87f, 12.25f, 18.87f, 12.08f, 18.87f, 11.92f, 18.87f, 11.75f, 18.87f, 11.03f, 19.25f, 10.37f,
        19.87f, 10.01f, 19.92f, 9.98f, 19.97f, 9.95f, 20.02f, 9.92f, 20.97f, 9.37f, 21.3f, 8.15f,
        20.75f, 7.19f, 20.68f, 7.06f, 20.6f, 6.94f, 20.53f, 6.81f, 19.98f, 5.86f, 18.76f, 5.53f,
        17.8f, 6.08f, 17.75f, 6.11f, 17.7f, 6.13f, 17.65f, 6.16f, 17.03f, 6.52f, 16.27f, 6.52f,
        15.65f, 6.16f, 15.51f, 6.08f, 15.36f, 5.99f, 15.22f, 5.91f, 14.6f, 5.55f, 14.22f, 4.89f,
        14.22f, 4.18f, 14.22f, 4.12f, 14.22f, 4.06f, 14.22f, 4f, 14.22f, 2.9f, 13.32f, 2f,
        12.22f, 2f,
    };

    /// <summary>Dibuja el engranaje de referencia sobre un viewBox de 24x24.</summary>
    private static void DrawGear(Graphics g, Color color, float stroke)
    {
        var pts = new PointF[GearOutline.Length / 2];
        for (int i = 0; i < pts.Length; i++)
            pts[i] = new PointF(GearOutline[2 * i], GearOutline[2 * i + 1]);

        using var path = new GraphicsPath();
        path.AddBeziers(pts);
        path.CloseFigure();

        using var pen = new Pen(color, stroke) { LineJoin = LineJoin.Round };
        g.DrawPath(pen, path);
        g.DrawEllipse(pen, 9f, 9f, 6f, 6f);
    }

    private void DrawBattery(Graphics g)
    {
        int pct = BatteryPercent ?? 0;
        string txt = BatteryPercent.HasValue ? $"{pct}%" : "N/A";

        using var font = AppFonts.SemiBold(10f * _s);
        using var textBrush = new SolidBrush(_t.Text);
        // Borde derecho fijo en x=195, a 6 px del icono de bateria. GenericTypographic evita el margen de DrawString.
        var textRect = new RectangleF(Sc(110), Sc(11), Sc(195) - Sc(110), Sc(36));
        using var sfR = new StringFormat(StringFormat.GenericTypographic)
            { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        g.DrawString(txt, font, textBrush, textRect, sfR);

        if (Charging)
        {
            // rayito de 20 px: termina 4 px antes del texto, segun su ancho real.
            float textW = g.MeasureString(txt, font, textRect.Size, sfR).Width;
            var sb = g.Save();
            g.TranslateTransform(textRect.Right - textW - Sc(4) - 20f * _s, Sc(19));
            g.ScaleTransform(_s * 0.8333f, _s * 0.8333f);
            ChargeIcon.Draw(g, _t.ChargeCircle);
            g.Restore(sb);
        }

        var st = g.Save();
        g.TranslateTransform(Sc(201), Sc(21.5f));
        g.ScaleTransform(_s, _s);
        using (var stroke = new Pen(_t.Text, 1.5f))
        {
            using var outer = Rounded(new RectangleF(0.75f, 0.75f, 25.5f, 13.5f), 3.5f);
            g.DrawPath(stroke, outer);
        }
        using (var fill = new SolidBrush(_t.Text))
        using (var term = Rounded(new RectangleF(27.25f, 4.5f, 2.25f, 6f), 1f))
            g.FillPath(fill, term);
        if (BatteryPercent.HasValue && pct > 0)
        {
            float w = 21f * Math.Min(pct, 100) / 100f;
            using var bf = new SolidBrush(_t.BattColor);
            using var fillPath = Rounded(new RectangleF(3f, 3f, w, 9f), 1.75f);
            g.FillPath(bf, fillPath);
        }
        g.Restore(st);
    }

    private void DrawPill(Graphics g)
    {
        var pill = PillRect();
        using (var bg = new SolidBrush(_t.PillBg))
        using (var path = Rounded(pill, pill.Height / 2f))
            g.FillPath(bg, path);

        bool lowActive = AppliedHz == Low;
        bool highActive = AppliedHz == High;

        using var font = AppFonts.SemiBold(9.5f * _s);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        if (!lowActive && !highActive && !_editMode)
        {
            string label = WiredCapped ? $"{AppliedHz} Hz (wired)" : $"Current: {AppliedHz} Hz";
            using var lb = new SolidBrush(_t.Muted);
            g.DrawString(label, font, lb, pill, sf);
            DrawEditHints(g, pill);
            return;
        }

        float inset = Sc(3);
        float thumbW = pill.Width / 2f - inset;
        float thumbX = lowActive ? pill.X + inset : pill.X + pill.Width / 2f;
        if (lowActive || highActive)
        {
            var thumb = new RectangleF(thumbX, pill.Y + inset, thumbW, pill.Height - 2 * inset);
            Color thumbColor = lowActive ? _t.ThumbGreen : _t.ThumbBlue;
            using var tb = new SolidBrush(thumbColor);
            using var tp = Rounded(thumb, thumb.Height / 2f);
            g.FillPath(tb, tp);
        }

        Color cLow = lowActive ? Color.White : _t.Muted;
        Color cHigh = highActive ? Color.White : _t.Muted;
        using (var bLow = new SolidBrush(cLow)) g.DrawString($"{Low} Hz", font, bLow, PillLowRect(), sf);
        using (var bHigh = new SolidBrush(cHigh)) g.DrawString($"{High} Hz", font, bHigh, PillHighRect(), sf);

        DrawEditHints(g, pill);
    }

    /// <summary>En modo edicion: borde punteado en la pildora + resaltado del lado en edicion.</summary>
    private void DrawEditHints(Graphics g, RectangleF pill)
    {
        if (!_editMode) return;

        var sideRect = _editingSide == Side.Low ? PillLowRect() : PillHighRect();
        using (var hl = new SolidBrush(Color.FromArgb(60, _t.Text)))
        using (var hp = Rounded(new RectangleF(sideRect.X + Sc(2), sideRect.Y + Sc(2),
                                               sideRect.Width - Sc(4), sideRect.Height - Sc(4)),
                                (sideRect.Height - Sc(4)) / 2f))
            g.FillPath(hl, hp);

        using var pen = new Pen(_t.Text, 1.5f) { DashStyle = DashStyle.Dash };
        using var path = Rounded(pill, pill.Height / 2f);
        g.DrawPath(pen, path);
    }

    private void DrawStartupButton(Graphics g)
    {
        var r = StartupRect();
        bool on = StartupEnabled;
        Color bg = on ? _t.IcoBgActive : (_hover == Hit.Startup ? _t.Hover : Color.Transparent);
        Color fg = on ? _t.IcoColorActive : _t.Muted;

        using (var b = new SolidBrush(bg))
        using (var path = Rounded(r, Sc(8)))
            g.FillPath(b, path);

        var st = g.Save();
        g.TranslateTransform(r.X, r.Y);
        float s36 = r.Width / 36f;
        g.ScaleTransform(s36, s36);

        var st2 = g.Save();
        g.TranslateTransform(9f, 9f);
        g.ScaleTransform(0.75f, 0.75f);
        using (var pen = new Pen(fg, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawArc(pen, 4f, 4.31f, 16f, 16f, 225.5f, -271f);
            g.DrawLine(pen, 12f, 3f, 12f, 11f);
        }
        g.Restore(st2);

        if (on)
        {
            using var ring = new SolidBrush(_t.IcoBgActive);
            using var inner = new SolidBrush(_t.Badge);
            g.FillEllipse(ring, 20f, 20f, 12f, 12f);
            g.FillEllipse(inner, 22f, 22f, 8f, 8f);
        }
        g.Restore(st);
    }

    private void DrawExit(Graphics g)
    {
        var r = ExitRect();
        if (_hover == Hit.Exit)
        {
            using var hb = new SolidBrush(_t.Hover);
            using var hp = Rounded(r, Sc(6));
            g.FillPath(hb, hp);
        }

        // La "t" termina donde termina el icono de bateria (x=201 + 29.5); el icono va 6 px antes del texto.
        using var font = AppFonts.Regular(9.5f * _s);
        using var sf = new StringFormat(StringFormat.GenericTypographic)
            { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        float right = Sc(201) + 30.5f * _s; // +1: margen propio de la "t"
        var textRect = new RectangleF(r.X, r.Y, right - r.X, r.Height);
        float textW = g.MeasureString("Exit", font, textRect.Size, sf).Width;

        var st = g.Save();
        float icon = Sc(16);
        g.TranslateTransform((float)Math.Round(right - textW - 6f * _s - icon), Sc(127));
        float f = icon / 24f;
        g.ScaleTransform(f, f);
        using (var pen = new Pen(_t.Text, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawLines(pen, new[] { new PointF(9, 21), new PointF(5, 21), new PointF(5, 3), new PointF(9, 3) });
            g.DrawLine(pen, 21, 12, 9, 12);
            g.DrawLines(pen, new[] { new PointF(16, 17), new PointF(21, 12), new PointF(16, 7) });
        }
        g.Restore(st);

        using var tb = new SolidBrush(_t.Text);
        g.DrawString("Exit", font, tb, textRect, sf);
    }

    private static GraphicsPath Rounded(Rectangle rect, int radius) =>
        Rounded(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), radius);

    private static GraphicsPath Rounded(RectangleF rect, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        if (d <= 0) { path.AddRectangle(rect); path.CloseFigure(); return path; }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetMessageTime();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, int flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    /// <summary>Imagen en memoria que se publica como contenido de una ventana WS_EX_LAYERED.</summary>
    private sealed class LayeredSurface : IDisposable
    {
        private readonly Size _size;
        private readonly int[] _pixels;
        private readonly IntPtr _dc, _bitmap, _oldBitmap, _bits;

        public LayeredSurface(int width, int height)
        {
            _size = new Size(width, height);
            _pixels = new int[width * height];
            var header = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, // de arriba hacia abajo
                Planes = 1, BitCount = 32,
            };
            _dc = CreateCompatibleDC(IntPtr.Zero);
            _bitmap = CreateDIBSection(_dc, ref header, 0, out _bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero)
            {
                DeleteDC(_dc);
                throw new System.ComponentModel.Win32Exception("CreateDIBSection");
            }
            _oldBitmap = SelectObject(_dc, _bitmap);
        }

        public Graphics CreateGraphics() => Graphics.FromHdc(_dc);

        /// <summary>Deja opaco el interior del contorno y transparente el resto, y actualiza la ventana.</summary>
        public void Publish(IntPtr window, Point location, GraphicsPath outline)
        {
            GdiFlush();
            Marshal.Copy(_bits, _pixels, 0, _pixels.Length);
            for (int i = 0; i < _pixels.Length; i++) _pixels[i] &= 0xFFFFFF;

            using (var region = new Region(outline))
            using (var identity = new Matrix())
                foreach (var scan in region.GetRegionScans(identity))
                    for (int y = (int)scan.Top; y < (int)scan.Bottom; y++)
                        for (int x = (int)scan.Left; x < (int)scan.Right; x++)
                            _pixels[y * _size.Width + x] |= unchecked((int)0xFF000000);

            for (int i = 0; i < _pixels.Length; i++)
                if (_pixels[i] >= 0) _pixels[i] = 0; // alfa 0: transparente y deja pasar los clicks
            Marshal.Copy(_pixels, 0, _bits, _pixels.Length);

            var size = _size;
            var origin = Point.Empty;
            var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 }; // AC_SRC_ALPHA
            UpdateLayeredWindow(window, IntPtr.Zero, ref location, ref size, _dc, ref origin, 0, ref blend, 2); // ULW_ALPHA
        }

        public void Dispose()
        {
            SelectObject(_dc, _oldBitmap);
            DeleteObject(_bitmap);
            DeleteDC(_dc);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BlendFunction
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, int usage, out IntPtr bits, IntPtr section, int offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern bool GdiFlush();

        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr dstDc, ref Point location, ref Size size,
            IntPtr srcDc, ref Point srcLocation, int colorKey, ref BlendFunction blend, int flags);
    }
}
