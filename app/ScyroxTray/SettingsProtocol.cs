namespace ScyroxTray;

/// <summary>Filas del panel Settings que se guardan en la flash del mouse, aparte de Polling Rate.</summary>
public enum SettingRow { Dpi, Lod, Sleep }

/// <summary>
/// Valores crudos leidos del mouse, para poder restaurarlos exactos. Dpi, LodTenths y
/// SleepMin los traducen; son null si el valor no esta en la lista de opciones.
/// </summary>
public sealed record MouseSettings(
    int StageCount, int ActiveStage, byte[][] Stages, byte Lod, byte SleepA, byte SleepB)
{
    public int? Dpi => SettingsProtocol.DpiOf(Stages[ActiveStage]);
    public int? LodTenths => SettingsProtocol.LodOf(Lod);
    public int? SleepMin => SettingsProtocol.SleepOf(SleepA, SleepB);
}

/// <summary>
/// Protocolo de DPI, LOD y Sleep: direcciones, valores y armado de tramas. No accede al
/// dispositivo. Lo usan la app y tools/HidSend (que lo incluye como archivo enlazado), asi
/// los bytes que valida HidSend son los mismos que envia la app.
///
/// Payload de 16 bytes: [cmd, 0, dirAlta, dirBaja, longitud, datos (max. 10), checksum].
/// 0x08 lee y 0x07 escribe.
/// </summary>
public static class SettingsProtocol
{
    public const byte ReportId = 0x08;
    public const byte CmdWrite = 0x07, CmdRead = 0x08;
    public const int PayloadLength = 16;
    public const int MaxData = 10;

    public const int AddrStageCount = 2, AddrActiveStage = 4, AddrLod = 10;
    public const int AddrDpiBase = 12, DpiStride = 4;      // etapa n = 12 + 4n, n desde 0
    public const int AddrSleepA = 173, AddrSleepB = 183;   // siempre el mismo valor
    public const int MaxStages = 8;                        // limite de seguridad

    public static readonly Dictionary<int, byte[]> DpiData = new()   // clave: DPI
    {
        [400]  = new byte[] { 0x07, 0x07, 0x00, 0x47 },
        [800]  = new byte[] { 0x0F, 0x0F, 0x00, 0x37 },
        [1600] = new byte[] { 0x1F, 0x1F, 0x00, 0x17 },
        [3200] = new byte[] { 0x3F, 0x3F, 0x00, 0xD7 },
    };
    public static readonly Dictionary<int, byte> LodData =           // clave: decimas de mm
        new() { [7] = 3, [10] = 1, [20] = 2 };
    public static readonly Dictionary<int, byte> SleepData =         // clave: minutos
        new() { [1] = 6, [5] = 30, [10] = 60, [30] = 180 };

    /// <summary>Direccion del DPI de una etapa (desde 0).</summary>
    public static int DpiAddr(int stage)
    {
        if (stage < 0 || stage >= MaxStages)
            throw new ArgumentOutOfRangeException(nameof(stage), stage, $"La etapa debe estar entre 0 y {MaxStages - 1}.");
        return AddrDpiBase + DpiStride * stage;
    }

    /// <summary>Campo de un byte tal como se guarda en la flash: [valor, 0x55 - valor].</summary>
    public static byte[] Field(byte value) => new[] { value, (byte)(0x55 - value) };

    /// <summary>Payload que lee len bytes desde addr.</summary>
    public static byte[] BuildRead(int addr, int len) => Build(CmdRead, addr, len, Array.Empty<byte>());

    /// <summary>Payload que escribe data desde addr.</summary>
    public static byte[] BuildWrite(int addr, byte[] data)
    {
        var p = Build(CmdWrite, addr, data.Length, data);
        if (WriteDataError(p) is { } error)
            throw new ArgumentException($"Escritura en {addr}: {error}", nameof(data));
        return p;
    }

    private static byte[] Build(byte cmd, int addr, int len, byte[] data)
    {
        if (addr < 0 || addr > 0xFFFF)
            throw new ArgumentOutOfRangeException(nameof(addr), addr, "Direccion fuera de rango.");
        if (len < 1 || len > MaxData)
            throw new ArgumentOutOfRangeException(nameof(len), len, $"La longitud debe estar entre 1 y {MaxData}.");

        var p = new byte[PayloadLength];
        p[0] = cmd;
        p[2] = (byte)(addr >> 8);
        p[3] = (byte)addr;
        p[4] = (byte)len;
        data.CopyTo(p, 5);

        int sum = ReportId;
        foreach (var b in p) sum += b;
        p[^1] = (byte)(0x55 - sum); // (reportId + los 16 bytes) & 0xFF == 0x55
        return p;
    }

