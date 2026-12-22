# SPEC 02 — Detección de modelo (Scyrox V8 / V6) por comando 0x01

> **Status:** Approved
> **Depends on:** SPEC 01
> **Date:** 2026-12-21
> **Objective:** Reemplazar el texto fijo "Scyrox V8" del tooltip y las notificaciones por el modelo real detectado con el comando `0x01` (V8, V6 o "Scyrox Mouse" si no se reconoce), sin bloquear ni demorar el cambio de Hz ni la batería.

---

## Scope

**In:**

- Nuevo comando `0x01` en `ScyroxDevice.cs` como **constante `byte[]` hardcodeada** (payload exacto `01-00-00-00-08-12-34-56-78-00-00-00-00-00-00-30`), validada en `AssertChecksums()` con el mismo criterio del proyecto (`(0x08 + suma de los 16 bytes) & 0xFF == 0x55`).
- **Tabla de modelos** en `ScyroxDevice.cs`: `static readonly Dictionary<(byte cid, byte mid), string>` indexada por el par `(cid, mid)`, exigiendo `cid == 0x3E`. `(0x3E, 0x01) → "Scyrox V8"`, `(0x3E, 0x02) → "Scyrox V6"`. Cualquier par ausente → `"Scyrox Mouse"`.
- Función pura `ParseModel(byte[] raw)` (sin acceso al dispositivo) que decodifica longitud, checksum, `cid`/`mid`/`type` y nombre, devolviendo un `ModelInfo`.
- Método público `QueryModel()` en `ScyroxDevice.cs` que envía el `0x01`, lee descartando las tramas cuyo índice 1 ≠ `0x01` (con timeout total acotado), y delega la interpretación en `ParseModel`.
- Modo nuevo `HidSend model` en `tools/HidSend`: envía el `0x01`, imprime la trama cruda, `cid`/`mid`/`type` y el nombre. Checksum inválido o sin respuesta → imprime el motivo y sale con código ≠ 0. **No escribe nada en la configuración del mouse.**
- Integración en `TrayApp.cs`: campo runtime `_modelName` (default `"Scyrox Mouse"`, solo en memoria) + flags `_modelPending` y `_wasOnline`. Consulta del modelo al iniciar y en cada conexión/cambio de PID, **después** de aplicar los Hz, respetando el settle de ~500 ms ya existente, con 1 reintento sin congelar la UI. Reintento diferido vía `RefreshBattery()`/`QueryBattery().Connected` cuando el mouse vuelve a estar online.
- Uso de `_modelName` en los 4 textos visibles de `TrayApp.cs` que hoy dicen "Scyrox V8": tooltip (líneas 304, 310, 311) y título de notificación (línea 325).
- Actualización de `README.md`: documentar el comando `0x01`, la tabla de modelos, la compatibilidad V8/V6, y **quitar** de las limitaciones / "What is not in" que el `0x01` esté fuera de alcance.

**Out of scope (for future specs):**

- Encabezado de modelo en `MenuForm.cs` (no existe hoy; no se agrega).
- Lock / serialización explícita de comandos (alcanza con el hilo de UI y el descarte de tramas por índice 1).
- Persistir el modelo en `scyroxtray.json` (el "último modelo conocido" vale solo para la sesión).
- Gating de frecuencias o PIDs según el modelo detectado (el V6 se nombra, no cambia el protocolo de polling).
- Decodificar o validar los índices 6–9 (valor calculado por el dispositivo): se ignoran.
- Usar el `type` (índice 12) para alguna decisión: `HidSend` lo imprime, la app lo ignora.

---

## Data model

Esta feature **no introduce estructuras persistidas** (nada toca `scyroxtray.json`). Agrega una tabla de protocolo, un comando, un tipo de resultado y estado runtime.

### `ScyroxDevice.cs` — tabla de modelos y comando `0x01`

