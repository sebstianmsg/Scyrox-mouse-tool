using System.Text.Json;
using HidSharp;
using HidSharp.Reports;
using ScyroxTray;

// Envia la secuencia de polling rate al dongle Scyrox V8.
// Paso 2: enviar 4000 Hz, esperar confirmacion, luego 500 Hz.
const int Vid = 0x3554;
const int PidDongle = 0xF5F7;   // wireless
const int PidWired = 0xF5F6;    // cableado/cargando
const byte ReportId = 0x08;
const int WiredMaxHz = 1000;

// Comando previo (siempre igual) - 16 bytes de payload.
byte[] cmdPre = { 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x4A };
byte[] cmd4000 = { 0x07, 0x00, 0x00, 0x00, 0x02, 0x20, 0x35, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF };
byte[] cmd500 = { 0x07, 0x00, 0x00, 0x00, 0x02, 0x02, 0x53, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF };

// Lista canonica + comandos 0x07 por frecuencia (byte5 = Hz<=1000 ? 1000/Hz : Hz/2000*16 ; byte6 = 0x55-byte5).
int[] supportedHz = { 125, 250, 500, 1000, 2000, 4000, 8000 };
var setCommands = new Dictionary<int, byte[]>
{
    [125]  = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x08, 0x4D, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
    [250]  = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x04, 0x51, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
    [500]  = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x02, 0x53, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
    [1000] = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x01, 0x54, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
    [2000] = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x10, 0x45, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
    [4000] = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x20, 0x35, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
    [8000] = new byte[] { 0x07, 0x00, 0x00, 0x00, 0x02, 0x40, 0x15, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF },
};

// Comandos nuevos (protocolo del JS de scyrox.net).
byte[] cmd03Online = cmdPre; // DeviceOnLine == comando previo (03 ... 4A)
byte[] cmd04Battery = { 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x49 };
byte[] cmd08Flash = { 0x08, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x43 };

// Comando 0x01 (EncryptionData / handshake). Desafio FIJO propio (12-34-56-78).
byte[] cmd01Model = { 0x01, 0x00, 0x00, 0x00, 0x08, 0x12, 0x34, 0x56, 0x78, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x30 };

// Tabla de modelos por par (cid, mid). cid siempre 0x3E; par ausente -> UnknownModel.
const string UnknownModel = "Scyrox Mouse";
var models = new Dictionary<(byte cid, byte mid), string>
{
    [(0x3E, 0x01)] = "Scyrox V8",
    [(0x3E, 0x02)] = "Scyrox V6",
};

// --- Verificacion de checksum de los bytes hardcodeados (assert al arrancar) ---
VerifyChecksum("cmdPre", cmdPre);
foreach (var hz in supportedHz) VerifyChecksum($"cmd{hz}", setCommands[hz]);
VerifyChecksum("cmd04Battery", cmd04Battery);
VerifyChecksum("cmd08Flash", cmd08Flash);
VerifyChecksum("cmd01Model", cmd01Model);
SettingsProtocol.AssertFrames(); // tramas de DPI, LOD y Sleep
Console.WriteLine("Checksums OK (reportId + suma de 16 bytes) & 0xFF == 0x55.");

// --- Autotest de ParseModel contra las 5 tramas de prueba (falla si alguna no coincide) ---
RunModelSelfTest();
// --- Autotest de la lectura de DPI, LOD y Sleep contra capturas reales de un V6 ---
RunSettingsSelfTest();
Console.WriteLine();

// --- Encontrar la interfaz correcta (dongle wireless primero, luego cableado) ---
bool isWired = false;
HidDevice? target = FindTarget(PidDongle);
if (target == null)
{
    target = FindTarget(PidWired);
    isWired = target != null;
}

if (target == null)
{
    Console.WriteLine("Dongle no encontrado (no hay interfaz con MaxOutput=17 y reportId 0x08).");
    Console.WriteLine("¿Dongle conectado? ¿Mouse encendido?");
    return 1;
}

Console.WriteLine($"Interfaz objetivo: {target.DevicePath}");
Console.WriteLine($"Enlace: {(isWired ? "cableado (PID 0xF5F6, max 1000 Hz)" : "wireless (PID 0xF5F7)")}");
Console.WriteLine();

// Modo: "<hz>" (uno de los 7), "all" (recorre los 7 y restaura), "4000"/"500",
// "status", "diag", "model", "settings" (lee DPI, LOD y Sleep sin escribir),
// "dpi <valor> [--overwrite]", "lod <mm>", "sleep <min>" (respaldan, escriben y releen),
// "settings-all" (prueba todas las opciones y restaura los valores iniciales),
// "restore" (vuelve DPI, LOD y Sleep a los valores del respaldo), o sin
// argumento = 4000+500 con pausa. Un modo desconocido no envia nada.
string mode = args.Length > 0 ? args[0] : "both";

if (mode == "model")
{
    // Envia el 0x01, lee descartando tramas con [1] != 0x01, e interpreta el modelo.
    // NO escribe nada en la configuracion del mouse.
    Console.WriteLine(">>> 0x01 Modelo");
    byte[]? raw = null;
    try
    {
        using var stream = target.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 300;
        int maxIn = target.GetMaxInputReportLength();

        raw = ReadModelFrame(stream, maxIn);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    fallo: {ex.Message}");
        return 1;
    }

    if (raw == null)
    {
        Console.WriteLine("    sin respuesta (no llego una trama 0x01 dentro de 1 s).");
        return 1;
    }

    Console.WriteLine($"    trama: {BitConverter.ToString(raw)}");
    var info = ParseModelLocal(raw);
    if (info.status == "BadChecksum")
    {
        Console.WriteLine("    checksum invalido (longitud < 17 o (0x08 + suma raw[1..16]) & 0xFF != 0x55).");
        return 1;
    }

    Console.WriteLine($"    cid  (raw[10]) = 0x{info.cid:X2}");
    Console.WriteLine($"    mid  (raw[11]) = 0x{info.mid:X2}");
    Console.WriteLine($"    type (raw[12]) = 0x{info.type:X2}");
    Console.WriteLine($"    modelo = {info.name}");
    return 0;
}

if (mode == "settings") return ShowSettings(target);
if (mode == "restore") return Restore(target);
if (mode == "settings-all") return SettingsAll(target);
if (mode is "dpi" or "lod" or "sleep")
{
    if (ParseSetting(args) is not { } req) return 1; // no se envio nada
    return WriteSetting(target, req.row, req.value, req.overwrite);
}

