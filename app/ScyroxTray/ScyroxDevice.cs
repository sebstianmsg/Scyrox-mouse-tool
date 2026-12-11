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

    // Bytes EXACTOS del protocolo. No se generan ni modifican.
    private static readonly byte[] CmdPre =    // 0x03 DeviceOnLine / comando previo
        { 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x4A };
    private static readonly byte[] Cmd4000 =
        { 0x07, 0x00, 0x00, 0x00, 0x02, 0x20, 0x35, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF };
    private static readonly byte[] Cmd500 =
        { 0x07, 0x00, 0x00, 0x00, 0x02, 0x02, 0x53, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xEF };
    private static readonly byte[] Cmd04Battery =
        { 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x49 };
    private static readonly byte[] Cmd08Flash =
        { 0x08, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x43 };

    public enum Link { None, Wireless, Wired }
    public enum SendResult { Ok, NotFound, Asleep, SendFailed }

    public sealed record BatteryInfo(int Percent, bool Charging, bool Connected);

    /// <summary>Verifica el checksum de los bytes hardcodeados (assert al arrancar).</summary>
    public static void AssertChecksums()
    {
        Check(nameof(CmdPre), CmdPre);
        Check(nameof(Cmd4000), Cmd4000);
        Check(nameof(Cmd500), Cmd500);
        Check(nameof(Cmd04Battery), Cmd04Battery);
        Check(nameof(Cmd08Flash), Cmd08Flash);

        static void Check(string name, byte[] p)
        {
            if (p.Length != 16)
                throw new InvalidOperationException($"{name}: payload debe ser de 16 bytes.");
            int sum = ReportId;
            foreach (var b in p) sum += b;
            if ((sum & 0xFF) != 0x55)
                throw new InvalidOperationException(
                    $"{name}: checksum invalido ((reportId+suma)&0xFF=0x{(sum & 0xFF):X2}, esperado 0x55).");
            if (p[0] == 0x07 && p[6] != (byte)(0x55 - p[5]))
                throw new InvalidOperationException(
                    $"{name}: byte6 (0x{p[6]:X2}) != 0x55-byte5 (0x{(byte)(0x55 - p[5]):X2}).");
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
        byte[] main = hz == 4000 ? Cmd4000 : Cmd500;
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

    /// <summary>Lee el modo real por flash (0x08). Devuelve 500/4000 o null si no coincide.</summary>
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

            return (r[6], r[7]) switch
            {
                (0x20, 0x35) => 4000,
                (0x02, 0x53) => 500,
                _ => null
            };
        }
        catch
        {
            return null;
        }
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
