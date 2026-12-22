# Scyrox V8 — Polling Rate Tray

App mínima de bandeja del sistema (Windows) para el mouse **Scyrox V8**
(firmware v2.22, dongle 8K): elegís **dos frecuencias** de una lista fija de 7
(125 · 250 · 500 · 1000 · 2000 · 4000 · 8000 Hz) para la píldora y cambiás entre
ellas al instante; muestra la **batería real** y detecta la **carga**. Desde el panel
**Settings** también cambiás el **DPI**, el **LOD** y el **Sleep** del mouse.

- Sin ventana: solo un ícono (el logo **V8**) al lado del reloj.
- **0% CPU en reposo**: la detección de conexión/carga es *event-driven*
  (`WM_DEVICECHANGE`). El único trabajo de fondo es un refresco de batería cada 5 min.
- El dispositivo se abre solo al enviar/leer y se cierra enseguida.

## Panel (click izquierdo o derecho sobre el ícono)

**Modo normal** (tarjeta cerrada):

```
 ⚙ Settings ^           ⚡ 90% 🔋   <- botón Settings (izq); batería (+⚡ si carga) a la der
 ─────────────────────────────
 [   500 Hz    |    4000 Hz   ]    <- píldora: menor=verde (izq), mayor=azul (der)
 ─────────────────────────────
 ⏻                        ⎋ Exit
```

**Modo edición** (el botón Settings despliega el panel hacia arriba; la flecha gira):

```
 ┌───────────────────────────┐
 │ Settings                  │
 │ Polling [125][250][500][1000]
 │ Rate    [2000][4000][8000]│   <- par de la píldora
 │ ───────────────────────── │
 │ DPI     [400][800][1600][3200]
 │ ───────────────────────── │
 │ LOD     [0.7][1][2] mm    │
 │ ───────────────────────── │
 │ Sleep   [1][5][10][30] min│
 └───────────────────────────┘
          (8 px de separación)
 ⚙ Settings v           90% 🔋
 ─────────────────────────────
 [ ⌇ 500 Hz ⌇ |   4000 Hz    ]    <- borde punteado; lado en edición resaltado
 ─────────────────────────────
 ⏻                        ⎋ Exit
```

- La **píldora** muestra el par elegido y aplica esa frecuencia al tocar un lado.
  El menor va siempre a la izquierda (verde), el mayor a la derecha (azul).
- **Elegir el par** (dos pasos, dentro del modo edición):
  1. Tocá **Settings** → se abre el panel (por defecto queda seleccionado el lado
     izquierdo).
  2. Tocá un lado de la píldora para elegir cuál editás, y luego un valor de *Polling Rate*.
     - El valor que ocupa el **otro lado** aparece deshabilitado (no se repite).
     - Si el valor rompe el orden, los lados se **intercambian** solos para mantener
       menor=izquierda / mayor=derecha.
     - Si editás el lado **activo**, la nueva frecuencia se **aplica al mouse** en el acto;
       si editás el inactivo, solo se guarda.
  3. Salí con el botón Settings, **Esc** o click afuera → se guarda en `scyroxtray.json`.
- **Límite en cableado:** con el cable conectado, `2000/4000/8000` quedan **grises y no
  clickeables** (el mouse solo acepta hasta 1000 Hz por cable).
- El botón **⏻** activa/desactiva *Iniciar con Windows* (clave `Run` en `HKCU`);
  se pone verde con un badge cuando está activo.
- Tema **claro/oscuro** automático según Windows.
- Se cierra solo al hacer click fuera. Esquinas redondeadas + sombra.
- **Fondo glass** dibujado por la app: al abrir el menú captura lo que hay detrás, lo
  desenfoca y lo tiñe. No depende de los efectos de transparencia de Windows, así que se
  mantiene con el **ahorro de batería**. Es una imagen fija mientras el menú está abierto,
  y queda solo en memoria hasta cerrarlo.
- Tipografía **Inter**, incluida en el exe bajo la SIL Open Font License
  (`app/ScyroxTray/Fonts/OFL.txt`).

### DPI, LOD y Sleep

- El mouse es la **única fuente** de estos valores: se leen cada vez que se abre el panel
  y no se guardan en `scyroxtray.json`. Si los cambiás desde scyrox.net o con el botón de
  DPI, se ven al volver a abrirlo.
- El valor actual aparece en **verde**. Un valor fuera de la lista no marca ninguna opción,
  pero podés tocar una para cambiarlo.
- Una opción se marca **solo después** de releerla del mouse. Si ya está aplicada, no se escribe.
- **DPI:** si otra etapa en uso ya tiene el valor elegido, se activa esa etapa (la primera
  que coincida). Si no la hay, se sobrescribe el DPI de la etapa activa.
- **Sleep** se guarda en dos direcciones. Si falla una de las dos escrituras, se intenta
  restaurar el valor anterior y se avisa.
- Si la lectura falla (por ejemplo, con el mouse dormido), las tres filas quedan sin marcar
  y no responden. Mové el mouse y volvé a abrir el panel. *Polling Rate* funciona igual.