if (mode == "diag")
{
    try
    {
        using var stream = target.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 400;
        int maxIn = target.GetMaxInputReportLength();

        // --- 0x03 DeviceOnLine ---
        Console.WriteLine(">>> 0x03 DeviceOnLine");
        var r03 = SendRead(stream, cmd03Online, maxIn);
        if (r03 != null)
        {
            Console.WriteLine($"    resp: {BitConverter.ToString(r03)}");
            Console.WriteLine($"    conectado (inBuf[6]) = {r03[6]}  -> {(r03[6] == 1 ? "SI" : "NO")}");
            Console.WriteLine($"    direccion mouse (inBuf[7..9]) = {r03[7]:X2} {r03[8]:X2} {r03[9]:X2}");
        }

        // --- 0x04 BatteryLevel ---
        Console.WriteLine();
        Console.WriteLine(">>> 0x04 BatteryLevel");
        var r04 = SendRead(stream, cmd04Battery, maxIn);
        if (r04 != null)
        {
            Console.WriteLine($"    resp: {BitConverter.ToString(r04)}");
            int charging = r04[7];
            int mV = (r04[8] << 8) + r04[9];
            int pct = BatteryPercent(mV, charging == 1);
            Console.WriteLine($"    cargando (inBuf[7]) = {charging}  -> {(charging == 1 ? "SI (rayito)" : "NO")}");
            Console.WriteLine($"    voltaje = {mV} mV");
            Console.WriteLine($"    bateria = {pct}%");
        }

        // --- 0x08 ReadFlashData (probable) ---
        Console.WriteLine();
        Console.WriteLine(">>> 0x08 ReadFlashData (verificar)");
        var r08 = SendRead(stream, cmd08Flash, maxIn);
        if (r08 != null)
        {
            Console.WriteLine($"    resp: {BitConverter.ToString(r08)}");
            Console.WriteLine($"    bytes polling (inBuf[6],inBuf[7]) = {r08[6]:X2} {r08[7]:X2}");
            string hz = (r08[6], r08[7]) switch
            {
                (0x20, 0x35) => "4000 Hz",
                (0x02, 0x53) => "500 Hz",
                _ => "(no coincide; NO usar 0x08 para leer el modo)"
            };
            Console.WriteLine($"    -> {hz}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    fallo: {ex.Message}");
    }
    return 0;
}

if (mode == "status")
{
    // Envia solo el comando previo (03) y lee la respuesta, mostrando cada byte.
    Console.WriteLine(">>> Consultando estado (comando 03)...");
    try
    {
        using var stream = target.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 500;

        WriteReport(stream, cmdPre);

        int maxIn = target.GetMaxInputReportLength();
        var inBuf = new byte[maxIn];
        int n = stream.Read(inBuf);
        Console.WriteLine($"    respuesta ({n} bytes): {BitConverter.ToString(inBuf, 0, n)}");
        Console.WriteLine();
        Console.WriteLine("    Byte  Hex   Dec");
        for (int i = 0; i < n; i++)
            Console.WriteLine($"    [{i,2}]  0x{inBuf[i]:X2}  {inBuf[i],3}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    fallo: {ex.Message}");
    }
    Console.WriteLine();
    Console.WriteLine("Compara estos valores con el % de bateria que muestra scyrox.net AHORA.");
    return 0;
}

if (mode == "all")
{
    // Guarda la frecuencia inicial para restaurarla al final.
    int? initial = ReadFlash(target, cmd08Flash);
    Console.WriteLine($">>> Frecuencia inicial leida (0x08): {(initial.HasValue ? initial + " Hz" : "(desconocida)")}");
    Console.WriteLine();
    Console.WriteLine("  Hz    esperado(b5/b6)  leido(b5/b6)   resultado");
    Console.WriteLine("  ----  ---------------  -------------  ---------");

    bool allOk = true;
    foreach (var hz in supportedHz)
    {
        if (isWired && hz > WiredMaxHz)
        {
            Console.WriteLine($"  {hz,-4}  {ExpBytes(setCommands[hz]),-15}  (omitido)      SKIP (cableado > {WiredMaxHz} Hz)");
            continue;
        }
        var row = SetAndCheck(target, hz, setCommands[hz], cmdPre, cmd08Flash);
        Console.WriteLine($"  {hz,-4}  {ExpBytes(setCommands[hz]),-15}  {row.read,-13}  {(row.ok ? "OK" : "FAIL")}");
        if (!row.ok) allOk = false;
    }

    // Restaurar la frecuencia inicial.
    if (initial.HasValue && setCommands.ContainsKey(initial.Value) &&
        !(isWired && initial.Value > WiredMaxHz))
    {
        Console.WriteLine();
        Console.WriteLine($">>> Restaurando frecuencia inicial: {initial} Hz");
        SendSequence(target, cmdPre, setCommands[initial.Value]);
    }

    Console.WriteLine();
    Console.WriteLine(allOk ? "TODAS OK." : "HUBO FAILs — revisar antes de usar en la app.");
    return allOk ? 0 : 2;
}

if (int.TryParse(mode, out int reqHz))
{
    if (!setCommands.ContainsKey(reqHz))
    {
        Console.WriteLine($"Frecuencia {reqHz} no soportada. Validas: {string.Join(", ", supportedHz)}.");
        return 1;
    }
    if (isWired && reqHz > WiredMaxHz)
    {
        Console.WriteLine($"> {WiredMaxHz} Hz solo en wireless. En cableado no se puede setear {reqHz} Hz. No se envio nada.");
        return 1;
    }

    Console.WriteLine($">>> Enviando {reqHz} Hz...");
    var res = SetAndCheck(target, reqHz, setCommands[reqHz], cmdPre, cmd08Flash);
    Console.WriteLine($"    esperado (byte5/byte6): {ExpBytes(setCommands[reqHz])}");
    Console.WriteLine($"    leido    (byte5/byte6): {res.read}");
    Console.WriteLine(res.ok ? "OK — scyrox.net deberia mostrar " + reqHz + " Hz." : "FAIL — el 0x08 no confirmo el valor.");
    return res.ok ? 0 : 2;
}

if (mode == "4000")
{
    Console.WriteLine(">>> Enviando 4000 Hz...");
    if (!SendSequence(target, cmdPre, cmd4000)) return 2;
    Console.WriteLine("Listo. Verifica en scyrox.net que quedo en 4000 Hz.");
}
else if (mode == "500")
{
    Console.WriteLine(">>> Enviando 500 Hz...");
    if (!SendSequence(target, cmdPre, cmd500)) return 2;
    Console.WriteLine("Listo. Verifica en scyrox.net que quedo en 500 Hz.");
}
else if (mode != "both")
{
    Console.WriteLine($"Modo desconocido: \"{mode}\". No se envio nada.");
    Console.WriteLine($"Validos: {string.Join(", ", supportedHz)}, all, status, diag, model, settings, dpi, lod, sleep, settings-all, restore.");
    return 1;
}
else
{
    Console.WriteLine(">>> Enviando 4000 Hz...");
    if (!SendSequence(target, cmdPre, cmd4000)) return 2;
    Console.WriteLine("Verifica en scyrox.net que quedo en 4000 Hz, luego presiona ENTER para enviar 500 Hz...");
    Console.ReadLine();

    Console.WriteLine(">>> Enviando 500 Hz...");
    if (!SendSequence(target, cmdPre, cmd500)) return 2;
    Console.WriteLine("Listo. Verifica en scyrox.net que quedo en 500 Hz.");
}
return 0;


// ---------------- helpers ----------------

void VerifyChecksum(string name, byte[] payload)
{
    if (payload.Length != 16)
        throw new Exception($"{name}: payload debe ser de 16 bytes, es {payload.Length}.");

    int sum = ReportId;
    foreach (var b in payload) sum += b;
    int low = sum & 0xFF;
    if (low != 0x55)
        throw new Exception($"{name}: checksum invalido. (reportId+suma)&0xFF=0x{low:X2}, esperado 0x55.");

    // Validacion estructural extra solo para el comando 07.
    if (payload[0] == 0x07 && SettingsProtocol.WriteDataError(payload) is { } error)
        throw new Exception($"{name}: {error}");
}

// Funcion pura: decodifica una trama 0x01 (buffer con reportId en [0]).
// Longitud < 17 o checksum != 0x55 -> status "BadChecksum". Indices 6-9 no se validan.
(string status, string name, byte cid, byte mid, byte type) ParseModelLocal(byte[] raw)
{
    if (raw == null || raw.Length < 17)
        return ("BadChecksum", UnknownModel, 0, 0, 0);

    int sum = 0;
    for (int i = 1; i <= 16; i++) sum += raw[i];
    if (((0x08 + sum) & 0xFF) != 0x55)
        return ("BadChecksum", UnknownModel, 0, 0, 0);

    byte cid = raw[10], mid = raw[11], type = raw[12];
    string name = models.TryGetValue((cid, mid), out var m) ? m : UnknownModel;
    return ("Ok", name, cid, mid, type);
}

// Corre ParseModel contra las 5 tramas de prueba; tira excepcion (y detiene la app) si alguna falla.
void RunModelSelfTest()
{
    var cases = new (byte[] raw, string expStatus, string expName)[]
    {
        (Hex("08-01-00-00-00-08-84-BF-7A-F2-3E-01-05-00-00-00-51"), "Ok", "Scyrox V8"), // captura real wireless (type 0x05)
        (Hex("08-01-00-00-00-08-84-BF-7A-F2-3E-01-02-00-00-00-54"), "Ok", "Scyrox V8"), // captura real cable (type 0x02)
        (Hex("08-01-00-00-00-08-84-C0-7A-F2-3E-02-05-00-00-00-4F"), "Ok", "Scyrox V6"),
        (Hex("08-01-00-00-00-08-84-C0-7A-F2-3E-02-05-00-00-00-50"), "BadChecksum", UnknownModel), // V6 con ultimo byte cambiado
        (Hex("08-01-00-00-00-08-84-C0-7A-F2-3E-02-05-00"),          "BadChecksum", UnknownModel), // < 17 bytes
        (Hex("08-01-00-00-00-08-84-C0-7A-F2-3E-09-05-00-00-00-48"), "Ok", UnknownModel),          // par desconocido
    };

    for (int i = 0; i < cases.Length; i++)
    {
        var (raw, expStatus, expName) = cases[i];
        var r = ParseModelLocal(raw);
        if (r.status != expStatus || r.name != expName)
            throw new Exception(
                $"Autotest ParseModel trama {i + 1}: esperado ({expStatus}, {expName}), " +
                $"obtenido ({r.status}, {r.name}).");
    }
    Console.WriteLine($"Autotest ParseModel OK ({cases.Length} tramas).");

    static byte[] Hex(string s) => s.Split('-').Select(h => Convert.ToByte(h, 16)).ToArray();
}

// Valida y decodifica 3 capturas reales de un V6, y comprueba que una copia con el checksum
// alterado se rechace por esa regla. Las capturas no cubren la direccion 183 ni las etapas 2 a 4.
void RunSettingsSelfTest()
{
    var captures = new (int addr, byte[] raw)[]
    {
        (0,   Hex("08-08-00-00-00-0A-20-35-05-50-02-53-00-55-00-55-92")),
        (10,  Hex("08-08-00-00-0A-0A-02-53-07-07-00-47-0F-0F-00-37-32")),
        (170, Hex("08-08-00-00-AA-0A-55-01-54-06-4F-00-55-00-55-00-E8")),
    };

    var flash = new Dictionary<int, byte>();
    foreach (var (addr, raw) in captures)
    {
        Expect($"captura desde {addr}", SettingsProtocol.ResponseError(raw, addr, SettingsProtocol.MaxData), null);
        SettingsProtocol.AddResponse(flash, raw);
    }

    SettingsProtocol.TryStageCount(flash, out int count, out var error);
    Expect("cantidad de etapas", error ?? $"{count}", "5");
    Expect("etapa activa", Field(SettingsProtocol.AddrActiveStage), "2");
    Expect("LOD (decimas de mm)", $"{SettingsProtocol.LodOf(byte.Parse(Field(SettingsProtocol.AddrLod)))}", "20");
    Expect("DPI de la etapa 0", Stage(0), "400");
    Expect("DPI de la etapa 1", Stage(1), "800");
    byte sleep = byte.Parse(Field(SettingsProtocol.AddrSleepA));
    Expect("Sleep en 173 (min)", $"{SettingsProtocol.SleepOf(sleep, sleep)}", "1");

    var altered = (byte[])captures[0].raw.Clone();
    altered[16] ^= 0x01;
    var rejected = SettingsProtocol.ResponseError(altered, 0, SettingsProtocol.MaxData);
    if (rejected == null || !rejected.StartsWith("checksum"))
        throw new Exception($"Autotest Settings, checksum alterado: esperado rechazo por checksum, obtenido \"{rejected}\".");

    Console.WriteLine($"Autotest Settings OK ({captures.Length} capturas y 1 alterada).");

    string Field(int addr) =>
        SettingsProtocol.TryField(flash, addr, "campo", out byte v, out var e) ? $"{v}" : throw new Exception($"Autotest Settings: {e}");
    string Stage(int stage) =>
        SettingsProtocol.TryStage(flash, stage, out var data, out var e) ? $"{SettingsProtocol.DpiOf(data)}" : e!;
    static void Expect(string name, string? actual, string? expected)
    {
        if (actual != expected)
            throw new Exception($"Autotest Settings, {name}: esperado {expected ?? "valida"}, obtenido {actual ?? "valida"}.");
    }
    static byte[] Hex(string s) => s.Split('-').Select(h => Convert.ToByte(h, 16)).ToArray();
}

HidDevice? FindTarget(int pid)
{
    foreach (var dev in DeviceList.Local.GetHidDevices(Vid, pid))
    {
        int maxOut;
        try { maxOut = dev.GetMaxOutputReportLength(); } catch { continue; }
        if (maxOut != 17) continue;
        try
        {
            var descriptor = new ReportDescriptor(dev.GetRawReportDescriptor());
            if (descriptor.OutputReports.Any(r => r.ReportID == ReportId))
                return dev;
        }
        catch { }
    }
    return null;
}

// Modo "settings": lee los bloques de DPI, LOD y Sleep sin cortar en el primer fallo y muestra
// cada trama cruda. NO escribe nada. Devuelve 0 solo si ninguna lectura ni valor se rechaza.
int ShowSettings(HidDevice dev)
{
    int[] blocks = SettingsProtocol.ReadBlocks(SettingsProtocol.MaxStages);
    var flash = new Dictionary<int, byte>();
    int rejected = 0;

    try
    {
        using var stream = dev.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 400;
        int maxIn = dev.GetMaxInputReportLength();

        Console.WriteLine(">>> 0x03 DeviceOnLine");
        WriteReport(stream, cmd03Online);
        var online = SendReadQuiet(stream, maxIn);
        Console.WriteLine($"    respuesta: {(online == null ? "(ninguna)" : BitConverter.ToString(online))}");
        Console.WriteLine($"    mouse despierto: {(online != null && online.Length > 6 && online[6] == 1 ? "SI" : "NO")}");

        foreach (int addr in blocks)
            if (!ReadInto(stream, maxIn, addr, SettingsProtocol.MaxData, flash)) rejected++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    fallo: {ex.Message}");
        return 1;
    }

    Console.WriteLine();
    Console.WriteLine(">>> Valores (las etapas se numeran desde 0)");
    bool hasCount = SettingsProtocol.TryStageCount(flash, out int count, out var countError);
    Print("Etapas en uso", hasCount ? $"{count}" : null, countError);
    ShowField("Etapa activa", SettingsProtocol.AddrActiveStage, v => $"{v}");
    for (int i = 0; hasCount && i < count; i++)
    {
        bool ok = SettingsProtocol.TryStage(flash, i, out var data, out var error);
        Print($"DPI etapa {i}", ok ? Describe(SettingsProtocol.DpiOf(data), "DPI", BitConverter.ToString(data)) : null, error);
    }
    ShowField("LOD", SettingsProtocol.AddrLod, v => Describe(SettingsProtocol.LodOf(v) / 10.0, "mm", $"{v}"));
    ShowField("Sleep (173)", SettingsProtocol.AddrSleepA, v => Describe(SettingsProtocol.SleepOf(v, v), "min", $"{v}"));
    ShowField("Sleep (183)", SettingsProtocol.AddrSleepB, v => Describe(SettingsProtocol.SleepOf(v, v), "min", $"{v}"));

    var settings = SettingsProtocol.Decode(flash, out var decodeError);
    Console.WriteLine();
    Console.WriteLine($"Lecturas rechazadas: {rejected} de {blocks.Length}.");
    Console.WriteLine(settings != null ? "Lectura completa y valida." : $"Lectura no valida: {decodeError}");
    if (settings != null && settings.SleepA != settings.SleepB)
        Console.WriteLine("Aviso: 173 y 183 tienen valores distintos.");
    return rejected == 0 && settings != null ? 0 : 2;

    void ShowField(string name, int addr, Func<byte, string> describe)
    {
        bool ok = SettingsProtocol.TryField(flash, addr, "Valor", out byte value, out var error);
        Print(name, ok ? describe(value) : null, error);
    }
    static void Print(string name, string? value, string? error) =>
        Console.WriteLine($"    {name,-14} {value ?? "RECHAZADO - " + error}");
    static string Describe(double? value, string unit, string raw) =>
        value.HasValue
            ? FormattableString.Invariant($"{value} {unit} (crudo {raw})")
            : $"fuera de la lista (crudo {raw})";
}

// Lee len bytes desde addr, muestra el resultado y, si es valido, lo agrega a flash.
bool ReadInto(HidStream stream, int maxIn, int addr, int len, Dictionary<int, byte> flash)
{
    Console.WriteLine();
    Console.WriteLine($">>> 0x08 Lectura desde {addr}");
    var (raw, error) = ReadBlock(stream, maxIn, addr, len);
    if (error == null) SettingsProtocol.AddResponse(flash, raw!);
    Console.WriteLine($"    resultado: {(error == null ? "OK" : "RECHAZADA - " + error)}");
    return error == null;
}

// Lee un bloque con un maximo de 1 s. Descarta, mostrandolas, las respuestas de
// otro comando o direccion. Devuelve la trama y la regla que fallo (null si es valida).
(byte[]? raw, string? error) ReadBlock(HidStream stream, int maxIn, int addr, int len)
{
    WriteReport(stream, SettingsProtocol.BuildRead(addr, len));

    var clock = System.Diagnostics.Stopwatch.StartNew();
    while (true)
    {
        int left = 1000 - (int)clock.ElapsedMilliseconds;
        if (left <= 0) break;
        stream.ReadTimeout = left;
        var raw = SendReadQuiet(stream, maxIn);
        if (raw == null) break;

        var error = SettingsProtocol.ResponseError(raw, addr, len);
        bool other = raw.Length > 4 &&
            (raw[1] != SettingsProtocol.CmdRead || ((raw[3] << 8) | raw[4]) != addr);
        Console.WriteLine($"    {(other ? "descartada" : "respuesta")}: {BitConverter.ToString(raw)}{(other ? $" ({error})" : "")}");
        if (!other) return (raw, error);
    }
    return (null, "no llego una respuesta a esta lectura dentro de 1 s.");
}

// Envia el 0x01 y devuelve la trama de respuesta (descarta las de otros comandos), o null.
byte[]? ReadModelFrame(HidStream stream, int maxIn)
{
    WriteReport(stream, cmd01Model);
    var deadline = DateTime.UtcNow.AddMilliseconds(1000);
    while (DateTime.UtcNow < deadline)
    {
        var r = SendReadQuiet(stream, maxIn);
        if (r == null) break;
        if (r.Length > 1 && r[1] != 0x01) continue;
        return r;
    }
    return null;
}

// ---- respaldo y escritura de DPI, LOD y Sleep ----

// Envia el 0x03 y devuelve si el mouse esta despierto.
bool IsAwake(HidStream stream, int maxIn)
{
    stream.ReadTimeout = 400;
    WriteReport(stream, cmd03Online);
    var r = SendReadQuiet(stream, maxIn);
    return r != null && r.Length > 6 && r[1] == 0x03 && r[6] == 1;
}

// Requisitos para escribir: mouse despierto, modelo de la tabla y lectura completa y valida.
// Devuelve null, y explica por que, si falta alguno.
(byte cid, byte mid, Dictionary<int, byte> flash, MouseSettings settings)? ReadForWrite(HidStream stream, int maxIn)
{
    Console.WriteLine(">>> Comprobaciones previas");
    if (!IsAwake(stream, maxIn))
    {
        Console.WriteLine("El mouse esta dormido o no responde. Muevelo y vuelve a intentar.");
        return null;
    }

    var raw = ReadModelFrame(stream, maxIn);
    var model = raw == null ? ("NoResponse", UnknownModel, (byte)0, (byte)0, (byte)0) : ParseModelLocal(raw);
    if (model.Item1 != "Ok" || !models.ContainsKey((model.Item3, model.Item4)))
    {
        Console.WriteLine($"Modelo sin detectar o desconocido ({model.Item1}, {model.Item3:X2}/{model.Item4:X2}).");
        return null;
    }
    Console.WriteLine($"    modelo: {model.Item2}");

    var flash = new Dictionary<int, byte>();
    bool allRead = true;
    foreach (int addr in SettingsProtocol.ReadBlocks(SettingsProtocol.MaxStages))
        allRead &= ReadInto(stream, maxIn, addr, SettingsProtocol.MaxData, flash);
    Console.WriteLine();

    var settings = SettingsProtocol.Decode(flash, out var error);
    if (!allRead || settings == null)
    {
        Console.WriteLine($"Lectura no valida: {error ?? "se rechazo al menos un bloque."}");
        return null;
    }
    return (model.Item3, model.Item4, flash, settings);
}

string BackupPath(byte cid, byte mid) => Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "ScyroxHidSend", $"backup-{cid:X2}{mid:X2}.json");

