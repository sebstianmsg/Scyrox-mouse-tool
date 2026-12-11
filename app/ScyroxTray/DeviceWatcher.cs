namespace ScyroxTray;

/// <summary>
/// Ventana oculta que escucha WM_DEVICECHANGE para detectar conexion/desconexion
/// del dongle o del mouse cableado. Event-driven: no hace polling.
/// </summary>
public sealed class DeviceWatcher : Form
{
    public event Action? Changed;

    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVNODES_CHANGED = 0x0007;

    public DeviceWatcher()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(1, 1);
        Opacity = 0;
        _ = Handle; // fuerza la creacion del HWND top-level para recibir broadcasts
    }

    // Nunca visible, pero con handle vivo.
    protected override void SetVisibleCore(bool value) => base.SetVisibleCore(false);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DEVICECHANGE && (int)m.WParam == DBT_DEVNODES_CHANGED)
            Changed?.Invoke();
        base.WndProc(ref m);
    }
}
