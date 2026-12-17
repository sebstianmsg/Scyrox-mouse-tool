# Scyrox V8 — Polling Rate Tray

App mínima de bandeja del sistema (Windows) para el mouse **Scyrox V8**
(firmware v2.22, dongle 8K): elegís **dos frecuencias** de una lista fija de 7
(125 · 250 · 500 · 1000 · 2000 · 4000 · 8000 Hz) para la píldora y cambiás entre
ellas al instante; muestra la **batería real** y detecta la **carga**.

- Sin ventana: solo un ícono (el logo **V8**) al lado del reloj.
- **0% CPU en reposo**: la detección de conexión/carga es *event-driven*
  (`WM_DEVICECHANGE`). El único trabajo de fondo es un refresco de batería cada 5 min.
- El dispositivo se abre solo al enviar/leer y se cierra enseguida.

## Panel (click izquierdo o derecho sobre el ícono)

**Modo normal** (tarjeta cerrada):

```
 ⚙ ^                    90% ⚡ 🔋   <- engranaje+flecha (izq); batería (+⚡ si carga) a la der
 ─────────────────────────────
 [   500 Hz    |    4000 Hz   ]    <- píldora: menor=verde (izq), mayor=azul (der)
 ─────────────────────────────
 ⏻                        ⎋ Salir
```

**Modo edición** (el engranaje despliega el panel hacia arriba; la flecha gira):

```
 ┌───────────────────────────┐
 │ Polling Rate              │
 │ [125][250][500][1000]     │   <- grilla de 7 botones
 │ [2000][4000][8000]        │
 └───────────────────────────┘
          (8 px de separación)
 ⚙ v                    90% 🔋
 ─────────────────────────────
 [ ⌇ 500 Hz ⌇ |   4000 Hz    ]    <- borde punteado; lado en edición resaltado
 ─────────────────────────────
 ⏻                        ⎋ Salir
```

- La **píldora** muestra el par elegido y aplica esa frecuencia al tocar un lado.
  El menor va siempre a la izquierda (verde), el mayor a la derecha (azul).
- **Elegir el par** (dos pasos, dentro del modo edición):
  1. Tocá el **engranaje** → se abre el panel *Polling Rate* (por defecto queda
     seleccionado el lado izquierdo).
  2. Tocá un lado de la píldora para elegir cuál editás, y luego un valor del panel.
     - El valor que ocupa el **otro lado** aparece deshabilitado (no se repite).
     - Si el valor rompe el orden, los lados se **intercambian** solos para mantener
       menor=izquierda / mayor=derecha.
     - Si editás el lado **activo**, la nueva frecuencia se **aplica al mouse** en el acto;
       si editás el inactivo, solo se guarda.
  3. Salí con el engranaje, **Esc** o click afuera → se guarda en `scyroxtray.json`.
- **Límite en cableado:** con el cable conectado, `2000/4000/8000` quedan **grises y no
  clickeables** (el mouse solo acepta hasta 1000 Hz por cable).
- El botón **⏻** activa/desactiva *Iniciar con Windows* (clave `Run` en `HKCU`);
  se pone verde con un badge cuando está activo.
- Tema **claro/oscuro** automático según Windows.
- Se cierra solo al hacer click fuera. Esquinas redondeadas + sombra.

### Estado persistido vs. real

- Se guardan **`Low` / `High` / `Active`** (el par elegido y cuál está aplicado).
  Migra el formato viejo `{ "LastHz": X }` → par `500/4000`, activo `X`.
- El valor que el mouse **tiene realmente** (`AppliedHz`) es aparte: si por cable se
  cae a 1000 Hz, o si cambiaste la frecuencia desde scyrox.net, la píldora muestra ese
  valor real ("Actual: N Hz" / "1000 Hz (cable)") sin marcar ningún lado hasta que toques uno.
  El tooltip del ícono siempre refleja `AppliedHz`.

## Funciones

