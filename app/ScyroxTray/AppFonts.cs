using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace ScyroxTray;

/// <summary>
/// Inter incluida en el exe (licencia en Fonts/OFL.txt): no hace falta tenerla instalada.
/// Si no se puede cargar, se usa Segoe UI.
/// </summary>
public static class AppFonts
{
    // Estaticas: las familias dejan de ser validas si se libera su coleccion.
    private static readonly PrivateFontCollection RegularFont = new();
    private static readonly PrivateFontCollection SemiBoldFont = new();
    private static readonly FontFamily? RegularFamily = Load(RegularFont, "Inter-Regular.ttf");
    private static readonly FontFamily? SemiBoldFamily = Load(SemiBoldFont, "Inter-SemiBold.ttf");

    public static Font Regular(float px) => Create(RegularFamily, px, FontStyle.Regular);

    /// <summary>SemiBold es una familia propia: va en estilo Regular para no engrosarla dos veces.</summary>
    public static Font SemiBold(float px) => Create(SemiBoldFamily, px, FontStyle.Bold);

    private static Font Create(FontFamily? family, float px, FontStyle fallbackStyle) => family != null
        ? new Font(family, px, FontStyle.Regular, GraphicsUnit.Pixel)
        : new Font("Segoe UI", px, fallbackStyle, GraphicsUnit.Pixel);

    private static FontFamily? Load(PrivateFontCollection fonts, string resource)
    {
        try
        {
            using var stream = typeof(AppFonts).Assembly.GetManifestResourceStream(resource);
            if (stream == null) return null;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);

            // No se libera: GDI+ usa esta memoria mientras exista la fuente.
            var memory = Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            fonts.AddMemoryFont(memory, bytes.Length);
            return fonts.Families.FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or ExternalException or ArgumentException)
        {
            return null;
        }
    }
}
