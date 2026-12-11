using System.Text.Json;

namespace ScyroxTray;

/// <summary>Guarda la ultima eleccion en un JSON junto al exe.</summary>
public class Settings
{
    public int LastHz { get; set; } = 500;

    private static string FilePath
    {
        get
        {
            string dir = Path.GetDirectoryName(Environment.ProcessPath)
                         ?? AppContext.BaseDirectory;
            return Path.Combine(dir, "scyroxtray.json");
        }
    }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
                if (s != null && (s.LastHz == 500 || s.LastHz == 4000))
                    return s;
            }
        }
        catch { }
        return new Settings();
    }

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