// Crea el respaldo si no existe; uno existente no se pisa. Devuelve false si no hay un
// respaldo utilizable: en ese caso no se debe escribir en el mouse.
bool EnsureBackup(byte cid, byte mid, MouseSettings s)
{
    string path = BackupPath(cid, mid);
    if (File.Exists(path))
    {
        if (LoadBackup(cid, mid) is not { } existing) return false;
        Console.WriteLine($"Respaldo existente del {existing.date:yyyy-MM-dd HH:mm:ss}, no se modifica: {path}");
        return true;
    }

    try
    {
        var backup = new Backup($"{cid:X2}", $"{mid:X2}", DateTime.Now, s.StageCount, s.ActiveStage,
            s.Stages.Select(d => BitConverter.ToString(d)).ToArray(), s.Lod, s.SleepA, s.SleepB);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Se escribe aparte y se renombra, para no dejar un respaldo a medias.
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: false);
        Console.WriteLine($"Respaldo creado: {path}");
        return LoadBackup(cid, mid) != null;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"No se pudo crear el respaldo: {ex.Message}");
        return false;
    }
}

// Lee y valida el respaldo del modelo conectado. Devuelve null, y explica por que, si no sirve.
(DateTime date, MouseSettings settings)? LoadBackup(byte cid, byte mid)
{
    string path = BackupPath(cid, mid);
    if (!File.Exists(path))
    {
        Console.WriteLine($"No hay respaldo para este modelo ({cid:X2}/{mid:X2}): {path}");
        return null;
    }

    try
    {
        var b = JsonSerializer.Deserialize<Backup>(File.ReadAllText(path)) ?? throw new Exception("archivo vacio.");
        if (b.Cid != $"{cid:X2}" || b.Mid != $"{mid:X2}")
            throw new Exception($"es del modelo {b.Cid}/{b.Mid} y el conectado es {cid:X2}/{mid:X2}.");
        if (b.Stages == null || b.Stages.Length != b.StageCount)
            throw new Exception("la cantidad de etapas no coincide con la lista.");

        // Se valida con las mismas reglas que una lectura del mouse.
        var stages = b.Stages.Select(x => Convert.FromHexString(x.Replace("-", ""))).ToArray();
        var flash = new Dictionary<int, byte>();
        foreach (var (_, addr, data) in WritesFor(new MouseSettings(
            b.StageCount, b.ActiveStage, stages, b.Lod, b.SleepA, b.SleepB), b.StageCount))
            for (int i = 0; i < data.Length; i++) flash[addr + i] = data[i];
        var settings = SettingsProtocol.Decode(flash, out var error) ?? throw new Exception(error);
        return (b.Date, settings);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Respaldo no valido ({path}): {ex.Message}");
        return null;
    }
}