    /// <summary>
    /// Escritura necesaria para dejar un DPI de la lista, o null si la etapa activa ya lo tiene.
    /// Si otra etapa en uso lo tiene, activa la primera que coincida; si no, sobrescribe la
    /// etapa activa. Con overwrite (solo HidSend) siempre sobrescribe la etapa activa.
    /// </summary>
    public static (int addr, byte[] data)? DpiWrite(MouseSettings s, int dpi, bool overwrite = false)
    {
        var data = DpiData[dpi];
        if (!overwrite)
        {
            if (s.Dpi == dpi) return null;
            int stage = Array.FindIndex(s.Stages, x => DpiOf(x) == dpi);
            if (stage >= 0) return (AddrActiveStage, Field((byte)stage));
        }
        return (DpiAddr(s.ActiveStage), data);
    }

    /// <summary>
    /// Regla de los datos de una escritura 0x07: con 2 bytes, [valor, 0x55 - valor]; con 4
    /// (DPI de una etapa), suman 0x55. Devuelve el error, o null si es valida.
    /// </summary>
    public static string? WriteDataError(byte[] payload)
    {
        switch (payload[4])
        {
            case 2:
                byte expected = (byte)(0x55 - payload[5]);
                return payload[6] == expected ? null
                    : $"byte6 (0x{payload[6]:X2}) != 0x55-byte5 (0x{expected:X2}).";
            case 4:
                byte sum = (byte)(payload[5] + payload[6] + payload[7] + payload[8]);
                return sum == 0x55 ? null
                    : $"los 4 bytes de datos suman 0x{sum:X2}, esperado 0x55.";
            default:
                return $"longitud de escritura {payload[4]} no soportada (2 o 4).";
        }
    }

    // ---- lectura: validacion y decodificacion ----

    /// <summary>Bloques de 10 bytes que cubren todos los valores para esa cantidad de etapas.</summary>
    public static int[] ReadBlocks(int stageCount)
    {
        var blocks = new List<int> { 0, 10 };
        int end = DpiAddr(stageCount - 1) + DpiStride; // primera direccion despues de las etapas en uso
        for (int addr = 20; addr < end; addr += MaxData) blocks.Add(addr);
        blocks.Add(170);
        blocks.Add(180);
        return blocks.ToArray();
    }

    /// <summary>
    /// Valida la respuesta a BuildRead(addr, len). La trama incluye el reportId en [0]:
    /// comando en 1, direccion en 3 y 4, longitud en 5, datos desde 6 y checksum en 16.
    /// Devuelve la regla que fallo, o null si es valida.
    /// </summary>
    public static string? ResponseError(byte[]? raw, int addr, int len)
    {
        if (raw == null) return "sin respuesta.";
        if (raw.Length < PayloadLength + 1)
            return $"trama de {raw.Length} bytes, esperados {PayloadLength + 1}.";

        int sum = 0;
        for (int i = 0; i <= PayloadLength; i++) sum += raw[i];
        if ((sum & 0xFF) != 0x55)
            return $"checksum: la trama suma 0x{sum & 0xFF:X2}, esperado 0x55.";
        if (raw[0] != ReportId)
            return $"reportId 0x{raw[0]:X2}, esperado 0x{ReportId:X2}.";
        if (raw[1] != CmdRead)
            return $"comando 0x{raw[1]:X2}, esperado 0x{CmdRead:X2}.";
        int gotAddr = (raw[3] << 8) | raw[4];
        if (gotAddr != addr) return $"direccion {gotAddr}, esperada {addr}.";
        if (raw[5] != len) return $"longitud {raw[5]}, esperada {len}.";
        return null;
    }

    /// <summary>Copia los datos de una respuesta ya validada a la imagen de la flash (direccion -> byte).</summary>
    public static void AddResponse(IDictionary<int, byte> flash, byte[] raw)
    {
        int addr = (raw[3] << 8) | raw[4];
        for (int i = 0; i < raw[5]; i++) flash[addr + i] = raw[6 + i];
    }

    /// <summary>Lee un campo [valor, 0x55 - valor].</summary>
    public static bool TryField(IReadOnlyDictionary<int, byte> flash, int addr, string name,
        out byte value, out string? error)
    {
        error = null;
        if (!flash.TryGetValue(addr, out value) || !flash.TryGetValue(addr + 1, out byte check))
            error = $"{name} ({addr}): no se leyo.";
        else if (check != (byte)(0x55 - value))
            error = $"{name} ({addr}): 0x{value:X2} va con 0x{check:X2}, esperado 0x{(byte)(0x55 - value):X2}.";
        return error == null;
    }

    /// <summary>Lee la cantidad de etapas en uso (1 a MaxStages).</summary>
    public static bool TryStageCount(IReadOnlyDictionary<int, byte> flash, out int count, out string? error)
    {
        bool ok = TryField(flash, AddrStageCount, "Cantidad de etapas", out byte value, out error);
        count = value;
        if (ok && (count < 1 || count > MaxStages))
            error = $"Cantidad de etapas ({AddrStageCount}): {count}, esperado entre 1 y {MaxStages}.";
        return error == null;
    }

