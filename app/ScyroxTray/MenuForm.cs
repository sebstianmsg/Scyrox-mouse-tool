using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ScyroxTray;

/// <summary>
/// Panel flotante del tray, dibujado a medida segun el diseño de referencia
/// (Assets/Visual ref/tray-svgs-v2, replicado en GDI+):
///   fila superior: engranaje + flecha (izq) y bateria (der);
///   pildora con el par elegido (menor=verde izq, mayor=azul der);
///   fila inferior: boton "Iniciar con Windows" (izq) y "Salir" (der).
/// El engranaje abre el panel "Polling Rate" (modo edicion) hacia arriba.
/// Se cierra al perder el foco. Sin timers en reposo.
/// </summary>
public sealed class MenuForm : Form
{
    public Func<int, bool>? ApplyHz;         // aplicar al mouse; devuelve true si se confirmo
    public event Action? PairChanged;        // persistir Low/High/Active (edicion)
    public event Action? StartupToggled;
    public event Action? ExitRequested;

    // Estado que setea TrayApp antes de mostrar.
    public int Low = 500;      // par: lado izquierdo (menor)
    public int High = 4000;    // par: lado derecho (mayor)
    public int Active = 500;   // lado aplicado (preferencia, == Low o == High)
    public int AppliedHz = 500; // lo que el mouse tiene realmente (runtime)
    public bool WiredCapped;   // true: cableado limitado a 1000 Hz -> etiqueta "(cable)"
    public bool Wired;         // enlace cableado: 2000/4000/8000 deshabilitados en el panel
    public bool StartupEnabled;
    public int? BatteryPercent;
    public bool Charging;

    private Theme _t = Theme.Current();
    private float _s = 1f; // factor DPI

    private enum Hit { None, Gear, PillLow, PillHigh, Startup, Exit }
    private Hit _hover = Hit.None;
    private int _hoverHz;  // boton del panel bajo el cursor (0 = ninguno)

    private enum Side { Low, High }
    private Side _editingSide = Side.Low;
    private bool _editMode;
    private int _cardY;    // offset vertical del card cuando el panel esta desplegado

    // Layout base en px @96dpi (tarjeta cerrada).
    private const int CardW = 248;
    private const int CardH = 163;
    private const int PanelH = 127;
    private const int Gap = 8;
    private const int PanelArea = PanelH + Gap; // lo que crece el form hacia arriba

    private static readonly int[] PanelHz = { 125, 250, 500, 1000, 2000, 4000, 8000 };

    public MenuForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        _s = DeviceDpi / 96f;
        ClientSize = new Size(Sc(CardW), Sc(CardH));

        Deactivate += (_, _) => OnDeactivated();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int CS_DROPSHADOW = 0x00020000;
            var cp = base.CreateParams;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    private int Sc(float v) => (int)Math.Round(v * _s);

