using System.Threading;

namespace ScyroxTray;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Una sola instancia.
        using var mutex = new Mutex(true, "ScyroxTray_SingleInstance", out bool isNew);
        if (!isNew) return;

        // Assert de checksums de los bytes hardcodeados al arrancar.
        ScyroxDevice.AssertChecksums();

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