// Escrituras que dejan el mouse con los valores de s. La etapa activa siempre queda en uso:
// si hay que agregar etapas, primero la cantidad; si no, primero la etapa activa.
List<(string name, int addr, byte[] data)> WritesFor(MouseSettings s, int currentCount)
{
    var list = new List<(string, int, byte[])>();
    for (int i = 0; i < s.Stages.Length; i++)
        list.Add(($"DPI etapa {i}", SettingsProtocol.DpiAddr(i), s.Stages[i]));

    var count = ("Etapas en uso", SettingsProtocol.AddrStageCount, SettingsProtocol.Field((byte)s.StageCount));
    var active = ("Etapa activa", SettingsProtocol.AddrActiveStage, SettingsProtocol.Field((byte)s.ActiveStage));
    if (s.StageCount > currentCount) { list.Add(count); list.Add(active); }
    else { list.Add(active); list.Add(count); }

    list.Add(("LOD", SettingsProtocol.AddrLod, SettingsProtocol.Field(s.Lod)));
    list.Add(("Sleep (173)", SettingsProtocol.AddrSleepA, SettingsProtocol.Field(s.SleepA)));
    list.Add(("Sleep (183)", SettingsProtocol.AddrSleepB, SettingsProtocol.Field(s.SleepB)));
    return list;
}

