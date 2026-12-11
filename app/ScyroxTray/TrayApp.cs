namespace ScyroxTray;

/// <summary>ApplicationContext sin ventana: NotifyIcon + panel + deteccion de carga.</summary>
public class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly MenuForm _menu;
    private readonly DeviceWatcher _watcher;
    private readonly System.Windows.Forms.Timer _batteryTimer;
    private readonly System.Windows.Forms.Timer _debounce;
    private readonly Settings _settings;

    private Icon? _currentIcon;
    private ScyroxDevice.Link _link = ScyroxDevice.Link.None;
    private ScyroxDevice.BatteryInfo? _battery;
    private bool _lowNotified;

    public TrayApp()
    {
        _settings = Settings.Load();

        _menu = new MenuForm
        {
            CurrentHz = _settings.LastHz,
            StartupEnabled = Startup.IsEnabled()
        };
        _menu.HzSelected += Apply;
        _menu.StartupToggled += ToggleStartup;
        _menu.ExitRequested += ExitApp;

        _tray = new NotifyIcon { Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button is MouseButtons.Left or MouseButtons.Right)
                OpenMenu();
        };

        // Modo real por flash (0x08); si no responde asi, el guardado en el JSON.
        _link = ScyroxDevice.DetectLink();
        int? real = ScyroxDevice.ReadFlashMode();
        if (real.HasValue && real.Value != _settings.LastHz)
        {
            _settings.LastHz = real.Value;
            _settings.Save();
        }
        _menu.CurrentHz = _settings.LastHz;

        // Deteccion de conexion/carga: event-driven (sin polling).
        _watcher = new DeviceWatcher();
        _watcher.Changed += OnDeviceChanged;

        // Debounce de los eventos de dispositivo (llegan en rafaga).
        _debounce = new System.Windows.Forms.Timer { Interval = 1000 };
        _debounce.Tick += (_, _) => { _debounce.Stop(); EvaluateLink(); };

        // Unica tarea en segundo plano: refrescar bateria cada 5 min.
        _batteryTimer = new System.Windows.Forms.Timer { Interval = 5 * 60 * 1000 };
        _batteryTimer.Tick += (_, _) => RefreshBattery();
        _batteryTimer.Start();

        RefreshBattery();          // lectura inicial
        UpdateIconAndTooltip();
    }

    private void OpenMenu()
    {
        if (_menu.Visible) { _menu.Hide(); return; }
        _menu.CurrentHz = _settings.LastHz;
        _menu.StartupEnabled = Startup.IsEnabled();
        RefreshBattery();          // on-demand al abrir el menu
        _menu.ShowAtCursor();
    }

    private void Apply(int hz)
    {
        switch (ScyroxDevice.Set(hz))
        {
            case ScyroxDevice.SendResult.Ok:
                _settings.LastHz = hz;
                _settings.Save();
                _menu.CurrentHz = hz;
                UpdateIconAndTooltip();
                _menu.Invalidate();
                Notify($"Polling rate: {hz} Hz", ToolTipIcon.Info);
                break;

            case ScyroxDevice.SendResult.Asleep:
                Notify("Mouse dormido o desconectado — movelo y probá de nuevo", ToolTipIcon.Warning);
                break;

            case ScyroxDevice.SendResult.NotFound:
                Notify("Dongle no encontrado", ToolTipIcon.Error);
                break;

            case ScyroxDevice.SendResult.SendFailed:
                Notify("No se pudo enviar — ¿mouse encendido?", ToolTipIcon.Error);
                break;
        }
    }

    private void ToggleStartup()
    {
        try
        {
            Startup.SetEnabled(!Startup.IsEnabled());
            _menu.StartupEnabled = Startup.IsEnabled();
            _menu.Invalidate();
        }
        catch
        {
            Notify("No se pudo cambiar el inicio con Windows", ToolTipIcon.Error);
        }
    }

    // ---- deteccion de carga / reconexion ----

    private void OnDeviceChanged()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private void EvaluateLink()
    {
        var newLink = ScyroxDevice.DetectLink();
        if (newLink == _link) return;

        var old = _link;
        _link = newLink;

        if (newLink == ScyroxDevice.Link.Wired)
        {
            // Empezo a cargar (paso a cableado).
            RefreshBattery();
            UpdateIconAndTooltip();
            Notify("⚡ Cargando", ToolTipIcon.Info);
        }
        else if (newLink == ScyroxDevice.Link.Wireless)
        {
            // Volvio a wireless. Si venia de cargar y estaba en 4000, forzar 500.
            if (old == ScyroxDevice.Link.Wired && _settings.LastHz == 4000)
            {
                if (ScyroxDevice.Set(500) == ScyroxDevice.SendResult.Ok)
                {
                    _settings.LastHz = 500;
                    _settings.Save();
                    _menu.CurrentHz = 500;
                    Notify("Desconectaste el cable — volví a 500 Hz", ToolTipIcon.Info);
                }
            }
            RefreshBattery();
            UpdateIconAndTooltip();
        }
        else
        {
            // Desconectado.
            _battery = null;
            UpdateIconAndTooltip();
        }
        _menu.Invalidate();
    }

    // ---- bateria / tooltip / icono ----

    private void RefreshBattery()
    {
        _battery = ScyroxDevice.QueryBattery();
        _menu.BatteryPercent = _battery?.Percent;
        _menu.Charging = _battery?.Charging ?? false;

        if (_battery != null && !_battery.Charging)
        {
            if (_battery.Percent < 15 && !_lowNotified)
            {
                Notify($"Batería baja: {_battery.Percent}%", ToolTipIcon.Warning);
                _lowNotified = true;
            }
            else if (_battery.Percent >= 15)
            {
                _lowNotified = false;
            }
        }
        else if (_battery?.Charging == true)
        {
            _lowNotified = false; // al cargar, se rearma el aviso
        }

        UpdateIconAndTooltip();
    }

    private void UpdateIconAndTooltip()
    {
        bool charging = _battery?.Charging ?? false;
        var theme = Theme.Current();

        var newIcon = IconFactory.Create(charging, theme.ChargeCircle);
        _tray.Icon = newIcon;
        _currentIcon?.Dispose();
        _currentIcon = newIcon;

        string tip;
        if (_link == ScyroxDevice.Link.None)
        {
            tip = "Scyrox V8 — desconectado";
        }
        else
        {
            tip = $"Scyrox V8 — {_settings.LastHz} Hz";
            if (_battery != null)
            {
                tip += $" — 🔋 {_battery.Percent}%";
                if (_battery.Charging) tip += " ⚡ cargando";
            }
        }
        if (tip.Length > 63) tip = tip.Substring(0, 63);
        _tray.Text = tip;
    }

    private void Notify(string text, ToolTipIcon icon)
    {
        _tray.BalloonTipTitle = "Scyrox V8";
        _tray.BalloonTipText = text;
        _tray.BalloonTipIcon = icon;
        _tray.ShowBalloonTip(2000);
    }

    private void ExitApp()
    {
        _batteryTimer.Stop();
        _debounce.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _watcher.Dispose();
        _currentIcon?.Dispose();
        ExitThread();
    }
}
