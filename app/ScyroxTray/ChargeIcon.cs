using System.Drawing.Drawing2D;

namespace ScyroxTray;

/// <summary>Rayo de carga (icono-cargando.svg), dibujado en el espacio viewBox 24x24.</summary>
public static class ChargeIcon
{
    // path "M13.2 4L6.5 13.2h4.8L10.6 20l6.9-9.4h-4.9L13.2 4z"
    private static readonly PointF[] Bolt =
    {
        new(13.2f, 4f), new(6.5f, 13.2f), new(11.3f, 13.2f),
        new(10.6f, 20f), new(17.5f, 10.6f), new(12.6f, 10.6f),
    };

    /// <summary>Dibuja el circulo + rayo. El caller ya aplico translate/scale a viewBox 24.</summary>
    public static void Draw(Graphics g, Color circle)
    {
        using (var cb = new SolidBrush(circle))
            g.FillEllipse(cb, 0f, 0f, 24f, 24f);

        using var path = new GraphicsPath();
        path.AddPolygon(Bolt);
        using (var fill = new SolidBrush(Theme.BoltFill))
            g.FillPath(fill, path);
        using (var pen = new Pen(Theme.BoltStroke, 1f) { LineJoin = LineJoin.Round })
            g.DrawPath(pen, path);
    }
}