bool Matches(Dictionary<int, byte> flash, int addr, byte[] data)
{
    for (int i = 0; i < data.Length; i++)
        if (!flash.TryGetValue(addr + i, out byte b) || b != data[i]) return false;
    return true;
}

// Escribe un valor (0x03 -> 0x07), lo relee e imprime esperado, leido y OK o FAIL.
bool WriteAndCheck(HidStream stream, int maxIn, string name, int addr, byte[] data)
{
    Console.WriteLine();
    Console.WriteLine($">>> 0x07 {name} (direccion {addr})");
    if (!IsAwake(stream, maxIn))
    {
        Console.WriteLine("    FAIL: el mouse esta dormido o no responde. No se escribio.");
        return false;
    }
    Thread.Sleep(20);
    WriteReport(stream, SettingsProtocol.BuildWrite(addr, data));
    var response = SendReadQuiet(stream, maxIn);
    Console.WriteLine($"    respuesta: {(response == null ? "(ninguna)" : BitConverter.ToString(response))}");
    Thread.Sleep(20);

    var (raw, error) = ReadBlock(stream, maxIn, addr, data.Length);
    string read = error == null ? BitConverter.ToString(raw!, 6, data.Length) : $"(rechazada: {error})";
    bool ok = read == BitConverter.ToString(data);
    Console.WriteLine($"    esperado {BitConverter.ToString(data)}, leido {read}: {(ok ? "OK" : "FAIL")}");
    return ok;
}

