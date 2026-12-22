using HidSharp;
using HidSharp.Reports;

namespace ScyroxTray;

/// <summary>
/// Comunicacion con el Scyrox V8. Dos modos segun el PID:
///   wireless (dongle) = 0xF5F7 ; cableado/cargando = 0xF5F6.
/// Ambos exponen la misma interfaz de control (FF02/0x02, reportId 0x08, len 17).
/// Abre el dispositivo solo al enviar/leer y lo cierra enseguida.
/// </summary>
public static class ScyroxDevice
{
    public const int Vid = 0x3554;
    public const int PidDongle = 0xF5F7;
    public const int PidWired = 0xF5F6;
    public const byte ReportId = 0x08;

    /// <summary>Lista canonica ordenada de frecuencias soportadas (Hz).</summary>
    public static readonly int[] SupportedHz = { 125, 250, 500, 1000, 2000, 4000, 8000 };

    /// <summary>Limite de modo cableado: frecuencias &gt; este valor quedan deshabilitadas.</summary>
    public static readonly int WiredMaxHz = 1000;

    // Bytes EXACTOS del protocolo. No se generan ni modifican.
    private static readonly byte[] CmdPre =    // 0x03 DeviceOnLine / comando previo
        { 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x4A };

    // Comando 0x07 WriteFlashData por frecuencia. byte5/byte6 segun la formula del
    // web driver de scyrox.net (byte5 = Hz<=1000 ? 1000/Hz : Hz/2000*16 ; byte6 = 0x55-byte5).
    // Los valores van hardcodeados como constantes (no se generan en runtime) y se validan
    // contra el checksum en AssertChecksums().
    private static readonly Dictionary<int, byte[]> SetCommands = new()
    {
        [125]  = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x08, 0x4D, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
        [250]  = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x04, 0x51, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
        [500]  = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x02, 0x53, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
        [1000] = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x01, 0x54, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
        [2000] = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x10, 0x45, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
        [4000] = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x20, 0x35, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
        [8000] = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x40, 0x15, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
    };

    private static readonly byte[] Cmd04Battery =
        { 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x49 };
    private static readonly byte[] Cmd08Flash =
        { 0x08, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x43 };

    // Comando 0x01 (EncryptionData / handshake). Desafio FIJO propio (12-34-56-78);
    // scyrox.net manda 4 bytes aleatorios en esa posicion. Payload hardcodeado, validado
    // en AssertChecksums(): (0x08 + suma de los 16 bytes) & 0xFF == 0x55.
    private static readonly byte[] Cmd01Model =
        { 0x01, 0x00, 0x00, 0x00, 0x08, 0x12, 0x34, 0x56, 0x78, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x30 };

    // Tabla de modelos por par (cid, mid). cid siempre 0x3E; mid distingue el modelo.
    // Par ausente -> "Scyrox Mouse". Agregar un modelo = una linea mas aca.
    private static readonly Dictionary<(byte cid, byte mid), string> Models = new()
    {
        [(0x3E, 0x01)] = "Scyrox V8",
        [(0x3E, 0x02)] = "Scyrox V6",
    };
    public const string UnknownModel = "Scyrox Mouse";

    public enum Link { None, Wireless, Wired }
    public enum SendResult { Ok, NotFound, Asleep, SendFailed }

    public enum ModelStatus { Ok, NoResponse, BadChecksum, NotFound }

    // Raw = trama completa recibida (con reportId en [0]), o null si no hubo respuesta.
    // Cid/Mid/Type validos solo si Status == Ok. Name siempre resuelto
    // (modelo detectado, o UnknownModel si Status != Ok o el par es desconocido).
    public sealed record ModelInfo(
        ModelStatus Status, string Name, byte Cid, byte Mid, byte Type, byte[]? Raw);

    public enum SettingsStatus
    {
        Ok, NotFound, Asleep, NoResponse, BadData, SendFailed, NotConfirmed,
        NotWritable,     // modelo o fila sin escritura validada: no se escribio nada
        SleepReverted,   // fallo una direccion de Sleep y se restauro el valor anterior
        SleepPartial     // fallo una direccion de Sleep y no se pudo restaurar
    }