    public void ShowAtCursor()
    {
        _t = Theme.Current();
        BackColor = _t.CardBg;
        _s = DeviceDpi / 96f;
        _editMode = false;
        _editingSide = Side.Low;
        _cardY = 0;
        ClientSize = new Size(Sc(CardW), Sc(CardH));
        ApplyRoundedRegion();

        var pos = Cursor.Position;
        var wa = Screen.FromPoint(pos).WorkingArea;
        int x = pos.X - Width;
        int y = pos.Y - Height;
        if (x < wa.Left) x = pos.X;
        if (y < wa.Top) y = pos.Y;
        x = Math.Min(Math.Max(x, wa.Left), wa.Right - Width);
        y = Math.Min(Math.Max(y, wa.Top), wa.Bottom - Height);
        Location = new Point(x, y);

        Show();
        Activate();
        SetForegroundWindow(Handle);
        Invalidate();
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

    private void ApplyRoundedRegion()
    {
        int r = Sc(8);
        if (_cardY > 0)
        {
            using var panel = Rounded(new Rectangle(0, 0, Sc(CardW), Sc(PanelH)), r);
            using var card = Rounded(new Rectangle(0, _cardY, Sc(CardW), Sc(CardH)), r);
            var reg = new Region(panel);
            reg.Union(card);
            Region = reg;
        }
        else
        {
            using var path = Rounded(new Rectangle(0, 0, Width, Height), r);
            Region = new Region(path);
        }
    }

    // ---- modo edicion: layout / transiciones ----

    private void ToggleEdit()
    {
        if (_editMode) ExitEdit();
        else EnterEdit();
    }

    private void EnterEdit()
    {
        _editMode = true;
        _editingSide = Side.Low; // por defecto queda seleccionado el lado izquierdo
        SetPanelLayout(true);
    }

    private void ExitEdit()
    {
        _editMode = false;
        SetPanelLayout(false);
        PairChanged?.Invoke(); // se guarda al salir
    }

    /// <summary>Crece/encoge el form manteniendo fija en pantalla la posicion del card.</summary>
    private void SetPanelLayout(bool open)
    {
        int cardScreenY = Location.Y + _cardY; // posicion en pantalla del borde superior del card
        _cardY = open ? Sc(PanelArea) : 0;
        ClientSize = new Size(Sc(CardW), open ? Sc(CardH + PanelArea) : Sc(CardH));
        ApplyRoundedRegion();

        var wa = Screen.FromPoint(Location).WorkingArea;
        int newY = cardScreenY - _cardY;
        newY = Math.Min(Math.Max(newY, wa.Top), wa.Bottom - Height);
        Location = new Point(Location.X, newY);
        Invalidate();
    }

    // ---- hit testing (coords del card, relativas a su origen) ----
    private RectangleF GearRect() => new(Sc(11), Sc(11), Sc(50), Sc(36));
    private RectangleF PillRect() => new(Sc(13), Sc(64), Sc(222), Sc(36));
    private RectangleF PillLowRect() { var p = PillRect(); return new(p.X, p.Y, p.Width / 2, p.Height); }
    private RectangleF PillHighRect() { var p = PillRect(); return new(p.X + p.Width / 2, p.Y, p.Width / 2, p.Height); }
    private RectangleF StartupRect() => new(Sc(11), Sc(117), Sc(36), Sc(36));
    private RectangleF ExitRect() => new(Sc(164), Sc(117), Sc(72), Sc(36));

    /// <summary>Rect de cada boton del panel (coords absolutas del form; panel en el tope).</summary>
    private RectangleF PanelBtnRect(int index)
    {
        int col = index % 4, row = index / 4;
        float[] xs = { 13, 70, 127, 184 };
        float y = row == 0 ? 41 : 81;
        return new RectangleF(Sc(xs[col]), Sc(y), Sc(51), Sc(34));
    }

    private bool WiredDisabled(int hz) => Wired && hz > ScyroxDevice.WiredMaxHz;

    private int PanelHzAt(Point p)
    {
        if (!_editMode) return 0;
        for (int i = 0; i < PanelHz.Length; i++)
            if (PanelBtnRect(i).Contains(p) && !WiredDisabled(PanelHz[i])) return PanelHz[i];
        return 0;
    }

    private Hit HitTest(Point pAbs)
    {
        var p = new Point(pAbs.X, pAbs.Y - _cardY); // a coords del card
        if (GearRect().Contains(p)) return Hit.Gear;
        if (PillLowRect().Contains(p)) return Hit.PillLow;
        if (PillHighRect().Contains(p)) return Hit.PillHigh;
        if (StartupRect().Contains(p)) return Hit.Startup;
        if (ExitRect().Contains(p)) return Hit.Exit;
        return Hit.None;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hz = PanelHzAt(e.Location);
        var h = hz != 0 ? Hit.None : HitTest(e.Location);
        bool hand = hz != 0 || h != Hit.None;
        Cursor = hand ? Cursors.Hand : Cursors.Default;
        if (h != _hover || hz != _hoverHz) { _hover = h; _hoverHz = hz; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != Hit.None || _hoverHz != 0) { _hover = Hit.None; _hoverHz = 0; Invalidate(); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);

        if (_editMode)
        {
            int hz = PanelHzAt(e.Location);
            if (hz != 0) { AssignValue(hz); return; }
        }

        switch (HitTest(e.Location))
        {
            case Hit.Gear:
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

    // ---- painting ----
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(_t.CardBg);

        if (_editMode) DrawPanel(g);

        var st = g.Save();
        g.TranslateTransform(0, _cardY);

        // borde del card
        using (var borderPen = new Pen(_t.Border, 1))
        using (var bpath = Rounded(new Rectangle(0, 0, Sc(CardW) - 1, Sc(CardH) - 1), Sc(8)))
            g.DrawPath(borderPen, bpath);

        DrawGearButton(g);
        DrawBattery(g);
        DrawDivider(g, Sc(55));
        DrawPill(g);
        DrawDivider(g, Sc(108));
        DrawStartupButton(g);
        DrawExit(g);

        g.Restore(st);
    }

    private void DrawPanel(Graphics g)
    {
        var fill = new Rectangle(0, 0, Sc(CardW), Sc(PanelH));
        using (var bg = new SolidBrush(_t.CardBg))
            g.FillRectangle(bg, fill);
        using (var borderPen = new Pen(_t.Border, 1))
        using (var bpath = Rounded(new Rectangle(0, 0, Sc(CardW) - 1, Sc(PanelH) - 1), Sc(8)))
            g.DrawPath(borderPen, bpath);

        using (var titleFont = new Font("Segoe UI", 10.5f * _s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var tb = new SolidBrush(_t.Text))
        using (var sf = new StringFormat { LineAlignment = StringAlignment.Center })
            g.DrawString("Polling Rate", titleFont, tb, new RectangleF(Sc(13), Sc(10), Sc(200), Sc(24)), sf);

        using var font = new Font("Segoe UI", 9f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var cf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (int i = 0; i < PanelHz.Length; i++)
            DrawPanelButton(g, PanelHz[i], PanelBtnRect(i), font, cf);
    }

    private void DrawPanelButton(Graphics g, int hz, RectangleF r, Font font, StringFormat cf)
    {
        bool isLow = hz == Low, isHigh = hz == High;
        bool editingCurrent = (_editingSide == Side.Low && isLow) || (_editingSide == Side.High && isHigh);
        bool otherSide = (_editingSide == Side.Low && isHigh) || (_editingSide == Side.High && isLow);
        bool wiredOff = WiredDisabled(hz);

        Color bg = isLow ? _t.ThumbGreen : isHigh ? _t.ThumbBlue : _t.PillBg;
        Color txt = (isLow || isHigh) ? Color.White : _t.Muted;

        if (wiredOff) // cableado: > 1000 Hz no disponible, gris y no clickeable
        {
            bg = Color.FromArgb(60, _t.Muted);
            txt = Color.FromArgb(120, _t.Muted);
            editingCurrent = false;
        }
        else if (otherSide) // deshabilitado (no se puede repetir): atenuado
        {
            bg = Color.FromArgb(110, bg);
            txt = Color.FromArgb(150, txt);
        }
        else if (!isLow && !isHigh && _hoverHz == hz)
        {
            bg = _t.Hover;
        }

        using (var b = new SolidBrush(bg))
        using (var p = Rounded(r, r.Height / 2f))
            g.FillPath(b, p);

        if (editingCurrent) // marcar el valor actual del lado en edicion
        {
            using var ring = new Pen(Color.FromArgb(220, Color.White), 2f);
            using var rp = Rounded(new RectangleF(r.X + 1.5f, r.Y + 1.5f, r.Width - 3, r.Height - 3), (r.Height - 3) / 2f);
            g.DrawPath(ring, rp);
        }

        using var tbr = new SolidBrush(txt);
        g.DrawString($"{hz} Hz", font, tbr, r, cf);
    }

    private void DrawDivider(Graphics g, int y)
    {
        using var p = new Pen(_t.Border, 1);
        g.DrawLine(p, Sc(13), y, Sc(CardW) - Sc(13), y);
    }

    private void DrawGearButton(Graphics g)
    {
        var r = GearRect();
        if (_hover == Hit.Gear || _editMode) // en edicion el engranaje queda con fondo
        {
            using var hb = new SolidBrush(_t.Hover);
            using var hp = Rounded(r, Sc(8));
            g.FillPath(hb, hp);
        }

        var st = g.Save();
        g.TranslateTransform(r.X, r.Y);
        g.ScaleTransform(_s, _s);

        // engranaje: translate(8,9) scale(0.75) sobre viewBox 24.
        var sg = g.Save();
        g.TranslateTransform(8f, 9f);
        g.ScaleTransform(0.75f, 0.75f);
        DrawGear(g, 12f, 12f, 9.5f, _t.Text, 2f);
        g.Restore(sg);

        // flecha ^ : translate(30,12) scale(0.5) sobre path "M6 15l6-6 6 6". Gira 180 en edicion.
        var sa = g.Save();
        g.TranslateTransform(30f, 12f);
        g.ScaleTransform(0.5f, 0.5f);
        if (_editMode)
        {
            g.TranslateTransform(12f, 12f);
            g.RotateTransform(180f);
            g.TranslateTransform(-12f, -12f);
        }
        using (var pen = new Pen(_t.Text, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { new PointF(6, 15), new PointF(12, 9), new PointF(18, 15) });
        g.Restore(sa);

        g.Restore(st);
    }

    /// <summary>Dibuja un engranaje (cog) centrado en (cx,cy) con radio exterior r, 8 dientes.</summary>
    private static void DrawGear(Graphics g, float cx, float cy, float r, Color color, float stroke)
    {
        const int teeth = 8;
        float rInner = r * 0.72f;   // valle entre dientes
        float half = (float)(Math.PI / teeth) * 0.42f; // medio ancho angular del diente
        using var path = new GraphicsPath();
        var pts = new List<PointF>();
        for (int i = 0; i < teeth; i++)
        {
            double a = i * 2 * Math.PI / teeth - Math.PI / 2;
            pts.Add(P(a - half, rInner));
            pts.Add(P(a - half * 0.6, r));
            pts.Add(P(a + half * 0.6, r));
            pts.Add(P(a + half, rInner));
        }
        path.AddPolygon(pts.ToArray());
        using (var pen = new Pen(color, stroke) { LineJoin = LineJoin.Round })
            g.DrawPath(pen, path);

        float hr = r * 0.32f;
        using (var pen = new Pen(color, stroke))
            g.DrawEllipse(pen, cx - hr, cy - hr, hr * 2, hr * 2);

        PointF P(double ang, float rad) =>
            new((float)(cx + rad * Math.Cos(ang)), (float)(cy + rad * Math.Sin(ang)));
    }

    private void DrawBattery(Graphics g)
    {
        int pct = BatteryPercent ?? 0;
        string txt = BatteryPercent.HasValue ? $"{pct}%" : "n/d";

        using var font = new Font("Segoe UI", 10f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(_t.Text);
        var textRect = new RectangleF(Sc(110), Sc(11), Sc(55), Sc(36));
        using var sfR = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        g.DrawString(txt, font, textBrush, textRect, sfR);

        if (Charging)
        {
            var sb = g.Save();
            g.TranslateTransform(Sc(173), Sc(19));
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

        using var font = new Font("Segoe UI", 9.5f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        if (!lowActive && !highActive && !_editMode)
        {
            string label = WiredCapped ? $"{AppliedHz} Hz (cable)" : $"Actual: {AppliedHz} Hz";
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
        Color bg = on ? _t.IcoBgActive : (_hover == Hit.Startup ? _t.Hover : _t.CardBg);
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

        var st = g.Save();
        float icon = Sc(16);
        g.TranslateTransform(Sc(176), Sc(127));
        float f = icon / 24f;
        g.ScaleTransform(f, f);
        using (var pen = new Pen(_t.Text, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawLines(pen, new[] { new PointF(9, 21), new PointF(5, 21), new PointF(5, 3), new PointF(9, 3) });
            g.DrawLine(pen, 21, 12, 9, 12);
            g.DrawLines(pen, new[] { new PointF(16, 17), new PointF(21, 12), new PointF(16, 7) });
        }
        g.Restore(st);

        using var font = new Font("Segoe UI", 9.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
        using var tb = new SolidBrush(_t.Text);
        using var sf = new StringFormat { LineAlignment = StringAlignment.Center };
        g.DrawString("Salir", font, tb, new RectangleF(Sc(196), r.Y, Sc(40), r.Height), sf);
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
}