```csharp
// Comando 0x01 (EncryptionData / handshake). Desafío FIJO propio (12-34-56-78);
// scyrox.net manda 4 bytes aleatorios en esa posición. Payload hardcodeado, validado
// en AssertChecksums(): (0x08 + suma de los 16 bytes) & 0xFF == 0x55.
private static readonly byte[] Cmd01Model =
    { 0x01, 0x00, 0x00, 0x00, 0x08, 0x12, 0x34, 0x56, 0x78, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x30 };

// Tabla de modelos por par (cid, mid). cid siempre 0x3E; mid distingue el modelo.
// Par ausente -> "Scyrox Mouse". Agregar un modelo = una línea más acá.
private static readonly Dictionary<(byte cid, byte mid), string> Models = new()
{
    [(0x3E, 0x01)] = "Scyrox V8",
    [(0x3E, 0x02)] = "Scyrox V6",
};
public const string UnknownModel = "Scyrox Mouse";
```

### `ScyroxDevice.cs` — resultado de la detección

Para que `HidSend model` pueda distinguir "sin respuesta" de "checksum inválido" e imprimir la trama cruda, la detección **devuelve un resultado**, no solo el nombre:

```csharp
public enum ModelStatus { Ok, NoResponse, BadChecksum, NotFound }

// Raw = trama completa recibida (con reportId en [0]), o null si no hubo respuesta.
// Cid/Mid/Type válidos solo si Status == Ok. Name siempre resuelto
// (modelo detectado, o UnknownModel si Status != Ok o el par es desconocido).
public sealed record ModelInfo(
    ModelStatus Status, string Name, byte Cid, byte Mid, byte Type, byte[]? Raw);
```

- Índices de la respuesta (buffer **con** reportId en `[0]`, igual que el resto del protocolo): `cid = Raw[10]`, `mid = Raw[11]`, `type = Raw[12]`.
- Checksum de la respuesta: `(0x08 + suma de Raw[1..16]) & 0xFF == 0x55`. Longitud < 17 bytes o checksum ≠ `0x55` → `BadChecksum`.
- Lectura (`QueryModel`): se descartan las tramas cuyo `Raw[1] != 0x01` (respuestas de otros comandos), con **timeout total acotado**; si se agota sin una trama `0x01` → `NoResponse`.
- Timeout: mismo `ReadTimeout` que las demás lecturas (300 ms por lectura), con **máximo 1 s total por intento**.
- Sin interfaz HID → `NotFound`.
- Índices 6–9 (valor calculado por el dispositivo a partir del desafío) **no** se validan.
- `ParseModel(byte[] raw)` es una función pura (sin I/O) que concentra longitud/checksum/decodificación/nombre; `QueryModel()` hace la I/O y delega en ella.

### `TrayApp.cs` — estado runtime (no persistido)

```csharp
private string _modelName = ScyroxDevice.UnknownModel; // nombre visible actual
private bool _modelPending;    // hay que (re)detectar el modelo
private bool _wasOnline;       // estado online previo, para disparar 1 intento por transición offline->online
```

- `_modelName`: se reemplaza **solo** ante una respuesta válida al `0x01` (incluido el caso par desconocido → vuelve a `"Scyrox Mouse"`). Ante `NoResponse`/`BadChecksum`/`NotFound` se conserva el valor actual.
- `_modelPending`: se activa al iniciar y en cada conexión/cambio de PID; se desactiva con cualquier respuesta válida (`Status == Ok`, aun con par desconocido).
- `_wasOnline`: vuelve a `false` al iniciar, al desconectarse el dongle y en cada conexión/cambio de PID (junto con `_modelPending = true`). Lo actualiza `RefreshBattery()` con `QueryBattery()?.Connected == true` (`null` cuenta como offline). El reintento diferido corre **una sola vez** en la transición `_wasOnline == false → true` mientras `_modelPending` siga activo.

---

## Implementation plan