    // Settings solo si Status == Ok. Wrote: false si el valor ya estaba aplicado.
    public sealed record SettingsResult(SettingsStatus Status, MouseSettings? Settings = null, bool Wrote = false);

    // Modelos con escritura de DPI, LOD y Sleep validada, por (cid, mid). El V6 se agrega cuando se pruebe.
    private static readonly HashSet<(byte cid, byte mid)> SettingsWritable = new() { (0x3E, 0x01) };

    // Filas validadas tambien con cable (HidSend settings-all en un V8, 2026-12-22).
    private static readonly HashSet<SettingRow> WiredWritable =
        new() { SettingRow.Dpi, SettingRow.Lod, SettingRow.Sleep };

    public sealed record BatteryInfo(int Percent, bool Charging, bool Connected);

    /// <summary>Verifica el checksum de los bytes hardcodeados (assert al arrancar).</summary>
    public static void AssertChecksums()
    {
        Check(nameof(CmdPre), CmdPre);
        foreach (var hz in SupportedHz)
        {
            if (!SetCommands.TryGetValue(hz, out var cmd))
                throw new InvalidOperationException($"Falta el comando 0x07 para {hz} Hz en SetCommands.");
            Check($"Cmd{hz}", cmd);
        }
        Check(nameof(Cmd04Battery), Cmd04Battery);
        Check(nameof(Cmd08Flash), Cmd08Flash);
        Check(nameof(Cmd01Model), Cmd01Model);
        SettingsProtocol.AssertFrames();

        static void Check(string name, byte[] p)
        {
            if (p.Length != 16)
                throw new InvalidOperationException($"{name}: payload debe ser de 16 bytes.");
            int sum = ReportId;
            foreach (var b in p) sum += b;
            if ((sum & 0xFF) != 0x55)
                throw new InvalidOperationException(
                    $"{name}: checksum invalido ((reportId+suma)&0xFF=0x{(sum & 0xFF):X2}, esperado 0x55).");
            if (p[0] == 0x07 && SettingsProtocol.WriteDataError(p) is { } error)
                throw new InvalidOperationException($"{name}: {error}");
        }
    }

    /// <summary>Detecta el estado del enlace segun que interfaz de control esta presente.</summary>
    public static Link DetectLink()
    {
        if (FindTarget(PidDongle) != null) return Link.Wireless;
        if (FindTarget(PidWired) != null) return Link.Wired;
        return Link.None;
    }

    /// <summary>
    /// Cambia el polling rate: primero 0x03 (y verifica que el mouse este despierto,
    /// inBuf[6]==1), espera ~20 ms y envia 0x07. Si no esta despierto, no envia el 07.
    /// </summary>
    public static SendResult Set(int hz)
    {
        if (!SetCommands.TryGetValue(hz, out var main))
            throw new InvalidOperationException(
                $"Set({hz}): frecuencia no soportada. Validas: {string.Join(", ", SupportedHz)}.");
        var dev = FindActive(out _);
        if (dev == null) return SendResult.NotFound;

        try
        {
            using var stream = dev.Open();
            stream.WriteTimeout = 1000;
            stream.ReadTimeout = 300;

            int maxIn = dev.GetMaxInputReportLength();

            // 0x03 + verificacion de "despierto".
            WriteReport(stream, CmdPre);
            var r = TryRead(stream, maxIn);
            bool awake = r != null && r.Length > 6 && r[6] == 1;
            if (!awake) return SendResult.Asleep;

            Thread.Sleep(20);
            WriteReport(stream, main);
            TryRead(stream, maxIn); // respuesta, solo para drenar
            return SendResult.Ok;
        }
        catch
        {
            return SendResult.SendFailed;
        }
    }