// Interpreta "dpi <valor> [--overwrite]", "lod <mm>" o "sleep <min>". Devuelve null, y explica
// por que, si el valor no esta en la lista o sobra algun argumento.
(SettingRow row, int value, bool overwrite)? ParseSetting(string[] a)
{
    var (row, valid, unit) = a[0] switch
    {
        "dpi" => (SettingRow.Dpi, SettingsProtocol.DpiData.Keys.ToArray(), "DPI"),
        "lod" => (SettingRow.Lod, SettingsProtocol.LodData.Keys.ToArray(), "mm"),
        _ => (SettingRow.Sleep, SettingsProtocol.SleepData.Keys.ToArray(), "min"),
    };
    // El LOD se guarda en decimas de mm, pero se escribe en mm.
    string Text(int v) => row == SettingRow.Lod ? FormattableString.Invariant($"{v / 10.0}") : $"{v}";

    bool overwrite = row == SettingRow.Dpi && a.Length == 3 && a[2] == "--overwrite";
    int index = a.Length > 1 ? Array.FindIndex(valid, v => Text(v) == a[1]) : -1;
    if (index >= 0 && (a.Length == 2 || overwrite)) return (row, valid[index], overwrite);

    Console.WriteLine($"Argumentos no validos: \"{string.Join(" ", a)}\". No se envio nada.");
    Console.WriteLine($"Uso: {a[0]} <valor>{(row == SettingRow.Dpi ? " [--overwrite]" : "")}. Valores ({unit}): {string.Join(", ", valid.Select(Text))}.");
    return null;
}

// Modos "dpi", "lod" y "sleep": respalda, escribe, relee cada valor y al final comprueba que
// no haya cambiado ningun otro byte de los bloques leidos.
int WriteSetting(HidDevice dev, SettingRow row, int value, bool overwrite)
{
    try
    {
        using var stream = dev.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 400;
        int maxIn = dev.GetMaxInputReportLength();

        if (ReadForWrite(stream, maxIn) is not { } now || !EnsureBackup(now.cid, now.mid, now.settings))
        {
            Console.WriteLine("No se escribio nada.");
            return 1;
        }

        var writes = SettingWrites(now.settings, row, value, overwrite);
        if (writes.Count == 0)
        {
            Console.WriteLine($"La etapa activa ya tiene {value} DPI. No se escribio nada.");
            return 0;
        }
        if (writes.All(w => Matches(now.flash, w.addr, w.data)))
            Console.WriteLine("Aviso: el mouse ya tiene ese valor, asi que esta prueba no demuestra un cambio.");

        bool ok = ApplyAndVerify(stream, maxIn, now.flash, writes);
        Console.WriteLine(ok
            ? "OK. Comprueba el valor en scyrox.net y cierrala antes de seguir."
            : "FAIL. Corre \"restore\" para volver a los valores del respaldo.");
        return ok ? 0 : 2;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    fallo: {ex.Message}");
        Console.WriteLine("Corre \"settings\" para ver como quedo el mouse.");
        return 1;
    }
}

// Escrituras de una opcion. Vacia si es un DPI que la etapa activa ya tiene.
List<(string name, int addr, byte[] data)> SettingWrites(MouseSettings s, SettingRow row, int value, bool overwrite)
{
    switch (row)
    {
        case SettingRow.Dpi:
            if (SettingsProtocol.DpiWrite(s, value, overwrite) is not { } w) return new();
            string name = w.addr == SettingsProtocol.AddrActiveStage
                ? $"Activar la etapa {w.data[0]}, que ya tiene {value} DPI"
                : $"{value} DPI en la etapa activa ({s.ActiveStage})";
            return new() { (name, w.addr, w.data) };
        case SettingRow.Lod:
            return new() { ("LOD", SettingsProtocol.AddrLod, SettingsProtocol.Field(SettingsProtocol.LodData[value])) };
        default:
            var data = SettingsProtocol.Field(SettingsProtocol.SleepData[value]);
            return new() { ("Sleep (173)", SettingsProtocol.AddrSleepA, data), ("Sleep (183)", SettingsProtocol.AddrSleepB, data) };
    }
}

// Escribe hasta el primer FAIL y relee todos los bloques: solo pueden haber cambiado los bytes escritos.
bool ApplyAndVerify(HidStream stream, int maxIn, Dictionary<int, byte> before, List<(string name, int addr, byte[] data)> writes)
{
    foreach (var (name, addr, data) in writes)
        if (!WriteAndCheck(stream, maxIn, name, addr, data)) return false;

    Console.WriteLine();
    if (ReadForWrite(stream, maxIn) is not { } after) return false;

    var expected = new Dictionary<int, byte>(before);
    foreach (var (_, addr, data) in writes)
        for (int i = 0; i < data.Length; i++) expected[addr + i] = data[i];
    var diffs = expected.Where(e => after.flash[e.Key] != e.Value)
        .Select(e => $"{e.Key}: esperado {e.Value:X2}, leido {after.flash[e.Key]:X2}").ToList();
    Console.WriteLine(diffs.Count == 0
        ? "Relectura completa: solo cambio lo que se escribio."
        : $"Relectura completa, FAIL en las direcciones {string.Join("; ", diffs)}.");
    if (diffs.Count > 0)
        Console.WriteLine("Frena las pruebas: \"restore\" solo recupera DPI, LOD y Sleep. Revisa el resto en scyrox.net.");
    return diffs.Count == 0;
}

