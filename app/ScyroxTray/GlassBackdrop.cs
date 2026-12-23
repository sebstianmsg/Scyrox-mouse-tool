using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ScyroxTray;

/// <summary>
/// Fondo translucido del menu, dibujado por la app: una captura de lo que hay detras,
/// desenfocada y tenida con el color de la tarjeta. No usa el Acrylic de Windows, que pasa
/// a color solido con el ahorro de bateria. Es una imagen fija y vive solo en memoria.
/// </summary>
public sealed class GlassBackdrop : IDisposable
{
    private const int TintAlpha = 153; // 60%: mas bajo se nota mas el fondo, pero el texto pierde contraste
    private const int Shrink = 8;      // el desenfoque se hace a 1/8 del tamano
    private const int BlurRadius = 2;  // en pixeles reducidos
    private const int BlurPasses = 3;  // 3 pasadas de caja aproximan un desenfoque gaussiano
    private const int Margin = Shrink * BlurRadius * BlurPasses; // alcance del desenfoque

    private readonly Rectangle _area; // zona cubierta, en coordenadas de pantalla
    private readonly Bitmap _image;

    private GlassBackdrop(Rectangle area, Bitmap image)
    {
        _area = area;
        _image = image;
    }

    /// <summary>Captura la zona. Devuelve null si no se puede: el menu usa entonces el fondo solido.</summary>
    public static GlassBackdrop? Capture(Rectangle area, Color tint)
    {
        Bitmap? image = null;
        try
        {
            // El margen hace que los bordes se mezclen con lo que tienen alrededor.
            var source = Rectangle.Intersect(Rectangle.Inflate(area, Margin, Margin), SystemInformation.VirtualScreen);
            using var shot = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(shot))
                g.CopyFromScreen(source.Location, Point.Empty, source.Size);

            using var small = new Bitmap(Math.Max(1, source.Width / Shrink), Math.Max(1, source.Height / Shrink),
                                         PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(small))
                DrawScaled(g, shot, new Rectangle(Point.Empty, small.Size), InterpolationMode.HighQualityBilinear);
            Blur(small);

            image = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(image))
            {
                DrawScaled(g, small, new Rectangle(source.X - area.X, source.Y - area.Y, source.Width, source.Height),
                           InterpolationMode.HighQualityBicubic);
                using var brush = new SolidBrush(Color.FromArgb(TintAlpha, tint));
                g.FillRectangle(brush, 0, 0, area.Width, area.Height);
            }
            return new GlassBackdrop(area, image);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ExternalException or ArgumentException)
        {
            image?.Dispose();
            return null;
        }
    }

    /// <summary>Dibuja la parte que queda detras de una ventana ubicada en formLocation.</summary>
    public void Draw(Graphics g, Point formLocation) =>
        g.DrawImage(_image, new Rectangle(_area.X - formLocation.X, _area.Y - formLocation.Y, _area.Width, _area.Height));

    public void Dispose() => _image.Dispose();

    private static void DrawScaled(Graphics g, Bitmap src, Rectangle dest, InterpolationMode mode)
    {
        g.InterpolationMode = mode;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY); // sin esto los bordes se oscurecen
        g.DrawImage(src, dest, 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
    }

    private static void Blur(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        try
        {
            // A 32 bpp el stride es siempre w * 4.
            var a = new byte[w * h * 4];
            var b = new byte[a.Length];
            Marshal.Copy(data.Scan0, a, 0, a.Length);
            for (int i = 0; i < BlurPasses; i++)
            {
                BoxBlur(a, b, w, h, 4, w * 4); // horizontal
                BoxBlur(b, a, h, w, w * 4, 4); // vertical
            }
            Marshal.Copy(a, 0, data.Scan0, a.Length);
        }
        finally { bmp.UnlockBits(data); }
    }

    /// <summary>Promedia cada pixel con sus vecinos a lo largo de una linea; repite los bordes.</summary>
    private static void BoxBlur(byte[] src, byte[] dst, int length, int lines, int step, int lineStep)
    {
        const int size = 2 * BlurRadius + 1;
        for (int line = 0; line < lines; line++)
            for (int i = 0; i < length; i++)
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int k = -BlurRadius; k <= BlurRadius; k++)
                        sum += src[line * lineStep + Math.Clamp(i + k, 0, length - 1) * step + c];
                    dst[line * lineStep + i * step + c] = (byte)((sum + size / 2) / size);
                }
    }
}