    /// <summary>
    /// Funcion pura: decodifica una trama de respuesta al 0x01 (buffer con reportId en [0]).
    /// Longitud &lt; 17 o checksum ((0x08 + suma de raw[1..16]) &amp; 0xFF) != 0x55 -&gt; BadChecksum.
    /// cid/mid/type de raw[10]/[11]/[12]; el nombre sale de Models (par ausente -&gt; UnknownModel).
    /// Los indices 6-9 (valor calculado por el dispositivo) no se validan.
    /// </summary>
    public static ModelInfo ParseModel(byte[] raw)
    {
        if (raw == null || raw.Length < 17)
            return new ModelInfo(ModelStatus.BadChecksum, UnknownModel, 0, 0, 0, raw);

        int sum = 0;
        for (int i = 1; i <= 16; i++) sum += raw[i];
        if (((0x08 + sum) & 0xFF) != 0x55)
            return new ModelInfo(ModelStatus.BadChecksum, UnknownModel, 0, 0, 0, raw);

        byte cid = raw[10], mid = raw[11], type = raw[12];
        string name = Models.TryGetValue((cid, mid), out var m) ? m : UnknownModel;
        return new ModelInfo(ModelStatus.Ok, name, cid, mid, type, raw);
    }

    /// <summary>
    /// Consulta el modelo con el comando 0x01. Envia Cmd01Model y lee descartando las
    /// tramas cuyo indice 1 != 0x01 (respuestas de otros comandos), con timeout total
    /// acotado (max 1 s por intento). Sin interfaz -&gt; NotFound; sin trama 0x01 -&gt; NoResponse.
    /// </summary>
    public static ModelInfo QueryModel()
    {
        var dev = FindActive(out _);
        if (dev == null)
            return new ModelInfo(ModelStatus.NotFound, UnknownModel, 0, 0, 0, null);

        try
        {
            using var stream = dev.Open();
            stream.WriteTimeout = 1000;
            stream.ReadTimeout = 300;
            int maxIn = dev.GetMaxInputReportLength();

            return ReadModel(stream, maxIn);
        }
        catch
        {
            return new ModelInfo(ModelStatus.NoResponse, UnknownModel, 0, 0, 0, null);
        }
    }

    private static ModelInfo ReadModel(HidStream stream, int maxIn)
    {
        WriteReport(stream, Cmd01Model);

        var deadline = DateTime.UtcNow.AddMilliseconds(1000);
        while (DateTime.UtcNow < deadline)
        {
            var r = TryRead(stream, maxIn);
            if (r == null) break;              // timeout de lectura / sin datos
            if (r.Length > 1 && r[1] != 0x01) continue; // respuesta de otro comando
            return ParseModel(r);
        }
        return new ModelInfo(ModelStatus.NoResponse, UnknownModel, 0, 0, 0, null);
    }

    // ---- DPI, LOD y Sleep ----

    /// <summary>Indica si el modelo detectado tiene validada la escritura de DPI, LOD y Sleep.</summary>
    public static bool IsSettingsWritable(ModelInfo model) =>
        model.Status == ModelStatus.Ok && SettingsWritable.Contains((model.Cid, model.Mid));

    /// <summary>Indica si la fila se puede escribir con ese enlace.</summary>
    public static bool IsRowWritable(SettingRow row, Link link) =>
        link == Link.Wireless || (link == Link.Wired && WiredWritable.Contains(row));

    /// <summary>Lee DPI, LOD y Sleep. Corta en el primer fallo y espera como maximo 1 s por bloque.</summary>
    public static SettingsResult ReadSettings() =>
        WithAwakeDevice((stream, maxIn, _) => ReadAll(stream, maxIn));

    /// <summary>
    /// Aplica un DPI de la lista. Relee las etapas y la activa, y decide con
    /// SettingsProtocol.DpiWrite: activar otra etapa o sobrescribir la activa.
    /// </summary>
    public static SettingsResult SetDpi(int dpi) => Change(SettingRow.Dpi, (stream, maxIn, now) =>
    {
        if (SettingsProtocol.DpiWrite(now, dpi) is not { } write)
            return new SettingsResult(SettingsStatus.Ok, now);

        var status = WriteData(stream, maxIn, write.addr, write.data);
        if (status != SettingsStatus.Ok) return new SettingsResult(status);

        if (write.addr == SettingsProtocol.AddrActiveStage)
            return new SettingsResult(status, now with { ActiveStage = write.data[0] }, true);
        var stages = (byte[][])now.Stages.Clone();
        stages[now.ActiveStage] = write.data;
        return new SettingsResult(status, now with { Stages = stages }, true);
    });