void PrintSettings(MouseSettings s)
{
    static string Or(int? v, string unit, string raw) => v.HasValue ? $"{v} {unit}" : $"fuera de la lista ({raw})";
    Console.WriteLine($"    Etapas en uso {s.StageCount}, activa {s.ActiveStage} (desde 0)");
    for (int i = 0; i < s.StageCount; i++)
        Console.WriteLine($"    DPI etapa {i}: {Or(SettingsProtocol.DpiOf(s.Stages[i]), "DPI", BitConverter.ToString(s.Stages[i]))}");
    Console.WriteLine($"    LOD: {(s.LodTenths is { } l ? FormattableString.Invariant($"{l / 10.0} mm") : $"fuera de la lista ({s.Lod})")}");
    Console.WriteLine($"    Sleep: {Or(s.SleepMin, "min", $"173={s.SleepA}, 183={s.SleepB}")}");
}

// Escribe solo lo que difiere de wanted y relee todo. Devuelve si el mouse quedo con esos valores.
bool RestoreValues(HidStream stream, int maxIn, Dictionary<int, byte> flash, MouseSettings current, MouseSettings wanted)
{
    var target = WritesFor(wanted, current.StageCount);
    var pending = target.Where(w => !Matches(flash, w.addr, w.data)).ToList();
    if (pending.Count == 0)
    {
        Console.WriteLine("El mouse ya tiene esos valores. No se escribio nada.");
        return true;
    }

    Console.WriteLine($"Valores a restaurar: {string.Join(", ", pending.Select(w => w.name))}.");
    // Un fallo no corta el resto: conviene recuperar todo lo posible.
    foreach (var (name, addr, data) in pending) WriteAndCheck(stream, maxIn, name, addr, data);

    // Relectura completa: es la que decide el resultado.
    Console.WriteLine();
    if (ReadForWrite(stream, maxIn) is not { } after)
    {
        Console.WriteLine("FAIL: se escribio, pero no se pudo releer.");
        return false;
    }
    var wrong = target.Where(w => !Matches(after.flash, w.addr, w.data)).Select(w => w.name).ToList();
    Console.WriteLine(wrong.Count == 0
        ? "OK: valores restaurados."
        : $"FAIL: no se restauro {string.Join(", ", wrong)}. Corre \"restore\".");
    return wrong.Count == 0;
}

// Modo "settings-all": prueba todas las opciones de LOD, Sleep y DPI. Ante el primer FAIL deja
// de probar esa fila. Restaura siempre los valores iniciales, tambien con un error o Ctrl+C.
int SettingsAll(HidDevice dev)
{
    var results = new List<(string test, bool ok)>();
    (byte cid, byte mid, Dictionary<int, byte> flash, MouseSettings settings)? initial = null;
    bool cancelled = false, completed = false;
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true; // no cortar a la mitad: se deja de probar y se restaura
        cancelled = true;
        Console.WriteLine("Cancelado: se restauran los valores iniciales...");
    };

    try
    {
        using var stream = dev.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 400;
        int maxIn = dev.GetMaxInputReportLength();

        if (ReadForWrite(stream, maxIn) is not { } now || !EnsureBackup(now.cid, now.mid, now.settings))
        {
            Console.WriteLine("No se escribio nada.");
            return 1;
        }
        initial = now;
        var s = now.settings;

        // El valor inicial va al final de cada fila, para que todas las escrituras sean un cambio.
        Row(SettingsProtocol.LodData.Keys.OrderBy(v => v == s.LodTenths)
            .Select(v => (FormattableString.Invariant($"LOD {v / 10.0} mm"), SettingWrites(s, SettingRow.Lod, v, false))));
        Row(SettingsProtocol.SleepData.Keys.OrderBy(v => v == s.SleepMin)
            .Select(v => ($"Sleep {v} min", SettingWrites(s, SettingRow.Sleep, v, false))));

        var dpi = SettingsProtocol.DpiData.Keys.OrderBy(v => v == s.Dpi)
            .Select(v => ($"DPI {v}, sobrescribir etapa {s.ActiveStage}", SettingWrites(s, SettingRow.Dpi, v, true))).ToList();
        int other = (s.ActiveStage + 1) % s.StageCount;
        if (other != s.ActiveStage)
            dpi.Add(($"DPI, activar etapa {other}", new()
                { ("Etapa activa", SettingsProtocol.AddrActiveStage, SettingsProtocol.Field((byte)other)) }));
        else
            Console.WriteLine("Hay una sola etapa en uso: no se puede probar activar otra.");
        Row(dpi);
        completed = !cancelled;

        void Row(IEnumerable<(string test, List<(string name, int addr, byte[] data)> writes)> tests)
        {
            foreach (var (test, writes) in tests)
            {
                if (cancelled) return;
                bool ok = writes.All(w => WriteAndCheck(stream, maxIn, w.name, w.addr, w.data));
                results.Add((test, ok));
                if (!ok) return;
            }
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    fallo: {ex.Message}");
    }

    if (initial is not { } start) return 1; // fallo antes de escribir

    bool restored = RestoreInitial(dev, start.flash, start.settings);

    Console.WriteLine();
    Console.WriteLine(">>> Resumen");
    foreach (var (test, ok) in results) Console.WriteLine($"    {(ok ? "OK  " : "FAIL")}  {test}");
    Console.WriteLine($"    {(restored ? "OK  " : "FAIL")}  Restaurar los valores iniciales");
    bool allOk = completed && restored && results.All(x => x.ok);
    Console.WriteLine(allOk ? "TODO OK."
        : completed ? "HUBO FAILs. Las opciones de esa fila que no figuran no se probaron."
        : "PRUEBA INCOMPLETA.");
    if (!restored) Console.WriteLine("Corre \"restore\" para volver a los valores del respaldo.");
    return allOk ? 0 : 2;
}