1. **`ScyroxDevice.cs` — comando `0x01`, tabla de modelos y assert.** Agregar la constante `Cmd01Model`, el `Dictionary<(byte,byte),string> Models`, `UnknownModel`, el enum `ModelStatus` y el record `ModelInfo`. Extender `AssertChecksums()` para validar `Cmd01Model`. Test manual: `dotnet build`; el assert de arranque pasa.

2. **`ScyroxDevice.cs` — `ParseModel` (función pura) y `QueryModel` (I/O).** `ParseModel(byte[] raw)`: valida longitud ≥ 17 y checksum (más corta o checksum ≠ `0x55` → `BadChecksum`), resuelve `cid/mid/type` y el nombre vía `Models` (par ausente → `UnknownModel`), devuelve `ModelInfo`. `QueryModel()`: busca la interfaz (`FindActive`; si no hay → `NotFound`), envía `Cmd01Model`, lee descartando tramas con `Raw[1] != 0x01` hasta el timeout acotado (sin trama válida → `NoResponse`), y delega en `ParseModel`. Test manual: se ejercita desde `HidSend` en el paso 3.

3. **`tools/HidSend` — modo `HidSend model` + autotest de `ParseModel`.** Enviar el `0x01`, imprimir la trama cruda, `cid`/`mid`/`type` y el nombre. Checksum inválido → imprime la trama + "checksum inválido" y sale ≠ 0; sin respuesta → "sin respuesta" y sale ≠ 0. **No** escribe en la configuración del mouse. Reusar `ModelInfo`/`ParseModel` si comparte código con `ScyroxDevice.cs`; si `HidSend` tiene su propia implementación, mantenerla pero devolviendo trama cruda + motivo. Al arrancar (junto a los asserts de checksum), correr `ParseModel` contra las 5 tramas de prueba (ver más abajo) y fallar si alguna no da el resultado esperado. Test manual: `dotnet run --project tools\HidSend\HidSend.csproj -c Release -- model` con el mouse.

   Tramas de prueba (3 capturas reales — V8 wireless, V8 cable, V6 — y 3 derivadas):

   | Trama | Esperado |
   | --- | --- |
   | `08-01-00-00-00-08-84-BF-7A-F2-3E-01-05-00-00-00-51` | `Ok`, "Scyrox V8" (captura real wireless, `type` 0x05) |
   | `08-01-00-00-00-08-84-BF-7A-F2-3E-01-02-00-00-00-54` | `Ok`, "Scyrox V8" (captura real cable, `type` 0x02) |
   | `08-01-00-00-00-08-84-C0-7A-F2-3E-02-05-00-00-00-4F` | `Ok`, "Scyrox V6" |
   | la del V6 con el último byte cambiado | `BadChecksum` |
   | una trama de menos de 17 bytes | `BadChecksum` |
   | `08-01-00-00-00-08-84-C0-7A-F2-3E-09-05-00-00-00-48` | `Ok`, "Scyrox Mouse" |

   > **Verificado en checkpoint (2026-12-22):** el V8 responde con el **mismo par** `(0x3E, 0x01)` en
   > wireless y con cable; solo cambia el `type` (0x05 wireless / 0x02 cable), confirmando que el
   > `type` no debe participar en la decisión del nombre. El V6 con cable sigue sin probar.

4. **CHECKPOINT (obligatorio).** Frenar acá y esperar los resultados del usuario — correrá `HidSend model` **sin cable y con cable** y confirmará `cid`/`mid`/`type`/nombre y el manejo de "sin respuesta" antes de tocar `TrayApp.cs`. Si con cable responde con otro par, **FRENAR y decidir con el usuario** antes de seguir (un "par desconocido" pisaría un V8 ya detectado). Si algo no coincide, se corrige el protocolo/tabla antes de seguir.