    /// <summary>Aplica un LOD de la lista, en decimas de mm.</summary>
    public static SettingsResult SetLod(int tenths) => Change(SettingRow.Lod, (stream, maxIn, now) =>
    {
        byte value = SettingsProtocol.LodData[tenths];
        if (now.Lod == value) return new SettingsResult(SettingsStatus.Ok, now);

        var status = WriteData(stream, maxIn, SettingsProtocol.AddrLod, SettingsProtocol.Field(value));
        return status == SettingsStatus.Ok
            ? new SettingsResult(status, now with { Lod = value }, true)
            : new SettingsResult(status);
    });

    /// <summary>
    /// Aplica un Sleep de la lista, en minutos, en sus dos direcciones. Si alguna falla,
    /// intenta dejar las dos con su valor anterior.
    /// </summary>
    public static SettingsResult SetSleep(int minutes) => Change(SettingRow.Sleep, (stream, maxIn, now) =>
    {
        byte value = SettingsProtocol.SleepData[minutes];
        if (now.SleepA == value && now.SleepB == value) return new SettingsResult(SettingsStatus.Ok, now);

        var data = SettingsProtocol.Field(value);
        var status = WriteData(stream, maxIn, SettingsProtocol.AddrSleepA, data);
        if (status == SettingsStatus.Asleep) return new SettingsResult(status); // no se escribio nada
        if (status == SettingsStatus.Ok)
            status = WriteData(stream, maxIn, SettingsProtocol.AddrSleepB, data);
        if (status == SettingsStatus.Ok)
            return new SettingsResult(status, now with { SleepA = value, SleepB = value }, true);

        bool revertedA = EnsureData(stream, maxIn, SettingsProtocol.AddrSleepA, SettingsProtocol.Field(now.SleepA));
        bool revertedB = EnsureData(stream, maxIn, SettingsProtocol.AddrSleepB, SettingsProtocol.Field(now.SleepB));
        return new SettingsResult(revertedA && revertedB
            ? SettingsStatus.SleepReverted
            : SettingsStatus.SleepPartial);
    });

    /// <summary>
    /// Base de las escrituras: en la misma conexion comprueba el enlace y el modelo (el mouse
    /// pudo cambiar desde la ultima deteccion), relee todo y recien entonces llama a apply.
    /// </summary>
    private static SettingsResult Change(SettingRow row, Func<HidStream, int, MouseSettings, SettingsResult> apply) =>
        WithAwakeDevice((stream, maxIn, link) =>
        {
            if (!IsRowWritable(row, link)) return new SettingsResult(SettingsStatus.NotWritable);
            var model = ReadModel(stream, maxIn);
            if (model.Status != ModelStatus.Ok) return new SettingsResult(SettingsStatus.NoResponse);
            if (!IsSettingsWritable(model)) return new SettingsResult(SettingsStatus.NotWritable);

            var now = ReadAll(stream, maxIn);
            return now.Settings == null ? now : apply(stream, maxIn, now.Settings);
        });

    private static SettingsResult WithAwakeDevice(Func<HidStream, int, Link, SettingsResult> action)
    {
        var dev = FindActive(out var link);
        if (dev == null) return new SettingsResult(SettingsStatus.NotFound);
        try
        {
            using var stream = dev.Open();
            stream.WriteTimeout = 1000;
            stream.ReadTimeout = 300;
            int maxIn = dev.GetMaxInputReportLength();
            return IsAwake(stream, maxIn)
                ? action(stream, maxIn, link)
                : new SettingsResult(SettingsStatus.Asleep);
        }
        catch
        {
            return new SettingsResult(SettingsStatus.NoResponse); // los fallos al escribir los informa WriteData
        }
    }

    private static bool IsAwake(HidStream stream, int maxIn)
    {
        WriteReport(stream, CmdPre);
        var r = ReadMatching(stream, maxIn, 300, x => x.Length > 6 && x[1] == CmdPre[0]);
        return r != null && r[6] == 1;
    }