| Función | Detalle |
|---|---|
| **Cambio de polling** | Secuencia exacta: `03` (previo) → esperar ~20 ms → `07` (valor elegido). Tras enviar, confirma con `0x08`; si no coincide, no cambia el estado. |
| **Chequeo "despierto"** | Antes de cambiar envía `0x03`; si `inBuf[6] ≠ 1` avisa "Mouse dormido…" y no manda el `07`. |
| **Batería real** | Comando `0x04`: voltaje (mV) → % con la tabla exacta de scyrox.net. |
| **Detección de carga** | Al conectar el cable, el mouse pasa a modo cableado (PID `0xF5F6`); se muestra el **rayo** en el panel y en el ícono. |
| **Auto-bajar al cablear** | Al conectar el cable: si el **menor del par** es ≤ 1000 Hz, se aplica ese valor; si el par es todo > 1000 Hz, se aplica **1000 Hz** ("1000 Hz (cable)"). Al volver a wireless se reaplica el menor del par. |
| **Tooltip** | `Scyrox V8 | 4000 Hz | 🔋 97% ⚡` (muestra la frecuencia **real**; agrega "(cable)" si está capado y "(alto consumo)" a 8000 Hz). |
| **Aviso batería baja** | Notificación única cuando baja de 15%; se rearma al subir o al cargar. |
| **Modo real al iniciar** | Lee el polling actual por flash (`0x08 ReadFlashData`); si da un valor fuera del par (cambiado desde scyrox.net) **no escribe nada** y muestra el real. Si no responde, usa `scyroxtray.json`. |
| **Cuidado del flash** | `0x07` escribe en la memoria del mouse: nunca se reescribe si ya está en el valor pedido, y los eventos de cable tienen debounce de ~1 s. |

El par elegido se guarda en `scyroxtray.json` junto al exe (`Low` / `High` / `Active`).

## Frecuencias soportadas

Las 7 frecuencias van **hardcodeadas** como constantes `byte[]` (no se generan en
runtime) y se validan con el *assert* de checksum al arrancar. Los bytes `byte5`/`byte6`
salen de la fórmula del web driver de scyrox.net, que se usa **solo para documentar el
origen**:

```
byte5 = Hz <= 1000 ? 1000 / Hz : Hz / 2000 * 16
byte6 = 0x55 - byte5
```

| Hz   | byte5 | byte6 |
|------|-------|-------|
| 125  | 0x08  | 0x4D  |
| 250  | 0x04  | 0x51  |
| 500  | 0x02  | 0x53  |
| 1000 | 0x01  | 0x54  |
| 2000 | 0x10  | 0x45  |
| 4000 | 0x20  | 0x35  |
| 8000 | 0x40  | 0x15  |

La lectura inversa (`0x08 ReadFlashData`) decodifica
`Hz = byte5 ≥ 16 ? byte5 / 16 * 2000 : 1000 / byte5`, válida solo si
`byte6 == 0x55 - byte5` y el resultado está en la lista; si no, se ignora (fallback al JSON).

> **Límites conocidos:** se asume **dongle 8K** (los 7 valores válidos en wireless).
> En **cableado** el máximo real es **1000 Hz**. Con un dongle no-8K (type 1 = 4K)
> podrías elegir 8000 y no aplicarse — queda como spec futura. A **8000 Hz** la
> autonomía de batería baja bastante respecto a 4000.

## Protocolo (resumen)

OUTPUT report, reportId `0x08`, 16 bytes de payload (buffer de 17 en Windows:
`[0x08] + 16 bytes`). Interfaz: collection `FF02/0x02`, la única con
`GetMaxOutputReportLength() == 17` y output report con `ReportID 0x08`.
Nunca se escribe en el mouse ni en la consumer (`0x0C/0x01`).

- VID `0x3554`. PID `0xF5F7` (dongle/wireless) o `0xF5F6` (cableado/cargando).
- Checksum de todo comando: `(0x08 + suma de los 16 bytes) & 0xFF == 0x55`.
  Al arrancar se valida con un *assert* para las **7 frecuencias** (se envían
  **exactamente** los bytes de la tabla de arriba, no se generan).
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
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- 1000    # pone 1000 Hz (uno de los 7)
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- 8000    # pone 8000 Hz
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- all      # recorre las 7 y restaura la inicial
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- diag    # 0x03 online, 0x04 batería, 0x08 flash
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- status  # dump crudo del 0x03
  ```
  - Acepta solo los **7 valores**; cualquier otro los lista y no envía nada.
  - Tras setear, **relee con `0x08`** e imprime `byte5/byte6` esperado vs. leído con `OK`/`FAIL`.
  - `all` recorre las 7 en orden, imprime una tabla `Hz / esperado / leído / OK-FAIL`
    y al final restaura la frecuencia que había al empezar.
  - En **cableado** (PID `0xF5F6`), pedir `2000/4000/8000` se rechaza con
    "> 1000 Hz solo en wireless" sin enviar nada.
  - Conviene correr `HidSend all` en wireless después de **actualizar el firmware**
    del mouse/dongle: si alguna frecuencia da `FAIL`, el protocolo cambió y hay que
    re-capturar los bytes antes de usar la app.

## Adaptar al Scyrox V6 (pendiente / futuro)

La app está **hardcodeada** para el V8: PIDs `0xF5F7`/`0xF5F6`, los bytes de
polling del firmware 2.22 (7 frecuencias, hasta 8000 Hz en wireless). Es muy probable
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