5. **`TrayApp.cs` — `_modelName` en los textos visibles.** Declarar `_modelName` con default `UnknownModel` y reemplazar las 4 ocurrencias de `"Scyrox V8"`: tooltip desconectado (304), tooltip cable (310), tooltip wireless (311) y `BalloonTipTitle` (325). (Se hace antes de la detección para que las pruebas de los pasos siguientes se vean en el tooltip.) Test manual: tooltip y notificaciones muestran `"Scyrox Mouse"` por defecto.

6. **`TrayApp.cs` — detección al iniciar / en cambios de enlace.** Agregar `_modelPending` y `_wasOnline`. En el constructor y en `EvaluateLink` (conexión/cambio de PID) poner `_modelPending = true` y `_wasOnline = false`; al desconectarse el dongle también `_wasOnline = false`. Tras aplicar los Hz (no antes), intentar la detección con el settle de ~500 ms ya existente + 1 reintento, **sin congelar la UI** (mismo patrón que `TrySetWithSettle`). `Status == Ok` → set `_modelName`, `_modelPending = false`, actualizar tooltip en el momento. `NoResponse`/`BadChecksum`/`NotFound` → conservar `_modelName`. Test manual: iniciar con mouse despierto → tooltip muestra el modelo.

7. **`TrayApp.cs` — reintento diferido por transición offline→online.** En `RefreshBattery()`: calcular `online = QueryBattery()?.Connected == true` (`null` = offline). Si `_modelPending && !_wasOnline && online`, hacer **un solo** intento de `QueryModel()` (one-shot en la transición), y si `Ok` actualizar `_modelName`/tooltip y `_modelPending = false`. Actualizar `_wasOnline = online` siempre. Si el disparo ocurre al abrir el menú, que corra **después** de `ShowAtCursor()` para no demorar la apertura. Test manual: iniciar con mouse dormido (tooltip "Scyrox Mouse") → despertarlo y abrir el menú (o esperar el refresco) → pasa a "Scyrox V8" sin reiniciar.

8. **`README.md` — documentación.** Documentar el comando `0x01`, la tabla de modelos `(cid, mid)` y el modo `HidSend model`; indicar compatibilidad V8/V6; quitar de la sección de limitaciones / "What is not in" que el `0x01` esté fuera de alcance. Documentar la limitación "el `mid` podría venir del dongle". Actualizar el ejemplo de tooltip.

9. **Build final.** Correr `dotnet publish app\ScyroxTray\ScyroxTray.csproj -c Release`, dar la ruta del exe publicado y **NO hacer commit** hasta que el usuario lo pruebe.

Cada paso deja la app compilable; los pasos 1–3 no tocan la UI.

---

## Acceptance criteria

**Protocolo (`ScyroxDevice.cs`)**
- [ ] El assert de arranque valida `Cmd01Model`; si su checksum ≠ `0x55`, la app no arranca.
- [ ] `ParseModel` da los 5 resultados esperados de la tabla de tramas de prueba (V8, V6, dos `BadChecksum`, par desconocido → "Scyrox Mouse").
- [ ] `QueryModel()` con una respuesta válida devuelve `Status == Ok` con `cid`/`mid`/`type` de `Raw[10]/[11]/[12]` y el nombre de la tabla.
- [ ] `(0x3E, 0x01)` → `"Scyrox V8"`; `(0x3E, 0x02)` → `"Scyrox V6"`; cualquier otro par → `"Scyrox Mouse"`.
- [ ] Respuesta de longitud < 17 bytes o con checksum ≠ `0x55` → `Status == BadChecksum`.
- [ ] Sin trama con `Raw[1] == 0x01` dentro del timeout (máx. 1 s por intento) → `Status == NoResponse`.
- [ ] Sin interfaz HID → `Status == NotFound`.
- [ ] Los índices 6–9 de la respuesta no se validan.

