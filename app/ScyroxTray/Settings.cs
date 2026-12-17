using System.Text.Json;

namespace ScyroxTray;

/// <summary>
/// Preferencia persistida en un JSON junto al exe: el par elegido (Low/High) y cual
/// de los dos esta aplicado (Active). Invariantes: Low &lt; High, ambos ∈ SupportedHz,
/// Active ∈ {Low, High}. Lee tolerante el formato viejo (LastHz) y lo migra.
/// </summary>
public class Settings
{
    public int Low { get; set; } = 500;
    public int High { get; set; } = 4000;
    public int Active { get; set; } = 500;

    private const int DefaultLow = 500;
    private const int DefaultHigh = 4000;
    private const int DefaultActive = 500;

    private static string FilePath
    {
        get
        {
            string dir = Path.GetDirectoryName(Environment.ProcessPath)
                         ?? AppContext.BaseDirectory;
            return Path.Combine(dir, "scyroxtray.json");
        }
    }

    // DTO tolerante: campos nuevos + campo legado (LastHz), todos opcionales.
    private sealed class Raw
    {
        public int? Low { get; set; }
        public int? High { get; set; }
        public int? Active { get; set; }
        public int? LastHz { get; set; }
    }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var raw = JsonSerializer.Deserialize<Raw>(File.ReadAllText(FilePath));
                if (raw != null)
                    return FromRaw(raw);
            }
        }
        catch { }
        return new Settings();
    }

    /// <summary>Convierte el JSON crudo a Settings valido, migrando y validando invariantes.</summary>
    private static Settings FromRaw(Raw raw)
    {
        int? low = raw.Low, high = raw.High, active = raw.Active;

        // Migracion del formato viejo: { "LastHz": X } -> par 500/4000, Active = LastHz.
        if (low == null && high == null && raw.LastHz != null)
        {
            low = DefaultLow;
            high = DefaultHigh;
            active = raw.LastHz;
        }

        // Validacion de invariantes; ante cualquier inconsistencia, default.
        if (low is int l && high is int h && active is int a &&
            IsSupported(l) && IsSupported(h) && l < h && (a == l || a == h))
        {
            return new Settings { Low = l, High = h, Active = a };
        }

        return new Settings();
    }

    private static bool IsSupported(int hz) => Array.IndexOf(ScyroxDevice.SupportedHz, hz) >= 0;

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
