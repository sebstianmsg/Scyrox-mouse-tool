using Microsoft.Win32;

namespace ScyroxTray;

/// <summary>Paleta del menú, según el diseño de referencia (claro/oscuro).</summary>
public sealed class Theme
{
    public Color CardBg;
    public Color Border;
    public Color Text;
    public Color Muted;
    public Color PillBg;
    public Color Hover;
    public Color BattColor;
    public Color ThumbGreen;   // 500 Hz
    public Color ThumbBlue;    // 4000 Hz
    public Color IcoBgActive;
    public Color IcoColorActive;
    public Color Badge;
    public Color ChargeCircle;   // fondo del rayo de carga
    public static readonly Color BoltFill = Hex("#FACC15");
    public static readonly Color BoltStroke = Hex("#1B1B1B");

    public static Theme Current()
    {
        bool dark = IsSystemDark();
        return dark
            ? new Theme
            {
                CardBg = Hex("#2B2B2B"),
                Border = Hex("#3D3D3D"),
                Text = Hex("#F3F3F3"),
                Muted = Hex("#C8C8C8"),
                PillBg = Hex("#3A3A3A"),
                Hover = Hex("#383838"),
                BattColor = Hex("#22C55E"),
                ThumbGreen = Hex("#15803D"),
                ThumbBlue = Hex("#2563EB"),
                IcoBgActive = Hex("#1F3A2A"),
                IcoColorActive = Hex("#4ADE80"),
                Badge = Hex("#22C55E"),
                ChargeCircle = Color.FromArgb(56, 250, 204, 21), // rgba(250,204,21,0.22)
            }
            : new Theme
            {
                CardBg = Hex("#FFFFFF"),
                Border = Hex("#E3E3E3"),
                Text = Hex("#1B1B1B"),
                Muted = Hex("#5C5C5C"),
                PillBg = Hex("#EDEDED"),
                Hover = Hex("#F2F2F2"),
                BattColor = Hex("#16A34A"),
                ThumbGreen = Hex("#15803D"),
                ThumbBlue = Hex("#2563EB"),
                IcoBgActive = Hex("#DCFCE7"),
                IcoColorActive = Hex("#15803D"),
                Badge = Hex("#15803D"),
                ChargeCircle = Hex("#FEF9C3"),
            };
    }

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
            var v = key?.GetValue("AppsUseLightTheme");
            if (v is int i) return i == 0;
        }
        catch { }
        return false;
    }

    public static Color Hex(string h)
    {
        h = h.TrimStart('#');
        return Color.FromArgb(
            Convert.ToInt32(h.Substring(0, 2), 16),
            Convert.ToInt32(h.Substring(2, 2), 16),
            Convert.ToInt32(h.Substring(4, 2), 16));
    }
}
