using System.Reflection;
using System.Runtime.InteropServices;

namespace ScyroxTray;

/// <summary>Carga el icono Scyrox embebido (icon_scyrox.png) y lo convierte a Icon para la bandeja.</summary>
public static class IconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly Lazy<Bitmap> Source = new(() =>
    {
        var asm = Assembly.GetExecutingAssembly();
        // El nombre del recurso embebido es "<RootNamespace>.icon_scyrox.png".
        string name = asm.GetManifestResourceNames()
            .First(n => n.EndsWith("icon_scyrox.png", StringComparison.OrdinalIgnoreCase));
        using var s = asm.GetManifestResourceStream(name)!;
        return new Bitmap(s);
    });

    /// <summary>
    /// Crea el icono de la bandeja (logo V8). Si charging, superpone el rayo de carga
    /// en la esquina inferior derecha.
    /// </summary>
    public static Icon Create(bool charging, Color chargeCircle)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            g.DrawImage(Source.Value, new Rectangle(0, 0, 32, 32));

            if (charging)
            {
                // rayo ~14px en la esquina inferior derecha
                var st = g.Save();
                float size = 15f;
                g.TranslateTransform(32 - size, 32 - size);
                g.ScaleTransform(size / 24f, size / 24f);
                ChargeIcon.Draw(g, chargeCircle);
                g.Restore(st);
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var tmp = Icon.FromHandle(hIcon);
                return (Icon)tmp.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
    }
}
