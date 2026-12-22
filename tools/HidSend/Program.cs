using HidSharp;
using HidSharp.Reports;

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
Console.WriteLine("Checksums OK (reportId + suma de 16 bytes) & 0xFF == 0x55.");

// --- Autotest de ParseModel contra las 5 tramas de prueba (falla si alguna no coincide) ---
RunModelSelfTest();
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
// "status", "diag", o sin argumento = 4000+500 con pausa.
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

        WriteReport(stream, cmd01Model);

        var deadline = DateTime.UtcNow.AddMilliseconds(1000);
        while (DateTime.UtcNow < deadline)
        {
            var r = SendReadQuiet(stream, maxIn);
            if (r == null) break;
            if (r.Length > 1 && r[1] != 0x01) continue;
            raw = r;
            break;
        }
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
    if (payload[0] == 0x07)
    {
        byte expected6 = (byte)(0x55 - payload[5]);
        if (payload[6] != expected6)
            throw new Exception($"{name}: byte6 (0x{payload[6]:X2}) != 0x55-byte5 (0x{expected6:X2}).");
    }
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
