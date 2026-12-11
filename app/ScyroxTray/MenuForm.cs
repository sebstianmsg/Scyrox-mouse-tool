using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ScyroxTray;

/// <summary>
/// Panel flotante del tray, dibujado a medida segun el diseño de referencia:
/// fila de bateria + boton redondo "Iniciar con Windows", toggle pill 500/4000, fila Salir.
/// Se cierra al perder el foco. Sin timers en reposo.
/// </summary>
public sealed class MenuForm : Form
{
    public event Action<int>? HzSelected;
    public event Action? StartupToggled;
    public event Action? ExitRequested;

    // Estado que setea TrayApp antes de mostrar.
    public int CurrentHz = 500;
    public bool StartupEnabled;
    public int? BatteryPercent;
    public bool Charging;

    private Theme _t = Theme.Current();
    private float _s = 1f; // factor DPI

    private enum Hit { None, Power, Seg500, Seg4000, Exit }
    private Hit _hover = Hit.None;

    // Layout base en px @96dpi.
    private const int CardW = 248;
    private const int CardH = 154;

    public MenuForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        _s = DeviceDpi / 96f;
        ClientSize = new Size(Sc(CardW), Sc(CardH));

        Deactivate += (_, _) => Hide();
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

    private void ApplyRoundedRegion()
    {
        int r = Sc(8);
        using var path = Rounded(new Rectangle(0, 0, Width, Height), r);
        Region = new Region(path);
    }

    // ---- hit testing ----
    private RectangleF PowerRect() => new(Sc(202), Sc(10), Sc(36), Sc(36));
    private RectangleF PillRect() => new(Sc(12), Sc(62), Sc(224), Sc(36));
    private RectangleF Seg500Rect() { var p = PillRect(); return new(p.X, p.Y, p.Width / 2, p.Height); }
    private RectangleF Seg4000Rect() { var p = PillRect(); return new(p.X + p.Width / 2, p.Y, p.Width / 2, p.Height); }
    private RectangleF ExitRect() => new(Sc(8), Sc(112), Sc(CardW - 16), Sc(34));

    private Hit HitTest(Point p)
    {
        if (PowerRect().Contains(p)) return Hit.Power;
        if (Seg500Rect().Contains(p)) return Hit.Seg500;
        if (Seg4000Rect().Contains(p)) return Hit.Seg4000;
        if (ExitRect().Contains(p)) return Hit.Exit;
        return Hit.None;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var h = HitTest(e.Location);
        Cursor = h == Hit.None ? Cursors.Default : Cursors.Hand;
        if (h != _hover) { _hover = h; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != Hit.None) { _hover = Hit.None; Invalidate(); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        switch (HitTest(e.Location))
        {
            case Hit.Power: StartupToggled?.Invoke(); Invalidate(); break;
            case Hit.Seg500: HzSelected?.Invoke(500); Invalidate(); break;
            case Hit.Seg4000: HzSelected?.Invoke(4000); Invalidate(); break;
            case Hit.Exit: ExitRequested?.Invoke(); break;
        }
    }

    // ---- painting ----
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(_t.CardBg);

        // borde
        using (var borderPen = new Pen(_t.Border, 1))
        using (var bpath = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Sc(8)))
            g.DrawPath(borderPen, bpath);