// Vuelve a los valores iniciales de settings-all con una conexion nueva, reintentando si el
// mouse se durmio o fallo la lectura. Avisa si quedo cambiado algun otro byte.
bool RestoreInitial(HidDevice dev, Dictionary<int, byte> flash, MouseSettings settings)
{
    const int Attempts = 10;
    for (int attempt = 1; attempt <= Attempts; attempt++)
    {
        Console.WriteLine();
        Console.WriteLine($">>> Restaurando los valores iniciales (intento {attempt} de {Attempts})");
        try
        {
            using var stream = dev.Open();
            stream.WriteTimeout = 1000;
            stream.ReadTimeout = 400;
            int maxIn = dev.GetMaxInputReportLength();
            if (ReadForWrite(stream, maxIn) is { } now)
            {
                if (!RestoreValues(stream, maxIn, now.flash, now.settings, settings)) return false;
                if (ReadForWrite(stream, maxIn) is not { } end) return false;
                var diffs = flash.Where(e => end.flash[e.Key] != e.Value)
                    .Select(e => $"{e.Key}: antes {e.Value:X2}, ahora {end.flash[e.Key]:X2}").ToList();
                if (diffs.Count == 0) return true;
                Console.WriteLine($"FAIL: cambiaron otras direcciones ({string.Join("; ", diffs)}). Revisa scyrox.net.");
                return false;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"    fallo: {ex.Message}");
        }
        if (attempt < Attempts) Thread.Sleep(3000);
    }
    return false;
}

// Modo "restore": vuelve al respaldo del modelo conectado. Escribe solo lo que cambio y relee.
int Restore(HidDevice dev)
{
    try
    {
        using var stream = dev.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 400;
        int maxIn = dev.GetMaxInputReportLength();

        if (ReadForWrite(stream, maxIn) is not { } now)
        {
            Console.WriteLine("No se escribio nada.");
            return 1;
        }
        if (LoadBackup(now.cid, now.mid) is not { } backup)
        {
            Console.WriteLine("No se escribio nada.");
            return 1;
        }
        Console.WriteLine($">>> Respaldo del {backup.date:yyyy-MM-dd HH:mm:ss}");
        PrintSettings(backup.settings);

        Console.WriteLine();
        return RestoreValues(stream, maxIn, now.flash, now.settings, backup.settings) ? 0 : 2;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    fallo: {ex.Message}");
        return 1;
    }
}

// Texto "b5/b6" esperado a partir del payload 0x07 (payload[5]=byte5, payload[6]=byte6).
string ExpBytes(byte[] cmd) => $"{cmd[5]:X2}/{cmd[6]:X2}";

// Decodifica (byte5,byte6) de un 0x08 a Hz; null si byte6 != 0x55-byte5 o Hz no soportado.
int? DecodeFlashHz(byte b5, byte b6)
{
    if (b5 == 0 || b6 != (byte)(0x55 - b5)) return null;
    int hz = b5 >= 16 ? b5 / 16 * 2000 : 1000 / b5;
    return Array.IndexOf(supportedHz, hz) >= 0 ? hz : (int?)null;
}

// Lee la frecuencia actual via 0x08. Devuelve Hz o null.
int? ReadFlash(HidDevice dev, byte[] cmd08)
{
    try
    {
        using var stream = dev.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 400;
        int maxIn = dev.GetMaxInputReportLength();
        WriteReport(stream, cmd08);
        var r = SendReadQuiet(stream, maxIn);
        if (r == null || r.Length < 8) return null;
        return DecodeFlashHz(r[6], r[7]);
    }
    catch { return null; }
}

// Setea una frecuencia (0x03 -> 0x07) y relee con 0x08. Devuelve el texto "b5/b6" leido y si coincide.
(string read, bool ok) SetAndCheck(HidDevice dev, int hz, byte[] main, byte[] pre, byte[] cmd08)
{
    try
    {
        using var stream = dev.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 400;
        int maxIn = dev.GetMaxInputReportLength();

        WriteReport(stream, pre);
        SendReadQuiet(stream, maxIn);
        Thread.Sleep(20);
        WriteReport(stream, main);
        SendReadQuiet(stream, maxIn);

        Thread.Sleep(20);
        WriteReport(stream, cmd08);
        var r = SendReadQuiet(stream, maxIn);
        if (r == null || r.Length < 8) return ("(sin lectura)", false);

        string read = $"{r[6]:X2}/{r[7]:X2}";
        bool ok = DecodeFlashHz(r[6], r[7]) == hz;
        return (read, ok);
    }
    catch (Exception ex)
    {
        return ($"(error: {ex.Message})", false);
    }
}

byte[]? SendReadQuiet(HidStream stream, int maxIn)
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
    catch { return null; }
}

bool SendSequence(HidDevice dev, byte[] pre, byte[] main)
{
    try
    {
        using var stream = dev.Open();
        stream.WriteTimeout = 1000;
        stream.ReadTimeout = 200;

        WriteReport(stream, pre);
        Thread.Sleep(20);
        WriteReport(stream, main);

        // Lectura corta del input report de respuesta solo para loguear.
        TryReadResponse(dev, stream);
        return true;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"No se pudo enviar — ¿mouse encendido? Detalle: {ex.Message}");
        return false;
    }
}

byte[]? SendRead(HidStream stream, byte[] payload, int maxIn)
{
    WriteReport(stream, payload);
    try
    {
        var inBuf = new byte[maxIn];
        int n = stream.Read(inBuf);
        if (n <= 0) { Console.WriteLine("    (sin respuesta)"); return null; }
        Array.Resize(ref inBuf, n);
        return inBuf;
    }
    catch (TimeoutException)
    {
        Console.WriteLine("    (timeout, sin respuesta)");
        return null;
    }
}

// Conversion voltaje(mV) -> % (copia exacta del JS de scyrox.net).
int BatteryPercent(int mV, bool charging)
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

void WriteReport(HidStream stream, byte[] payload)
{
    // Buffer de 17 bytes en Windows: [reportId] + 16 bytes.
    var buf = new byte[17];
    buf[0] = ReportId;
    Array.Copy(payload, 0, buf, 1, 16);
    stream.Write(buf);
    Console.WriteLine($"    enviado: {BitConverter.ToString(buf)}");
}

void TryReadResponse(HidDevice dev, HidStream stream)
{
    try
    {
        int maxIn = dev.GetMaxInputReportLength();
        if (maxIn <= 0) return;
        var inBuf = new byte[maxIn];
        int n = stream.Read(inBuf);
        if (n > 0)
            Console.WriteLine($"    respuesta ({n} bytes): {BitConverter.ToString(inBuf, 0, n)}");
    }
    catch (TimeoutException)
    {
        Console.WriteLine("    (sin respuesta dentro de 200 ms — ok, no bloquea)");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    (lectura de respuesta fallo: {ex.Message})");
    }
}

// Respaldo de los valores originales (%LOCALAPPDATA%\ScyroxHidSend\backup-<cid><mid>.json).
sealed record Backup(string Cid, string Mid, DateTime Date, int StageCount, int ActiveStage,
    string[] Stages, byte Lod, byte SleepA, byte SleepB);