    /// <summary>Lee los 4 bytes de DPI de una etapa, que deben sumar 0x55.</summary>
    public static bool TryStage(IReadOnlyDictionary<int, byte> flash, int stage,
        out byte[] data, out string? error)
    {
        int addr = DpiAddr(stage);
        error = null;
        data = new byte[DpiStride];
        byte sum = 0;
        for (int i = 0; i < DpiStride; i++)
        {
            if (!flash.TryGetValue(addr + i, out data[i]))
            {
                error = $"DPI de la etapa {stage} ({addr}): no se leyo.";
                return false;
            }
            sum += data[i];
        }
        if (sum != 0x55)
            error = $"DPI de la etapa {stage} ({addr}): {BitConverter.ToString(data)} suma 0x{sum:X2}, esperado 0x55.";
        return error == null;
    }

    /// <summary>
    /// Arma MouseSettings desde la imagen de la flash. Devuelve null, y la regla que fallo
    /// en error, si falta algun valor o no es valido.
    /// </summary>
    public static MouseSettings? Decode(IReadOnlyDictionary<int, byte> flash, out string? error)
    {
        if (!TryStageCount(flash, out int count, out error)) return null;
        if (!TryField(flash, AddrActiveStage, "Etapa activa", out byte active, out error)) return null;
        if (active >= count)
        {
            error = $"Etapa activa ({AddrActiveStage}): {active} no esta en uso (hay {count}, desde 0).";
            return null;
        }

        var stages = new byte[count][];
        for (int i = 0; i < count; i++)
            if (!TryStage(flash, i, out stages[i], out error)) return null;

        if (!TryField(flash, AddrLod, "LOD", out byte lod, out error)) return null;
        if (!TryField(flash, AddrSleepA, "Sleep", out byte sleepA, out error)) return null;
        if (!TryField(flash, AddrSleepB, "Sleep", out byte sleepB, out error)) return null;
        return new MouseSettings(count, active, stages, lod, sleepA, sleepB);
    }

    /// <summary>DPI de los 4 bytes de una etapa, o null si no esta en la lista.</summary>
    public static int? DpiOf(byte[] stage)
    {
        foreach (var (dpi, data) in DpiData)
            if (data.AsSpan().SequenceEqual(stage)) return dpi;
        return null;
    }

    /// <summary>LOD en decimas de mm, o null si no esta en la lista.</summary>
    public static int? LodOf(byte value) => KeyOf(LodData, value);

    /// <summary>Sleep en minutos, o null si no esta en la lista o las dos direcciones difieren.</summary>
    public static int? SleepOf(byte a, byte b) => a == b ? KeyOf(SleepData, a) : null;

    private static int? KeyOf(Dictionary<int, byte> table, byte value)
    {
        foreach (var (key, v) in table)
            if (v == value) return key;
        return null;
    }

    /// <summary>
    /// Verifica al arrancar que las tramas armadas coincidan byte a byte con las de
    /// referencia, y que todos los valores de las tablas armen una escritura valida.
    /// </summary>
    public static void AssertFrames()
    {
        // Escrituras: la de LOD es un ejemplo real; las demas estan calculadas.
        Check("LOD 1 mm", BuildWrite(AddrLod, Field(LodData[10])),
            "07-00-00-0A-02-01-54-00-00-00-00-00-00-00-00-E5");
        Check("Activar etapa 1", BuildWrite(AddrActiveStage, Field(1)),
            "07-00-00-04-02-01-54-00-00-00-00-00-00-00-00-EB");
        Check("1600 DPI en etapa 2", BuildWrite(DpiAddr(2), DpiData[1600]),
            "07-00-00-14-04-1F-1F-00-17-00-00-00-00-00-00-D9");
        Check("Sleep 1 min en 173", BuildWrite(AddrSleepA, Field(SleepData[1])),
            "07-00-00-AD-02-06-4F-00-00-00-00-00-00-00-00-42");

        // Lecturas: capturas reales de un V6.
        Check("Lectura desde 0", BuildRead(0, MaxData),
            "08-00-00-00-0A-00-00-00-00-00-00-00-00-00-00-3B");
        Check("Lectura desde 10", BuildRead(10, MaxData),
            "08-00-00-0A-0A-00-00-00-00-00-00-00-00-00-00-31");
        Check("Lectura desde 170", BuildRead(170, MaxData),
            "08-00-00-AA-0A-00-00-00-00-00-00-00-00-00-00-91");

        // BuildWrite lanza una excepcion si los datos no cumplen su regla.
        foreach (var data in DpiData.Values) BuildWrite(DpiAddr(0), data);
        foreach (var v in LodData.Values) BuildWrite(AddrLod, Field(v));
        foreach (var v in SleepData.Values)
        {
            BuildWrite(AddrSleepA, Field(v));
            BuildWrite(AddrSleepB, Field(v));
        }

        static void Check(string name, byte[] built, string expected)
        {
            string actual = BitConverter.ToString(built);
            if (actual != expected)
                throw new InvalidOperationException($"{name}: trama armada {actual}, esperada {expected}.");
        }
    }
}
