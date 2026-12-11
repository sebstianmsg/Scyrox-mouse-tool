using HidSharp;
using HidSharp.Reports;

// Lista todas las interfaces HID del dongle Scyrox V8.
const int Vid = 0x3554;

Console.WriteLine($"Buscando TODOS los dispositivos HID con VID=0x{Vid:X4} (cualquier PID)...");
Console.WriteLine();

var devices = DeviceList.Local
    .GetHidDevices(Vid)
    .OrderBy(d => d.ProductID)
    .ToList();

if (devices.Count == 0)
{
    Console.WriteLine("No se encontro ninguna interfaz. ¿Dongle conectado? ¿Mouse encendido?");
    return;
}

Console.WriteLine($"Encontradas {devices.Count} interfaces:");
Console.WriteLine(new string('=', 70));

int idx = 0;
foreach (var dev in devices)
{
    idx++;
    Console.WriteLine($"[{idx}] {dev.GetFriendlyName() ?? "(sin nombre)"}  (PID=0x{dev.ProductID:X4})");
    Console.WriteLine($"    DevicePath : {dev.DevicePath}");

    int maxIn = -1, maxOut = -1, maxFeat = -1;
    try { maxIn = dev.GetMaxInputReportLength(); } catch { }
    try { maxOut = dev.GetMaxOutputReportLength(); } catch { }
    try { maxFeat = dev.GetMaxFeatureReportLength(); } catch { }

    Console.WriteLine($"    MaxInput   : {maxIn}");
    Console.WriteLine($"    MaxOutput  : {maxOut}   <-- buscamos 17");
    Console.WriteLine($"    MaxFeature : {maxFeat}");

    // Usage page / usage a partir del report descriptor.
    try
    {
        var raw = dev.GetRawReportDescriptor();
        var descriptor = new ReportDescriptor(raw);

        var usages = descriptor.DeviceItems
            .Select(di => (di.Usages.GetAllValues().FirstOrDefault()))
            .Distinct()
            .ToList();

        foreach (var u in usages)
        {
            uint usagePage = (u >> 16) & 0xFFFF;
            uint usage = u & 0xFFFF;
            Console.WriteLine($"    Usage      : UsagePage=0x{usagePage:X2} Usage=0x{usage:X2}");
        }

        // Reports de salida y sus IDs.
        var outReports = descriptor.OutputReports.ToList();
        if (outReports.Count > 0)
        {
            var ids = string.Join(", ", outReports.Select(r => $"0x{r.ReportID:X2}(len={r.Length})"));
            Console.WriteLine($"    OutputRpts : {ids}");
        }
        else
        {
            Console.WriteLine($"    OutputRpts : (ninguno en el descriptor)");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"    (no se pudo parsear el report descriptor: {ex.Message})");
    }

    Console.WriteLine(new string('-', 70));
}

Console.WriteLine();
Console.WriteLine("Fin. La interfaz objetivo es la que tiene MaxOutput = 17 y acepta reportId 0x08.");
