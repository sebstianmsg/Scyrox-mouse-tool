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

    // Runtime: lo que el mouse tiene realmente (no se persiste).
    private int _appliedHz;
    private bool _wiredCapped; // cableado limitado a 1000 Hz por par > 1000

    // Modelo detectado (0x01). Solo en memoria; default hasta la primera respuesta valida.
    private string _modelName = ScyroxDevice.UnknownModel;
    private bool _modelPending;   // hay que (re)detectar el modelo
    // DPI, LOD y Sleep: siempre se leen del mouse, no se persisten.
    private MouseSettings? _mouseSettings;   // null: sin lectura valida, no se escribe
    private bool _settingsWritable;          // modelo confirmado y validado
    private bool _wasOnline;      // estado online previo (para 1 intento por transicion offline->online)

    public TrayApp()
    {
        _settings = Settings.Load();

        _menu = new MenuForm { StartupEnabled = Startup.IsEnabled() };
        _menu.ApplyHz = ApplyHz;
        _menu.PairChanged += SavePair;
        _menu.SettingsRequested += LoadSettings;
        _menu.OptionSelected += ApplyOption;
        _menu.StartupToggled += ToggleStartup;
        _menu.ExitRequested += ExitApp;

        _tray = new NotifyIcon { Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button is MouseButtons.Left or MouseButtons.Right)
                OpenMenu();
        };

        // Modo real por flash (0x08). Si devuelve un valor fuera del par, NO se escribe
        // nada al mouse (no pisar un cambio hecho desde scyrox.net); se muestra el real.
        _link = ScyroxDevice.DetectLink();
        int? real = ScyroxDevice.ReadFlashMode();
        if (real.HasValue)
        {
            _appliedHz = real.Value;
            if (real.Value == _settings.Low || real.Value == _settings.High)
            {
                _settings.Active = real.Value; // reflejar el lado realmente activo
                _settings.Save();
            }
        }
        else
        {
            _appliedHz = _settings.Active; // fallback al JSON
        }
        _wiredCapped = _link == ScyroxDevice.Link.Wired && IsCapped(_appliedHz);
        PushStateToMenu();

        // Deteccion de conexion/carga: event-driven (sin polling).
        _watcher = new DeviceWatcher();
        _watcher.Changed += OnDeviceChanged;

        // Debounce de los eventos de dispositivo (llegan en rafaga).
        _debounce = new System.Windows.Forms.Timer { Interval = 1000 };
        _debounce.Tick += (_, _) => { _debounce.Stop(); EvaluateLink(); };

        // Unica tarea en segundo plano: refrescar bateria cada 5 min.
        _batteryTimer = new System.Windows.Forms.Timer { Interval = 5 * 60 * 1000 };
        _batteryTimer.Tick += (_, _) => { RefreshBattery(); MaybeDetectModelDeferred(); };
        _batteryTimer.Start();

        _modelPending = true;      // detectar el modelo al iniciar
        RefreshBattery();          // lectura inicial
        MaybeDetectModelDeferred();// si el mouse esta online, detecta el modelo ya
        UpdateIconAndTooltip();
    }

    private static bool IsCapped(int appliedHz) => appliedHz == ScyroxDevice.WiredMaxHz;

    private void PushStateToMenu()
    {
        _menu.Low = _settings.Low;
        _menu.High = _settings.High;
        _menu.Active = _settings.Active;
        _menu.AppliedHz = _appliedHz;
        _menu.Wired = _link == ScyroxDevice.Link.Wired;
        _menu.WiredCapped = _wiredCapped;
    }

    private void OpenMenu()
    {
        if (_menu.Visible) { _menu.Hide(); return; }
        PushStateToMenu();
        _menu.StartupEnabled = Startup.IsEnabled();
        RefreshBattery();          // on-demand al abrir el menu
        _menu.ShowAtCursor();
        MaybeDetectModelDeferred();// despues de mostrar: no demora la apertura
    }

    /// <summary>
    /// Aplica una frecuencia al mouse. Devuelve true solo si se confirmo (0x03 despierto,
    /// envio OK y, si el 0x08 posterior responde, coincide). Ante fallo/dormido no cambia
    /// AppliedHz ni Active y notifica el error.
    /// </summary>
    private bool ApplyHz(int hz)
    {
        if (_link == ScyroxDevice.Link.Wired && hz > ScyroxDevice.WiredMaxHz)
        {
            Notify("> 1000 Hz solo en modo inalámbrico", ToolTipIcon.Warning);
            return false;
        }
        if (_appliedHz == hz) return true; // ya aplicado: no reescribir (desgaste de flash)

        switch (ScyroxDevice.Set(hz))
        {
            case ScyroxDevice.SendResult.Ok:
                // Confirmar con 0x08 si responde; si no confirma el valor, es fallo.
                int? confirm = ScyroxDevice.ReadFlashMode();
                if (confirm.HasValue && confirm.Value != hz)
                {
                    Notify("No se pudo confirmar la frecuencia en el mouse", ToolTipIcon.Error);
                    return false;
                }
                _appliedHz = hz;
                _wiredCapped = false;
                _settings.Active = hz;
                _settings.Save();
                _menu.AppliedHz = hz;
                UpdateIconAndTooltip();
                _menu.Invalidate();
                Notify($"Polling rate: {hz} Hz", ToolTipIcon.Info);
                return true;

            case ScyroxDevice.SendResult.Asleep:
                Notify("Mouse dormido o desconectado — movelo y probá de nuevo", ToolTipIcon.Warning);
                return false;

            case ScyroxDevice.SendResult.NotFound:
                Notify("Dongle no encontrado", ToolTipIcon.Error);
                return false;

            default:
                Notify("No se pudo enviar — ¿mouse encendido?", ToolTipIcon.Error);
                return false;
        }
    }

    /// <summary>Persiste el par elegido (Low/High/Active) desde el estado del menu.</summary>
    private void SavePair()
    {
        _settings.Low = _menu.Low;
        _settings.High = _menu.High;
        _settings.Active = _menu.Active;
        _settings.Save();
        UpdateIconAndTooltip();
    }

    // ---- DPI, LOD y Sleep ----

    /// <summary>
    /// Lee los valores del mouse al abrir el panel. Si falla, las filas quedan sin marcar y se
    /// reintenta al volver a abrirlo. Con el modelo pendiente, hace un intento de deteccion.
    /// </summary>
    private void LoadSettings()
    {
        _mouseSettings = null;
        var result = ScyroxDevice.ReadSettings();
        if (result.Status == ScyroxDevice.SettingsStatus.Ok)
        {
            _mouseSettings = result.Settings;
            if (_modelPending) ApplyModelResult(ScyroxDevice.QueryModel());
        }
        PushSettingsToMenu();
    }

    private bool CanWrite(SettingRow row) =>
        _mouseSettings != null && _settingsWritable && ScyroxDevice.IsRowWritable(row, _link);

    private void PushSettingsToMenu()
    {
        _menu.DpiEnabled = CanWrite(SettingRow.Dpi);
        _menu.LodEnabled = CanWrite(SettingRow.Lod);
        _menu.SleepEnabled = CanWrite(SettingRow.Sleep);
        _menu.SetSettings(_mouseSettings);
    }

    /// <summary>Aplica una opcion del panel. Se marca solo despues de que el mouse la confirme.</summary>
    private void ApplyOption(SettingRow row, int value)
    {
        if (!CanWrite(row)) return;

        var (result, text) = row switch
        {
            SettingRow.Dpi => (ScyroxDevice.SetDpi(value), $"DPI: {value}"),
            SettingRow.Lod => (ScyroxDevice.SetLod(value), FormattableString.Invariant($"LOD: {value / 10.0} mm")),
            _ => (ScyroxDevice.SetSleep(value), $"Sleep: {value} min"),
        };

        if (result.Status == ScyroxDevice.SettingsStatus.Ok)
        {
            _mouseSettings = result.Settings;
            PushSettingsToMenu();
            if (result.Wrote) Notify(text, ToolTipIcon.Info);
            return;
        }

        bool reload = false; // tras una escritura sin confirmar no se sabe que quedo en el mouse
        switch (result.Status)
        {
            case ScyroxDevice.SettingsStatus.Asleep: // no se escribio nada: lo leido sigue valiendo
                Notify("Mouse dormido o desconectado — movelo y probá de nuevo", ToolTipIcon.Warning);
                return;
            case ScyroxDevice.SettingsStatus.NotFound:
                Notify("Dongle no encontrado", ToolTipIcon.Error);
                break;
            case ScyroxDevice.SettingsStatus.NotWritable:
                _settingsWritable = false;
                Notify("Este mouse no permite cambiar ese ajuste desde la app", ToolTipIcon.Warning);
                break;
            case ScyroxDevice.SettingsStatus.SleepReverted:
                reload = true;
                Notify("No se pudo cambiar Sleep — se restauró el valor anterior", ToolTipIcon.Error);
                break;
            case ScyroxDevice.SettingsStatus.SleepPartial:
                reload = true;
                Notify("Sleep quedó a medias y no se pudo restaurar — volvé a elegir un valor", ToolTipIcon.Error);
                break;
            case ScyroxDevice.SettingsStatus.NotConfirmed:
                reload = true;
                Notify("No se pudo confirmar el cambio en el mouse", ToolTipIcon.Error);
                break;
            case ScyroxDevice.SettingsStatus.SendFailed:
                reload = true;
                Notify("No se pudo enviar — ¿mouse encendido?", ToolTipIcon.Error);
                break;
            default: // NoResponse, BadData: fallo la lectura previa, no se escribio nada
                Notify("No se pudo leer el mouse — no se cambió nada", ToolTipIcon.Error);
                break;
        }

        if (reload)
        {
            LoadSettings();
        }
        else
        {
            _mouseSettings = null;
            PushSettingsToMenu();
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

        _link = newLink;

        // Conexion / cambio de PID / desconexion: hay que (re)detectar el modelo.
        // Hasta confirmarlo no se escribe DPI, LOD ni Sleep, aunque _modelName se conserve.
        _modelPending = true;
        _wasOnline = false;
        _settingsWritable = false;
        _mouseSettings = null;

        if (newLink == ScyroxDevice.Link.Wired)
        {
            // Al cablear: si Low <= 1000 se aplica Low (Active=Low); si Low > 1000 se aplica
            // 1000 (limite cable), Active NO cambia y el menu muestra "1000 Hz (wired)".
            bool capped = _settings.Low > ScyroxDevice.WiredMaxHz;
            int target = capped ? ScyroxDevice.WiredMaxHz : _settings.Low;

            if (_appliedHz == target)
            {
                _wiredCapped = capped;
                Notify("⚡ Cargando", ToolTipIcon.Info);
            }
            else if (TrySetWithSettle(target))
            {
                _appliedHz = target;
                _wiredCapped = capped;
                if (!capped)
                {
                    _settings.Active = target; // Active = Low
                    _settings.Save();
                }
                Notify(capped
                    ? "⚡ Cargando — 1000 Hz (límite del cable)"
                    : $"⚡ Cargando — {target} Hz", ToolTipIcon.Info);
            }
            else
            {
                Notify("⚡ Cargando — no se pudo ajustar la frecuencia", ToolTipIcon.Error);
            }
            RefreshBattery();
        }
        else if (newLink == ScyroxDevice.Link.Wireless)
        {
            // Volvio a wireless: se aplica Low y Active = Low.
            int target = _settings.Low;
            _wiredCapped = false;
            if (_appliedHz != target)
            {
                if (TrySetWithSettle(target))
                {
                    _appliedHz = target;
                    _settings.Active = target;
                    _settings.Save();
                }
                else
                {
                    Notify("No se pudo ajustar la frecuencia al reconectar", ToolTipIcon.Error);
                }
            }
            else
            {
                _settings.Active = target;
                _settings.Save();
            }
            RefreshBattery();
        }
        else
        {
            // Desconectado.
            _battery = null;
        }

        // Deteccion activa tras aplicar los Hz (solo si hay enlace). No bloquea el cambio
        // de Hz ni la bateria: ya se hicieron arriba.
        if (newLink != ScyroxDevice.Link.None)
            TryDetectModelAfterHz();

        PushStateToMenu();
        PushSettingsToMenu();
        UpdateIconAndTooltip();
        _menu.Invalidate();
    }

    /// <summary>
    /// Escribe una frecuencia tras un asentamiento del enlace: espera ~500 ms antes del
    /// primer intento y reintenta una vez a los 1000 ms si falla (carrera al cambiar el PID).
    /// </summary>
    private static bool TrySetWithSettle(int hz)
    {
        Thread.Sleep(500);
        if (ScyroxDevice.Set(hz) == ScyroxDevice.SendResult.Ok) return true;
        Thread.Sleep(1000);
        return ScyroxDevice.Set(hz) == ScyroxDevice.SendResult.Ok;
    }

    // ---- deteccion de modelo (0x01) ----

    /// <summary>
    /// Aplica el resultado de una deteccion: solo ante Status == Ok reemplaza el nombre
    /// visible (incluido el caso par desconocido -> "Scyrox Mouse"), apaga _modelPending y
    /// refresca el tooltip. Ante NoResponse/BadChecksum/NotFound conserva el nombre actual.
    /// </summary>
    private bool ApplyModelResult(ScyroxDevice.ModelInfo info)
    {
        if (info.Status != ScyroxDevice.ModelStatus.Ok) return false;
        _modelName = info.Name;
        _modelPending = false;
        _settingsWritable = ScyroxDevice.IsSettingsWritable(info);
        UpdateIconAndTooltip();
        return true;
    }

    /// <summary>
    /// Deteccion activa tras aplicar los Hz: el settle de ~500 ms ya lo hizo TrySetWithSettle,
    /// asi que intenta de una y reintenta 1 vez. Corre en el hilo de UI, sin timers nuevos.
    /// </summary>
    private void TryDetectModelAfterHz()
    {
        if (ApplyModelResult(ScyroxDevice.QueryModel())) return;
        Thread.Sleep(500);
        ApplyModelResult(ScyroxDevice.QueryModel());
    }

    /// <summary>
    /// Reintento diferido: un solo intento de QueryModel() en la transicion offline->online,
    /// montado sobre el ultimo RefreshBattery(). Si el mouse nunca responde (p. ej. con cable),
    /// la UI no paga un timeout en cada refresco.
    /// </summary>
    private void MaybeDetectModelDeferred()
    {
        bool online = _battery?.Connected == true; // null = offline
        if (_modelPending && !_wasOnline && online)
            ApplyModelResult(ScyroxDevice.QueryModel());
        _wasOnline = online;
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
            tip = $"{_modelName} | desconectado";
        }
        else
        {
            // El tooltip muestra AppliedHz (lo real), no la preferencia Active.
            tip = _wiredCapped
                ? $"{_modelName} | {_appliedHz} Hz (cable)"
                : $"{_modelName} | {_appliedHz} Hz";
            if (_appliedHz == 8000) tip += " (alto consumo)";
            if (_battery != null)
            {
                tip += $" | 🔋 {_battery.Percent}%";
                if (_battery.Charging) tip += " ⚡";
            }
        }
        if (tip.Length > 63) tip = tip.Substring(0, 63);
        _tray.Text = tip;
    }

    private void Notify(string text, ToolTipIcon icon)
    {
        _tray.BalloonTipTitle = _modelName;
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