    private static SettingsResult ReadAll(HidStream stream, int maxIn)
    {
        var flash = new Dictionary<int, byte>();

        // El primer bloque trae la cantidad de etapas, que define cuantos mas hacen falta.
        var status = ReadInto(stream, maxIn, 0, SettingsProtocol.MaxData, flash);
        if (status != SettingsStatus.Ok) return new SettingsResult(status);
        if (!SettingsProtocol.TryStageCount(flash, out int count, out _))
            return new SettingsResult(SettingsStatus.BadData);

        foreach (int addr in SettingsProtocol.ReadBlocks(count).Skip(1))
        {
            status = ReadInto(stream, maxIn, addr, SettingsProtocol.MaxData, flash);
            if (status != SettingsStatus.Ok) return new SettingsResult(status);
        }

        var settings = SettingsProtocol.Decode(flash, out _);
        return settings == null
            ? new SettingsResult(SettingsStatus.BadData)
            : new SettingsResult(SettingsStatus.Ok, settings);
    }

    private static SettingsStatus ReadInto(HidStream stream, int maxIn, int addr, int len, Dictionary<int, byte> flash)
    {
        WriteReport(stream, SettingsProtocol.BuildRead(addr, len));
        var r = ReadMatching(stream, maxIn, 1000, x => x.Length > 4
            && x[1] == SettingsProtocol.CmdRead && ((x[3] << 8) | x[4]) == addr);
        if (r == null) return SettingsStatus.NoResponse;
        if (SettingsProtocol.ResponseError(r, addr, len) != null) return SettingsStatus.BadData;
        SettingsProtocol.AddResponse(flash, r);
        return SettingsStatus.Ok;
    }

    /// <summary>0x03 -> 0x07 -> relectura. Ok solo si el mouse devuelve lo que se escribio.</summary>
    private static SettingsStatus WriteData(HidStream stream, int maxIn, int addr, byte[] data)
    {
        try
        {
            if (!IsAwake(stream, maxIn)) return SettingsStatus.Asleep;
            Thread.Sleep(20);
            WriteReport(stream, SettingsProtocol.BuildWrite(addr, data));
            ReadMatching(stream, maxIn, 300, x => x.Length > 1 && x[1] == SettingsProtocol.CmdWrite); // drenar
            Thread.Sleep(20);
            return HasData(stream, maxIn, addr, data) ? SettingsStatus.Ok : SettingsStatus.NotConfirmed;
        }
        catch
        {
            return SettingsStatus.SendFailed;
        }
    }

    private static bool HasData(HidStream stream, int maxIn, int addr, byte[] data)
    {
        var flash = new Dictionary<int, byte>();
        if (ReadInto(stream, maxIn, addr, data.Length, flash) != SettingsStatus.Ok) return false;
        for (int i = 0; i < data.Length; i++)
            if (flash[addr + i] != data[i]) return false;
        return true;
    }

    /// <summary>Deja data en addr, sin escribir si ya esta. Devuelve si quedo confirmado.</summary>
    private static bool EnsureData(HidStream stream, int maxIn, int addr, byte[] data)
    {
        try
        {
            return HasData(stream, maxIn, addr, data)
                || WriteData(stream, maxIn, addr, data) == SettingsStatus.Ok;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Lee hasta que una trama cumpla match, descartando las demas, o hasta agotar el tiempo.</summary>
    private static byte[]? ReadMatching(HidStream stream, int maxIn, int timeoutMs, Func<byte[], bool> match)
    {
        int previous = stream.ReadTimeout;
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                int left = timeoutMs - (int)clock.ElapsedMilliseconds;
                if (left <= 0) return null;
                stream.ReadTimeout = left;
                var r = TryRead(stream, maxIn);
                if (r == null) return null;
                if (match(r)) return r;
            }
        }
        finally
        {
            stream.ReadTimeout = previous;
        }
    }