**HidSend (`tools/HidSend`)**
- [ ] El autotest de `ParseModel` contra las 5 tramas corre al arrancar y falla si alguna no coincide.
- [ ] `HidSend model` con el mouse despierto imprime la trama cruda, `cid`/`mid`/`type` y el nombre, y sale con código 0.
- [ ] `HidSend model` con checksum inválido imprime la trama cruda + "checksum inválido" y sale con código ≠ 0.
- [ ] `HidSend model` sin respuesta imprime "sin respuesta" y sale con código ≠ 0.
- [ ] `HidSend model` no escribe nada en la configuración del mouse (la frecuencia no cambia).

**Integración (`TrayApp.cs`)**
- [ ] V8 inalámbrico despierto: el tooltip muestra `Scyrox V8 | 500 Hz | 🔋 98%`.
- [ ] La app iniciada con el mouse dormido muestra `"Scyrox Mouse"`, y pasa a `"Scyrox V8"` sola —al abrir el menú con el mouse ya despierto o, como máximo, en el siguiente refresco de batería (5 min)— sin reiniciar la app.
- [ ] El tooltip se actualiza en el momento en que se detecta el modelo.
- [ ] El título de las notificaciones usa `_modelName` (no el texto fijo).
- [ ] Un modelo ya detectado no se pierde al enchufar ni al desenchufar el cable por falta de respuesta al `0x01`.
- [ ] Una respuesta válida con par desconocido reemplaza el nombre por `"Scyrox Mouse"`.
- [ ] El cambio de Hz y la lectura de batería funcionan igual aunque el `0x01` no responda (sin bloqueo, sin error visible). Un clic hecho justo durante una detección puede esperar como máximo 1 s; fuera de ese momento, sin demora.
- [ ] El reintento diferido se ejecuta una sola vez por transición offline→online (no en cada refresco de batería).
- [ ] Al abrir el menú, un `0x01` que no responde no demora la apertura (la detección corre después de mostrar el menú).

**Build**
- [ ] `dotnet publish app\ScyroxTray\ScyroxTray.csproj -c Release` compila sin errores.

---

## Decisions

- **Sí:** payload del `0x01` hardcodeado como constante con assert de checksum, igual que el resto del protocolo. No es una captura de scyrox.net (que manda 4 bytes aleatorios en esa posición): usamos un **desafío fijo propio** (`12-34-56-78`), probado con un V8 y un V6 reales.
- **Sí:** tabla de modelos como `Dictionary<(byte cid, byte mid), string>` en `ScyroxDevice.cs`, junto al resto del protocolo. Agregar un modelo es una línea más; no agrega archivos ni cambia clases/namespaces/exe.
- **Sí:** decisión del nombre por el par `(cid, mid)` exigiendo `cid == 0x3E`. El `type` (índice 12) se expone en `HidSend` pero no participa; evita atar el nombre a un campo que no lo distingue (vale `0x05` en V8 y V6 wireless, y **`0x02` en V8 con cable** — checkpoint 2026-12-22: el `type` varía con el enlace, no con el modelo).
- **No:** validar los índices 6–9. Son un valor **calculado** por el dispositivo a partir del desafío (enviamos `12-34-56-78`, la respuesta trae `84-BF-7A-F2` en V8 y `84-C0-7A-F2` en V6); no hacen falta para identificar el modelo y validarlos solo agregaría puntos de fallo.
- **Sí:** separar `ParseModel(byte[] raw)` como función pura (sin I/O) de `QueryModel()` (que hace la I/O). Permite verificar la decodificación V8/V6/desconocido/checksum con las tramas capturadas, cubriendo el **V6 sin tener el mouse**.
- **Sí:** `ModelInfo`/`ModelStatus` con trama cruda y motivo, en vez de devolver solo nombre o `null`. `HidSend model` necesita distinguir "sin respuesta" de "checksum inválido" e imprimir la trama cruda para diagnóstico.
- **Sí:** `_modelName` solo en memoria, default `"Scyrox Mouse"`. El pedido explícito es no persistir; "último modelo conocido" vale solo para la sesión y no toca `scyroxtray.json`.
- **No:** lock / serialización explícita de comandos. Todo el acceso al dispositivo ya es síncrono en el hilo de UI; alcanza con descartar las tramas cuyo índice 1 ≠ `0x01` y un timeout acotado. Menos complejidad, sin hilos nuevos.
- **Sí:** detección **después** de aplicar los Hz y con 1 reintento con settle, reusando el patrón de `TrySetWithSettle`. Que la detección falle o demore nunca bloquea ni retrasa el cambio de Hz ni la batería.
- **Sí:** reintento diferido **una sola vez por transición offline→online**, montado sobre `RefreshBattery()`/`QueryBattery().Connected`, sin timers nuevos. Si el mouse nunca responde al `0x01` (p. ej. con cable), la UI no paga un timeout en cada refresco.
- **No:** agregar un timer más rápido para detectar antes. El refresco de batería (5 min) y la apertura del menú son suficientes; un timer extra iría contra el "0% CPU en reposo" del proyecto.
- **Sí:** aceptar que un clic de cambio de Hz hecho justo durante una detección espere como máximo 1 s (consecuencia de correr en el hilo de UI). Fuera de ese instante no hay demora; el trade-off es no introducir concurrencia.

