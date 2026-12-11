# Scyrox V8 — Polling Rate Tray

App mínima de bandeja del sistema (Windows) para el mouse **Scyrox V8**
(firmware v2.22, dongle 8K): cambia el polling rate entre **500 Hz** y **4000 Hz**,
muestra la **batería real** y detecta la **carga**.

- Sin ventana: solo un ícono (el logo **V8**) al lado del reloj.
- **0% CPU en reposo**: la detección de conexión/carga es *event-driven*
  (`WM_DEVICECHANGE`). El único trabajo de fondo es un refresco de batería cada 5 min.
- El dispositivo se abre solo al enviar/leer y se cierra enseguida.

## Panel (click izquierdo o derecho sobre el ícono)

```
  97%  🔋        ⏻        <- batería (+ ⚡ rayo si está cargando) y botón "Iniciar con Windows"
 ───────────────────
 [ 500 Hz | 4000 Hz ]     <- toggle; verde = 500, azul = 4000
 ───────────────────
  ⎋ Salir
```

- El **toggle** 500/4000 cambia el polling rate al instante.
- El botón **⏻** activa/desactiva *Iniciar con Windows* (clave `Run` en `HKCU`);
  se pone verde con un badge cuando está activo.
- Tema **claro/oscuro** automático según Windows.
- Se cierra solo al hacer click fuera. Esquinas redondeadas + sombra.

## Funciones

| Función | Detalle |
|---|---|
| **Cambio de polling** | Secuencia exacta: `03` (previo) → esperar ~20 ms → `07` (500/4000). |
| **Chequeo "despierto"** | Antes de cambiar envía `0x03`; si `inBuf[6] ≠ 1` avisa "Mouse dormido…" y no manda el `07`. |
| **Batería real** | Comando `0x04`: voltaje (mV) → % con la tabla exacta de scyrox.net. |
| **Detección de carga** | Al conectar el cable, el mouse pasa a modo cableado (PID `0xF5F6`); se muestra el **rayo** en el panel y en el ícono, y el tooltip dice "⚡ cargando". |
| **Auto-500 al volver** | Al desconectar el cable (vuelve a wireless), si estaba en 4000 → fuerza **500 Hz**. |
| **Tooltip** | `Scyrox V8 — 4000 Hz — 🔋 97%` (+ `⚡ cargando`). |
| **Aviso batería baja** | Notificación única cuando baja de 15%; se rearma al subir o al cargar. |
| **Modo real al iniciar** | Lee el polling actual por flash (`0x08 ReadFlashData`); si no responde, usa el guardado en `scyroxtray.json`. |

La última elección se guarda en `scyroxtray.json` junto al exe.

## Protocolo (resumen)

OUTPUT report, reportId `0x08`, 16 bytes de payload (buffer de 17 en Windows:
`[0x08] + 16 bytes`). Interfaz: collection `FF02/0x02`, la única con
`GetMaxOutputReportLength() == 17` y output report con `ReportID 0x08`.
Nunca se escribe en el mouse ni en la consumer (`0x0C/0x01`).

- VID `0x3554`. PID `0xF5F7` (dongle/wireless) o `0xF5F6` (cableado/cargando).
- Checksum de todo comando: `(0x08 + suma de los 16 bytes) & 0xFF == 0x55`.
  Al arrancar se valida con un *assert* (se envían **exactamente** los bytes
  capturados, no se generan).
- Índices de respuesta: HidSharp devuelve el buffer **con** reportId en `[0]`,
  así que `byteN del JS == inBuf[N+1]`. Conectado = `inBuf[6]`;
  cargando = `inBuf[7]`; voltaje mV = `(inBuf[8] << 8) + inBuf[9]`.

## Build

Requiere el **SDK de .NET** (probado con SDK 11, target `net10.0-windows`).

```powershell
# Desarrollo
dotnet run --project app\ScyroxTray\ScyroxTray.csproj -c Release
```

## Publicar single-file

```powershell
dotnet publish app\ScyroxTray\ScyroxTray.csproj -c Release
```

Queda en:

```
app\ScyroxTray\bin\Release\net10.0-windows\win-x64\publish\ScyroxTray.exe
```

Es **self-contained** (no requiere .NET en la PC destino), por eso pesa ~50 MB.
Para un exe chico, si ya tenés el runtime .NET 10 Desktop, poné
`<SelfContained>false</SelfContained>` en el `.csproj` y volvé a publicar.

### Nota: ícono viejo en la config de Windows

Si en *Configuración → Barra de tareas → Otros íconos* aparece un ícono viejo,
es la **caché de la bandeja** de Windows, no afecta nada. Se refresca reiniciando
el Explorador (`Stop-Process -Name explorer -Force`) o con un reinicio.

## Herramientas de diagnóstico (`tools/`)

- `tools/HidList` — lista **todos** los HID con VID `0x3554` (cualquier PID):
  path, PID, usage page/usage y longitudes máximas de report. Útil para
  identificar la interfaz de control y el PID en modo cableado.
- `tools/HidSend` — pruebas por consola:
  ```powershell
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- 4000   # pone 4000 Hz
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- 500     # pone 500 Hz
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- diag    # 0x03 online, 0x04 batería, 0x08 flash
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- status  # dump crudo del 0x03
  ```

## Adaptar al Scyrox V6 (pendiente / futuro)

La app está **hardcodeada** para el V8: PIDs `0xF5F7`/`0xF5F6`, los bytes de
polling capturados del firmware 2.22, y el máximo de 4000 Hz. Es muy probable
que el **V6 use otro PID y/o otra estructura de comandos**, así que tal cual
**no funcionaría**. Pasos para verificarlo y, si da, generalizar:

1. **Enumerar** en la PC con el V6: correr `tools/HidList` y anotar VID/PID y
   la interfaz de control (la que tenga `MaxOutput == 17` y reportId `0x08`,
   o la que corresponda).
2. **Capturar el protocolo** del V6 desde scyrox.net (WebHID): comandos de
   polling (y sus valores de byte5/byte6), batería (`0x04`?) y online (`0x03`?).
   Verificar el checksum (¿sigue siendo `… & 0xFF == 0x55`?).
3. **Comparar** con el V8:
   - Si PID distinto pero mismos comandos → basta con parametrizar los PIDs.
   - Si cambian los bytes/checksum → agregar un "perfil" por modelo.
4. Idea de diseño: extraer un `DeviceProfile` (PIDs + comandos + conversión de
   batería + máximos soportados) y elegir el perfil según el VID/PID detectado,
   para soportar V6 y V8 con el mismo ejecutable.

Validar siempre primero con `tools/HidSend` (modo `diag`) antes de tocar la app.