- En el **V8** se pueden cambiar en inalámbrico y con cable. En el **V6**, o con un modelo
  sin detectar o desconocido, se muestran deshabilitadas (ver *Compatibilidad V8 / V6*).

### Estado persistido vs. real

- Se guardan **`Low` / `High` / `Active`** (el par elegido y cuál está aplicado).
  Migra el formato viejo `{ "LastHz": X }` → par `500/4000`, activo `X`.
- El valor que el mouse **tiene realmente** (`AppliedHz`) es aparte: si por cable se
  cae a 1000 Hz, o si cambiaste la frecuencia desde scyrox.net, la píldora muestra ese
  valor real ("Current: N Hz" / "1000 Hz (wired)") sin marcar ningún lado hasta que toques uno.
  El tooltip del ícono siempre refleja `AppliedHz`.

## Funciones

| Función | Detalle |
|---|---|
| **Cambio de polling** | Secuencia exacta: `03` (previo) → esperar ~20 ms → `07` (valor elegido). Tras enviar, confirma con `0x08`; si no coincide, no cambia el estado. |
| **Chequeo "despierto"** | Antes de cambiar envía `0x03`; si `inBuf[6] ≠ 1` avisa "Mouse dormido…" y no manda el `07`. |
| **Batería real** | Comando `0x04`: voltaje (mV) → % con la tabla exacta de scyrox.net. |
| **Detección de carga** | Al conectar el cable, el mouse pasa a modo cableado (PID `0xF5F6`); se muestra el **rayo** en el panel y en el ícono. |
| **Auto-bajar al cablear** | Al conectar el cable: si el **menor del par** es ≤ 1000 Hz, se aplica ese valor; si el par es todo > 1000 Hz, se aplica **1000 Hz** ("1000 Hz (wired)"). Al volver a wireless se reaplica el menor del par. |
| **Tooltip** | `Scyrox V8 | 4000 Hz | 🔋 97% ⚡` (el nombre es el **modelo detectado**; muestra la frecuencia **real**; agrega "(cable)" si está capado y "(alto consumo)" a 8000 Hz). |
| **Detección de modelo** | Comando `0x01`: identifica el modelo real (V8/V6) por el par `(cid, mid)` de la respuesta. El nombre aparece en el tooltip y en las notificaciones; por defecto `"Scyrox Mouse"` hasta la primera respuesta válida. No afecta Hz ni batería (ver más abajo). |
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

## Direcciones de DPI, LOD y Sleep

Se leen con `0x08` y se escriben con `0x07`, con el payload
`[cmd, 0, dirAlta, dirBaja, longitud, datos (máx. 10), checksum]`. A diferencia de las de
Polling Rate, estas tramas las arma una única función a partir de constantes
(`SettingsProtocol.cs`, compartido con `HidSend`) y se comparan al arrancar con tramas de
referencia.

| Ajuste | Dirección | Datos |
|---|---|---|
| Cantidad de etapas de DPI | 2 | `[n, 0x55 - n]` |
| Etapa activa (desde 0) | 4 | `[n, 0x55 - n]` |
| LOD | 10 | `[v, 0x55 - v]`: 0.7 mm = 3, 1 mm = 1, 2 mm = 2 |
| DPI de la etapa *n* | 12 + 4·*n* | 4 bytes que suman `0x55` (tabla de abajo) |
| Sleep | 173 y 183 | `[v, 0x55 - v]`: 1 min = 6, 5 = 30, 10 = 60, 30 = 180 |

| DPI | Datos |
|------|-------------|
| 400  | `07 07 00 47` |
| 800  | `0F 0F 00 37` |
| 1600 | `1F 1F 00 17` |
| 3200 | `3F 3F 00 D7` |

Si una respuesta no pasa la validación (checksum, dirección, longitud, complementos, 1 a 8
etapas y etapa activa en uso), la lectura entera se descarta y la app **no escribe**.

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

### Detección de modelo (`0x01`)

Comando `0x01` (EncryptionData / handshake). Se envía un **desafío fijo propio**
(`12-34-56-78`; scyrox.net manda 4 bytes aleatorios en esa posición) y la respuesta
trae el modelo. Payload hardcodeado y validado por el mismo *assert* de checksum.

- La respuesta identifica el modelo por el par **`(cid, mid)`**: `cid = inBuf[10]`,
  `mid = inBuf[11]`, `type = inBuf[12]`. El `type` **no** participa en la decisión
  (vale `0x05` en wireless y `0x02` con cable para el mismo mouse).
- Tabla de modelos (agregar un modelo = una línea más):

  | cid  | mid  | Modelo        |
  |------|------|---------------|
  | 0x3E | 0x01 | Scyrox V8     |
  | 0x3E | 0x02 | Scyrox V6     |
  | *otro par* | — | `Scyrox Mouse` (desconocido) |

