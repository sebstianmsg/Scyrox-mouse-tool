using HidSharp;
using HidSharp.Reports;

// Envia la secuencia de polling rate al dongle Scyrox V8.
// Paso 2: enviar 4000 Hz, esperar confirmacion, luego 500 Hz.
const int Vid = 0x3554;
const int Pid = 0xF5F7;
const byte ReportId = 0x08;

// Comando previo (siempre igual) - 16 bytes de payload.
byte[] cmdPre = { 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x4A };
byte[] cmd4000 = { 0x07, 0x00, 0x00, 0x00, 0x02, 0x20, 0x35, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF };
byte[] cmd500 = { 0x07, 0x00, 0x00, 0x00, 0x02, 0x02, 0x53, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF };

// Comandos nuevos (protocolo del JS de scyrox.net).
byte[] cmd03Online = cmdPre; // DeviceOnLine == comando previo (03 ... 4A)
byte[] cmd04Battery = { 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x49 };
byte[] cmd08Flash = { 0x08, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x43 };

// --- Verificacion de checksum de los bytes hardcodeados (assert al arrancar) ---
VerifyChecksum("cmdPre", cmdPre);
VerifyChecksum("cmd4000", cmd4000);
VerifyChecksum("cmd500", cmd500);
VerifyChecksum("cmd04Battery", cmd04Battery);
VerifyChecksum("cmd08Flash", cmd08Flash);
Console.WriteLine("Checksums OK (reportId + suma de 16 bytes) & 0xFF == 0x55.");
Console.WriteLine();

// --- Encontrar la interfaz correcta ---
HidDevice? target = null;
foreach (var dev in DeviceList.Local.GetHidDevices(Vid, Pid))
{
    int maxOut;
    try { maxOut = dev.GetMaxOutputReportLength(); } catch { continue; }
    if (maxOut != 17) continue;

    bool hasReport08 = false;
    try
    {
        var descriptor = new ReportDescriptor(dev.GetRawReportDescriptor());
        hasReport08 = descriptor.OutputReports.Any(r => r.ReportID == ReportId);
    }
    catch { }

    if (hasReport08)
    {
        target = dev;
        break;
    }
}

if (target == null)
{
    Console.WriteLine("Dongle no encontrado (no hay interfaz con MaxOutput=17 y reportId 0x08).");
    Console.WriteLine("¿Dongle conectado? ¿Mouse encendido?");
    return 1;
}

Console.WriteLine($"Interfaz objetivo: {target.DevicePath}");
Console.WriteLine();

// Modo: "4000", "500", "status", o sin argumento = ambos con pausa.
string mode = args.Length > 0 ? args[0] : "both";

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