        DrawBattery(g);
        DrawPowerButton(g);
        DrawDivider(g, Sc(54));
        DrawPill(g);
        DrawDivider(g, Sc(106));
        DrawExit(g);
    }

    private void DrawDivider(Graphics g, int y)
    {
        using var p = new Pen(_t.Border, 1);
        g.DrawLine(p, Sc(12), y, Width - Sc(12), y);
    }

    private void DrawBattery(Graphics g)
    {
        int pct = BatteryPercent ?? 0;
        string txt = BatteryPercent.HasValue ? $"{pct}%" : "n/d";

        using var font = new Font("Segoe UI", 10f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(_t.Text);
        var textRect = new RectangleF(Sc(14), Sc(8), Sc(40), Sc(40));
        using var sfR = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        g.DrawString(txt, font, textBrush, textRect, sfR);

        // Rayo de carga entre el % y la pila (solo si carga). Desplaza la pila a la derecha.
        float battX = 58f;
        if (Charging)
        {
            var sb = g.Save();
            float boltSize = 20f;
            g.TranslateTransform(Sc(62), Sc(18));
            g.ScaleTransform(_s * boltSize / 24f, _s * boltSize / 24f);
            ChargeIcon.Draw(g, _t.ChargeCircle);
            g.Restore(sb);
            battX = 90f; // 62 + 20 + 8
        }

        // icono de pila (viewBox 30x15)
        var st = g.Save();
        g.TranslateTransform(Sc(battX), Sc(20.5f));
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

    private void DrawPowerButton(Graphics g)
    {
        var r = PowerRect();
        bool on = StartupEnabled;
        Color bg = on ? _t.IcoBgActive : (_hover == Hit.Power ? _t.Hover : _t.CardBg);
        Color fg = on ? _t.IcoColorActive : _t.Muted;

        using (var b = new SolidBrush(bg))
        using (var path = Rounded(r, Sc(8)))
            g.FillPath(b, path);

        // Dibujo en el espacio 36x36 del SVG (inicio-on/off).
        var st = g.Save();
        g.TranslateTransform(r.X, r.Y);
        float s36 = r.Width / 36f;
        g.ScaleTransform(s36, s36);

        // icono power: transform(9,9) scale(0.75), paths M12 3v8 / M6.4 6.6 a8 8 0 1 0 11.2 0
        var st2 = g.Save();
        g.TranslateTransform(9f, 9f);
        g.ScaleTransform(0.75f, 0.75f);
        using (var pen = new Pen(fg, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawArc(pen, 4f, 4.31f, 16f, 16f, 225.5f, -271f); // circulo abierto arriba
            g.DrawLine(pen, 12f, 3f, 12f, 11f);                  // linea vertical
        }
        g.Restore(st2);

        // badge: circle r6 (anillo del color del card) + r4 (verde), centro (26,26)
        if (on)
        {
            using var ring = new SolidBrush(_t.CardBg);
            using var inner = new SolidBrush(_t.Badge);
            g.FillEllipse(ring, 20f, 20f, 12f, 12f);
            g.FillEllipse(inner, 22f, 22f, 8f, 8f);
        }
        g.Restore(st);
    }

    private void DrawPill(Graphics g)
    {
        var pill = PillRect();
        using (var bg = new SolidBrush(_t.PillBg))
        using (var path = Rounded(pill, pill.Height / 2f))
            g.FillPath(bg, path);

        // thumb
        float inset = Sc(3);
        float thumbW = pill.Width / 2f - inset;
        float thumbX = CurrentHz == 500 ? pill.X + inset : pill.X + pill.Width / 2f;
        var thumb = new RectangleF(thumbX, pill.Y + inset, thumbW, pill.Height - 2 * inset);
        Color thumbColor = CurrentHz == 500 ? _t.ThumbGreen : _t.ThumbBlue;
        using (var tb = new SolidBrush(thumbColor))
        using (var tp = Rounded(thumb, thumb.Height / 2f))
            g.FillPath(tb, tp);

        using var font = new Font("Segoe UI", 9.5f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        Color c500 = CurrentHz == 500 ? Color.White : _t.Muted;
        Color c4000 = CurrentHz == 4000 ? Color.White : _t.Muted;
        using (var b500 = new SolidBrush(c500)) g.DrawString("500 Hz", font, b500, Seg500Rect(), sf);
        using (var b4000 = new SolidBrush(c4000)) g.DrawString("4000 Hz", font, b4000, Seg4000Rect(), sf);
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

        // icono salir (viewBox 24, 16px)
        var st = g.Save();
        float icon = Sc(16);
        g.TranslateTransform(r.X + Sc(10), r.Y + (r.Height - icon) / 2);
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
        g.DrawString("Salir", font, tb, new RectangleF(r.X + Sc(30), r.Y, r.Width - Sc(30), r.Height), sf);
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