    /// <summary>Lee bateria (0x04) y estado de conexion (0x03). Charging = enlace cableado.</summary>
    public static BatteryInfo? QueryBattery()
    {
        var dev = FindActive(out var link);
        if (dev == null) return null;

        try
        {
            using var stream = dev.Open();
            stream.WriteTimeout = 1000;
            stream.ReadTimeout = 300;
            int maxIn = dev.GetMaxInputReportLength();

            WriteReport(stream, CmdPre);
            var r03 = TryRead(stream, maxIn);
            bool connected = r03 != null && r03.Length > 6 && r03[6] == 1;

            WriteReport(stream, Cmd04Battery);
            var r04 = TryRead(stream, maxIn);
            if (r04 == null || r04.Length < 10) return null;

            int mV = (r04[8] << 8) + r04[9];
            bool charging = link == Link.Wired;   // deteccion por aparicion del cableado
            int pct = BatteryPercent(mV, charging);
            return new BatteryInfo(pct, charging, connected);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Lee el modo real por flash (0x08). Decodifica las 7 frecuencias con
    /// Hz = byte5 &gt;= 16 ? byte5/16*2000 : 1000/byte5, validando byte6 == 0x55-byte5
    /// y Hz ∈ SupportedHz. Devuelve null ante cualquier mismatch (fallback al JSON).
    /// </summary>
    public static int? ReadFlashMode()
    {
        var dev = FindActive(out _);
        if (dev == null) return null;

        try
        {
            using var stream = dev.Open();
            stream.WriteTimeout = 1000;
            stream.ReadTimeout = 300;
            int maxIn = dev.GetMaxInputReportLength();

            WriteReport(stream, Cmd08Flash);
            var r = TryRead(stream, maxIn);
            if (r == null || r.Length < 8) return null;

            return DecodeFlashHz(r[6], r[7]);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Decodifica (byte5, byte6) de un ReadFlashData 0x08 a Hz. Devuelve null si
    /// byte6 != 0x55-byte5 o el Hz resultante no esta en SupportedHz.
    /// </summary>
    public static int? DecodeFlashHz(byte byte5, byte byte6)
    {
        if (byte5 == 0) return null;
        if (byte6 != (byte)(0x55 - byte5)) return null;
        int hz = byte5 >= 16 ? byte5 / 16 * 2000 : 1000 / byte5;
        return Array.IndexOf(SupportedHz, hz) >= 0 ? hz : (int?)null;
    }

    /// <summary>Conversion voltaje(mV) -> % (copia exacta del JS de scyrox.net).</summary>
    public static int BatteryPercent(int mV, bool charging)
    {
        int[] tabla = { 3050, 3420, 3480, 3540, 3600, 3660, 3720, 3760, 3800, 3840,
                        3880, 3920, 3940, 3960, 3980, 4000, 4020, 4040, 4060, 4080, 4110 };
        double pct;
        if (mV > 4110)
        {
            pct = charging ? 99 : 100;
        }
        else
        {
            int r = 0;
            while (r < tabla.Length && !(mV < tabla[r])) r++;
            if (r == 0)
            {
                pct = 0;
            }
            else
            {
                double paso = (tabla[r] - tabla[r - 1]) / 5.0;
                pct = (mV - tabla[r - 1]) / paso + (r - 1) * 5;
                if (pct == 0 || pct == 15) pct++;
            }
        }
        return (int)Math.Round(pct);
    }

    // ---- interno ----

    private static HidDevice? FindActive(out Link link)
    {
        var d = FindTarget(PidDongle);
        if (d != null) { link = Link.Wireless; return d; }
        var w = FindTarget(PidWired);
        if (w != null) { link = Link.Wired; return w; }
        link = Link.None;
        return null;
    }

    private static HidDevice? FindTarget(int pid)
    {
        foreach (var dev in DeviceList.Local.GetHidDevices(Vid, pid))
        {
            int maxOut;
            try { maxOut = dev.GetMaxOutputReportLength(); } catch { continue; }
            if (maxOut != 17) continue;
            try
            {
                var descriptor = new ReportDescriptor(dev.GetRawReportDescriptor());
                if (descriptor.OutputReports.Any(x => x.ReportID == ReportId))
                    return dev;
            }
            catch { }
        }
        return null;
    }

    private static void WriteReport(HidStream stream, byte[] payload)
    {
        var buf = new byte[17];
        buf[0] = ReportId;
        Array.Copy(payload, 0, buf, 1, 16);
        stream.Write(buf);
    }

    private static byte[]? TryRead(HidStream stream, int maxIn)
    {
        if (maxIn <= 0) return null;
        try
        {
            var buf = new byte[maxIn];
            int n = stream.Read(buf);
            if (n <= 0) return null;
            if (n != buf.Length) Array.Resize(ref buf, n);
            return buf;
        }
        catch
        {
            return null;
        }
    }
}