- Checksum de la respuesta: `(0x08 + suma de inBuf[1..16]) & 0xFF == 0x55`.
  Longitud < 17 o checksum ≠ `0x55` → se descarta. Los índices 6–9 (valor que el
  dispositivo calcula a partir del desafío) **no** se validan.
- La detección corre **después** de aplicar los Hz y se reintenta de forma diferida
  cuando el mouse vuelve a estar online, así nunca bloquea ni demora el cambio de Hz
  ni la lectura de batería. El modelo detectado vale solo para la sesión (no se persiste).

> **Limitación:** el `mid` podría venir del **dongle** y no del mouse. Usar un V6 con
> el dongle de un V8 (o viceversa) podría mostrar el modelo del dongle.
>
> **No combines mouse y dongle de modelos distintos.** Un V6 con el dongle de un V8 podría
> detectarse como V8, y la app habilitaría la escritura de DPI, LOD y Sleep, que en el V6
> no está validada.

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
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- model   # 0x01: trama cruda, cid/mid/type y modelo
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- settings     # lee DPI, LOD y Sleep, sin escribir
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- dpi 800      # 400, 800, 1600 o 3200
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- dpi 800 --overwrite  # siempre sobrescribe la etapa activa
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- lod 0.7      # 0.7, 1 o 2 (mm)
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- sleep 5      # 1, 5, 10 o 30 (min)
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- settings-all # prueba todas las opciones y restaura
  dotnet run --project tools\HidSend\HidSend.csproj -c Release -- restore      # vuelve al respaldo
  ```
  - **Antes de usarlo**, cerrá ScyroxTray y scyrox.net: si dos programas le hablan al mouse
    a la vez, se mezclan las respuestas.
  - `settings` muestra la trama cruda de cada lectura y, si se rechaza, la regla que falló.
    Sale con código ≠ 0 si algo no es válido.
  - `dpi`, `lod`, `sleep` y `settings-all` necesitan el mouse despierto, un V8 o V6 y una
    lectura completa y válida. Si falta algo, no escriben. Después de escribir, releen.
  - **Respaldo:** antes de la primera escritura guardan los valores originales en
    `%LOCALAPPDATA%\ScyroxHidSend\backup-<cid><mid>.json`, uno por modelo. No se pisa nunca:
    para generar otro hay que borrarlo a mano. `restore` muestra su fecha y sus valores, y
    escribe solo lo que cambió. **Guarda solo DPI, LOD y Sleep**, no el resto de la configuración.
  - Un modo desconocido muestra un error y no envía nada. **Sin argumentos** envía 4000 Hz y,
    tras una pausa, 500 Hz.
  - `model` envía el `0x01`, imprime la trama cruda, `cid`/`mid`/`type` y el nombre
    del modelo. **No escribe nada** en la configuración del mouse. Checksum inválido
    o sin respuesta → imprime el motivo y sale con código ≠ 0. Al arrancar corre un
    **autotest** de la decodificación contra tramas capturadas (V8 wireless/cable, V6
    y par desconocido) y falla si alguna no coincide.
  - Acepta solo los **7 valores**; cualquier otro los lista y no envía nada.
  - Tras setear, **relee con `0x08`** e imprime `byte5/byte6` esperado vs. leído con `OK`/`FAIL`.
  - `all` recorre las 7 en orden, imprime una tabla `Hz / esperado / leído / OK-FAIL`
    y al final restaura la frecuencia que había al empezar.
  - En **cableado** (PID `0xF5F6`), pedir `2000/4000/8000` se rechaza con
    "> 1000 Hz solo en wireless" sin enviar nada.
  - Conviene correr `HidSend all` en wireless después de **actualizar el firmware**
    del mouse/dongle: si alguna frecuencia da `FAIL`, el protocolo cambió y hay que
    re-capturar los bytes antes de usar la app. Corré también `HidSend settings`.

## Compatibilidad V8 / V6

La app **detecta y nombra** el V6 (par `(0x3E, 0x02)` → "Scyrox V6") además del V8:
el tooltip y las notificaciones muestran el modelo real. La **identificación** por
`0x01` funciona para ambos.

**DPI, LOD y Sleep:**

| Modelo | Lectura | Escritura desde la app |
|---|---|---|
| V8 | Sí | Sí, en inalámbrico y con cable (validado con `HidSend settings-all`) |
| V6 | Sí, según capturas; sin probar en un V6 real | No: opciones deshabilitadas |
| Desconocido o sin detectar | Se intenta | No: opciones deshabilitadas |

Para habilitar el V6 hay que validarlo antes con `HidSend settings` y `settings-all`, y
después agregar su par a `SettingsWritable` en `ScyroxDevice.cs`.

El resto de la app sigue **hardcodeado** para el V8: PIDs `0xF5F7`/`0xF5F6` y los bytes
de polling del firmware 2.22 (7 frecuencias, hasta 8000 Hz en wireless). Es probable
que el **V6 use otro PID y/o otra estructura de comandos de polling**, así que el
**cambio de Hz / batería** tal cual podría **no funcionar** en un V6. Pasos para
verificarlo y, si da, generalizar:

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