---

## Risks

| Riesgo | Mitigación |
| --- | --- |
| ~~**Con cable no está probado:** el `0x01` podría no responder o devolver otro `cid`/`mid` distinto al de wireless.~~ **RESUELTO para V8 (checkpoint 2026-12-22):** con cable responde con el mismo par `(0x3E, 0x01)`; solo cambia el `type` (0x05 wireless / 0x02 cable), que no participa en la decisión. El **V6 con cable** sigue sin probar. | Checkpoint del Paso 1: correr `HidSend model` con cable. Si no responde, se conserva el último modelo (comportamiento ya previsto). **Si responde con otro par, FRENAR y decidir con el usuario antes de tocar `TrayApp.cs`**, porque un "par desconocido" pisaría un V8 ya detectado con `"Scyrox Mouse"`. |
| **Muestra chica:** una sola unidad de cada modelo capturada. Otra variante del mismo modelo podría traer otro `mid`. | Par ausente → `"Scyrox Mouse"` (nunca un nombre equivocado). Soportar la variante = agregar una línea a la tabla `Models`. |
| **El `mid` podría venir del dongle y no del mouse:** usar un V6 con el dongle de un V8 (o viceversa) podría mostrar el modelo del dongle. | Impacto solo visual (nombre en tooltip/notificación); no afecta Hz ni batería. Documentar la limitación en el README. |
| **Firmware nuevo** podría cambiar la trama de respuesta (`cid`/`mid`/`type`/checksum). | Correr `HidSend model` después de actualizar el firmware; si cambia, re-capturar. Hz y batería no dependen del `0x01`. |
| Una respuesta `0x01` llega entremezclada con respuestas de otros comandos en el hilo de UI. | Descarte de tramas con `Raw[1] != 0x01` y timeout total acotado (máx. 1 s por intento); nunca se interpreta una respuesta ajena como modelo. |
| El `0x01` cuelga o tarda y demora el cambio de Hz / batería. | Detección siempre **después** de aplicar los Hz; reintento diferido una sola vez por transición offline→online; `ReadTimeout` de 300 ms por lectura, máx. 1 s por intento. Un clic durante una detección espera ≤ 1 s; fuera de eso, sin demora. |

---

## What is **not** in this spec

- Encabezado de modelo en `MenuForm.cs` (no existe hoy).
- Lock / serialización explícita de comandos.
- Persistir el modelo en `scyroxtray.json`.
- Gating de frecuencias o PIDs según el modelo detectado.
- Validación de los índices 6–9 de la respuesta.
- Uso del `type` (índice 12) para alguna decisión en la app.

Cada uno de esos, si aterriza, va en su propia spec.
