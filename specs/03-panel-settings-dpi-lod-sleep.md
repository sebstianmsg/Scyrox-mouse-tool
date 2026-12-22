# SPEC 03 — Panel Settings (Polling Rate, DPI, LOD y Sleep)

> **Status:** Approved
> **Depends on:** SPEC 01, SPEC 02
> **Date:** 2026-12-22
> **Objective:** Reemplazar el botón del engranaje y el panel "Polling Rate" por un botón y un panel "Settings" que muestren el Polling Rate, DPI, LOD y Sleep del mouse y permitan cambiarlos.

---

## Scope

**In:**

*Parte visual (`MenuForm.cs`)*

- Botón "Settings" (engranaje, texto y flecha) en lugar del botón del engranaje, según `Assets/Visual ref/menu-settings-svg`, replicado en GDI+ sin incrustar los `.svg`.
- Panel "Settings" de 248x250 que se abre hacia arriba, con cuatro filas separadas por dividers:
  - Polling Rate: 125, 250, 500, 1000, 2000, 4000 y 8000 Hz.
  - DPI: 400, 800, 1600 y 3200.
  - LOD: 0.7 mm, 1 mm y 2 mm.
  - Sleep: 1, 5, 10 y 30 min.
- Temas claro y oscuro.
- Polling Rate conserva el comportamiento de la SPEC 01 en V8 y V6: par, lado en edición, intercambio, guardado y límite con cable.
- Estado deshabilitado para DPI, LOD y Sleep: valor actual en verde atenuado (como `chip-hz-menor-otro-lado`) y el resto en gris (como `chip-*-deshabilitado-cable`).

*Protocolo (`SettingsProtocol.cs` y `ScyroxDevice.cs`)*

- Nuevo `app/ScyroxTray/SettingsProtocol.cs`, sin acceso al dispositivo: direcciones, valores, armado de tramas y validación. HidSend lo incluye como archivo enlazado. `ScyroxDevice.cs` lee y escribe usando ese archivo.
- Lectura de etapas de DPI, etapa activa, LOD y Sleep (173 y 183) con el comando `0x08`. Cada respuesta se valida por comando, dirección, longitud y checksum.
- Escritura de DPI, LOD y Sleep con el comando `0x07`: `0x03` → escribir → releer.
- Una única función que arma las tramas nuevas y calcula el checksum, a partir de valores y direcciones constantes. Se verifica al arrancar contra el ejemplo de LOD y las capturas.
- Ajuste de la regla `byte6 = 0x55 - byte5` en `AssertChecksums()` y en `VerifyChecksum()` de HidSend, para admitir la escritura del DPI de una etapa.
- DPI: si la etapa activa ya tiene ese valor, no se escribe. Si lo tiene otra etapa en uso, se activa la primera que coincida. Si no lo tiene ninguna, se sobrescribe la etapa activa.

*Validación (`tools/HidSend`)*

- `settings`: lee sin escribir, muestra todos los valores e imprime la trama cruda de cada lectura, aunque la validación la rechace, con la regla que falló.
- `dpi <valor>`, `lod <valor>` y `sleep <valor>`: escriben y releen.
- `dpi <valor> --overwrite`: fuerza la escritura del DPI en la etapa activa, aunque otra etapa ya tenga ese valor.
- `settings-all`: recorre todas las opciones y restaura los valores iniciales.
- `restore`: recupera los valores originales desde el respaldo.
- Respaldo en archivo antes de la primera escritura, sin pisarlo después. Si falta leer algún valor, no se escribe.
- La escritura desde HidSend se permite también en un V6, para poder validarlo más adelante.

*Integración (`TrayApp.cs`)*

- Lectura cada vez que se abre el panel, después de dibujarlo, con corte en el primer fallo.
- DPI, LOD y Sleep no escriben nada hasta tener una lectura completa. Si la lectura falla, quedan sin marcar y se reintenta al volver a abrir el panel. Polling Rate no depende de esa lectura.
- Un valor fuera de la lista no marca ninguna opción, pero se puede tocar una para cambiarlo.
- Escritura habilitada solo en el V8. En el V6, o con un modelo sin detectar o desconocido, se muestran los valores con los botones deshabilitados.
- Con cable, DPI, LOD y Sleep se habilitan solo si HidSend los valida con cable.
- Notificación de éxito y de error. Si falla una de las dos escrituras de Sleep, se intenta restaurar la primera y se avisa.

*Documentación*

- `README.md`: panel Settings, direcciones, modos nuevos de HidSend, respaldo y compatibilidad V8/V6.

**Out of scope (for future specs):**

- Habilitar la escritura de DPI, LOD y Sleep en el V6.
- Valores fuera de las listas y entrada libre.
- Editar la cantidad de etapas de DPI o elegir qué etapa se modifica.
- Guardar DPI, LOD o Sleep en `scyroxtray.json`, o reaplicarlos al iniciar o reconectar.
- Actualizar el panel en vivo si se cambia el DPI con el botón del mouse mientras está abierto.
- Mostrar DPI, LOD o Sleep en el tooltip.
- Pasar las tramas de Polling Rate a la función nueva: siguen hardcodeadas.

---

## Data model

Esta feature **no cambia `scyroxtray.json`**. DPI, LOD y Sleep se leen siempre del mouse.

### Formato de las tramas

- Payload de 16 bytes: `[cmd, 0, dirAlta, dirBaja, longitud, datos (máx. 10), checksum]`. `0x08` lee y `0x07` escribe.
- Mismo reportId `0x08`, checksum e interfaz que el resto del proyecto.
- Los campos de un byte se guardan como `[valor, 0x55 - valor]`.
- En la respuesta, el reportId está en el índice 0, el comando en el 1, la dirección en 3 y 4, la longitud en el 5 y los datos desde el 6.

### `app/ScyroxTray/SettingsProtocol.cs` (nuevo, sin acceso al dispositivo)

Lo usan la app y HidSend, que lo incluye como archivo enlazado en su `.csproj`.

```csharp
public const int AddrStageCount = 2, AddrActiveStage = 4, AddrLod = 10;
public const int AddrDpiBase = 12, DpiStride = 4;      // etapa n = 12 + 4n, n desde 0
public const int AddrSleepA = 173, AddrSleepB = 183;   // siempre el mismo valor
public const int MaxStages = 8;                        // límite de seguridad

public static readonly Dictionary<int, byte[]> DpiData = new()   // clave: DPI
{
    [400]  = new byte[] { 0x07, 0x07, 0x00, 0x47 },
    [800]  = new byte[] { 0x0F, 0x0F, 0x00, 0x37 },
    [1600] = new byte[] { 0x1F, 0x1F, 0x00, 0x17 },
    [3200] = new byte[] { 0x3F, 0x3F, 0x00, 0xD7 },
};
public static readonly Dictionary<int, byte> LodData =           // clave: décimas de mm
    new() { [7] = 3, [10] = 1, [20] = 2 };
public static readonly Dictionary<int, byte> SleepData =         // clave: minutos
    new() { [1] = 6, [5] = 30, [10] = 60, [30] = 180 };

public enum SettingRow { Dpi, Lod, Sleep }

// Valores crudos, para poder restaurarlos exactos.
public sealed record MouseSettings(
    int StageCount, int ActiveStage, byte[][] Stages, byte Lod, byte SleepA, byte SleepB);
```

- `BuildRead(addr, len)` y `BuildWrite(addr, data)` arman el payload de 16 bytes y calculan el checksum.
- Se lee en bloques de 10 bytes: 0, 10, los que hagan falta para las etapas en uso, 170 y 180. Con 5 etapas son 6 lecturas.
- La lectura es inválida si se cumple alguna de estas condiciones:
  - Falla el checksum de una respuesta.
  - Un campo no cumple `[valor, 0x55 - valor]`.
  - Los 4 bytes de una etapa en uso no suman `0x55` (`& 0xFF`).
  - La cantidad de etapas no está entre 1 y 8.
  - La etapa activa no está en uso.
- DPI, LOD y Sleep se traducen a `int?`. Es `null` si el valor no está en la lista, o si las dos direcciones de Sleep difieren.

Tramas de escritura que se verifican al arrancar:

| Escritura | Payload | Origen |
| --- | --- | --- |
| LOD 1 mm | `07-00-00-0A-02-01-54-00-00-00-00-00-00-00-00-E5` | Ejemplo provisto |
| Activar etapa 1 | `07-00-00-04-02-01-54-00-00-00-00-00-00-00-00-EB` | Calculada |
| 1600 DPI en etapa 2 | `07-00-00-14-04-1F-1F-00-17-00-00-00-00-00-00-D9` | Calculada |
| Sleep 1 min en 173 | `07-00-00-AD-02-06-4F-00-00-00-00-00-00-00-00-42` | Calculada |

Las tramas calculadas salen de las direcciones y valores provistos. Verificarlas al arrancar prueba la cuenta, no que el mouse las acepte.

Capturas reales de un V6, que verifican el armado de las lecturas y la decodificación:

| Lectura | Payload | Respuesta | Contenido |
| --- | --- | --- | --- |
| Desde 0 | `08-00-00-00-0A-00-00-00-00-00-00-00-00-00-00-3B` | `08-08-00-00-00-0A-20-35-05-50-02-53-00-55-00-55-92` | 5 etapas, activa la 2 |
| Desde 10 | `08-00-00-0A-0A-00-00-00-00-00-00-00-00-00-00-31` | `08-08-00-00-0A-0A-02-53-07-07-00-47-0F-0F-00-37-32` | LOD 2 mm, etapas 0 y 1 en 400 y 800 |
| Desde 170 | `08-00-00-AA-0A-00-00-00-00-00-00-00-00-00-00-91` | `08-08-00-00-AA-0A-55-01-54-06-4F-00-55-00-55-00-E8` | Sleep 1 min en 173 |

Las capturas no cubren la dirección 183 ni el DPI de la etapa activa del V6.

### `ScyroxDevice.cs`

```csharp
public enum SettingsStatus
{
    Ok, NotFound, Asleep, NoResponse, BadData, SendFailed, NotConfirmed,
    SleepReverted,   // falló una dirección de Sleep y se restauró la anterior
    SleepPartial     // falló una dirección de Sleep y no se pudo restaurar
}

// Modelos con escritura validada, por (cid, mid). El V6 se agrega cuando se pruebe.
private static readonly HashSet<(byte cid, byte mid)> SettingsWritable = new() { (0x3E, 0x01) };

// Filas validadas con cable. Se completa con el resultado del FRENO B.
private static readonly HashSet<SettingRow> WiredWritable = new();
```

### `TrayApp.cs` (en memoria)

```csharp
private MouseSettings? _mouseSettings;   // null: sin lectura válida, no se escribe
private bool _settingsWritable;          // modelo confirmado y validado
```

- `_mouseSettings` vuelve a `null` al abrir el panel y al cambiar el enlace.
- `_settingsWritable` vuelve a `false` en cada cambio de enlace, aunque `_modelName` se conserve. Así, un nombre "Scyrox V8" anterior no habilita escrituras en otro mouse.
- Si el modelo está pendiente al abrir el panel, se hace un intento de detección.

### `MenuForm.cs` (en memoria)

```csharp
public int? Dpi, LodTenths, SleepMin;             // null: ninguna opción marcada
public bool DpiEnabled, LodEnabled, SleepEnabled; // false: no clickeable
```

Mientras se espera la lectura, los botones se ven sin seleccionar y no responden. El aspecto deshabilitado se usa solo después de una lectura válida.

### Respaldo de HidSend

`%LOCALAPPDATA%\ScyroxHidSend\backup-<cid><mid>.json`, uno por modelo:

```json
{
  "Cid": "3E", "Mid": "01", "Date": "2026-12-22T15:30:00",
  "StageCount": 5, "ActiveStage": 2,
  "Stages": ["07-07-00-47", "0F-0F-00-37", "..."],
  "Lod": 2, "SleepA": 6, "SleepB": 6
}
```

- El ejemplo está abreviado: `Stages` lleva todas las etapas en uso.
- Se crea antes de la primera escritura y no se pisa. Para generar otro hay que borrarlo a mano.
- `restore` exige que coincida el modelo conectado y escribe solo lo que cambió.

---

## Implementation plan

**Fase A: parte visual**

1. **`MenuForm.cs`: botón Settings.** Reemplazar el engranaje por el botón de 96x36 con engranaje, texto y flecha. Todavía abre el panel actual. Prueba: abrir y cerrar en tema claro y oscuro.

2. **`MenuForm.cs`: panel de 248x250 y fila Polling Rate.** Título, etiquetas, dividers y los 7 botones en su nueva posición, con los estados de `chip-hz-*` y el límite con cable. Prueba: editar el par, provocar un intercambio, salir con Esc y revisar `scyroxtray.json`.

3. **`MenuForm.cs`: filas DPI, LOD y Sleep.** Dibujar los estados sin seleccionar, seleccionado y deshabilitado. Con valores de ejemplo, tocar un botón cambia la selección solo en pantalla. Prueba: tocar cada opción y comprobar que no se envía nada al mouse.

4. **FRENO A.** El usuario compara el panel con los `.svg` en ambos temas y lo aprueba. No se publica esta versión.

**Fase B: protocolo y validación**

5. **`SettingsProtocol.cs`: constantes y armado de tramas.** Agregar `BuildRead` y `BuildWrite`, y verificar al arrancar las tramas del modelo de datos. En `AssertChecksums()` y `VerifyChecksum()`, exigir `byte6 = 0x55 - byte5` solo si la longitud es 2. Si es 4, exigir que los datos sumen `0x55`. Prueba: la app y HidSend arrancan.

6. **`SettingsProtocol.cs`: validación y decodificación.** Validar cada respuesta, informar la regla que falló y armar `MouseSettings`. Autotest en HidSend con las tres capturas del V6 y una copia con el checksum alterado. Prueba: el autotest pasa.

7. **HidSend: `settings`.** Leer siempre los bloques 0, 10, 20, 30, 40, 170 y 180, sin cortar en el primer fallo. Imprimir trama enviada, respuesta cruda, resultado y regla que falló. Al final, mostrar los valores, incluidas la 183 y la etapa activa. Sale con código distinto de 0 si algo se rechaza. Prueba: correrlo y comprobar que no envía ningún `0x07`.

8. **HidSend: respaldo y `restore`.** Crear el respaldo solo con una lectura completa y válida, sin pisar uno existente. `restore` comprueba el modelo, muestra la fecha y los valores del respaldo, escribe lo que cambió y relee. Prueba: correr `restore` sin cambios y ver que no escribe nada.

9. **HidSend: `dpi`, `lod` y `sleep`.** Respaldar, enviar `0x03`, escribir, releer e imprimir esperado, leído y `OK` o `FAIL`. Agregar `--overwrite` al comando `dpi`, con el mismo respaldo y la misma relectura. Rechazar valores fuera de la lista sin enviar nada. Prueba: queda para el FRENO B, porque es la primera escritura.

10. **HidSend: `settings-all`.** Recorrer LOD, Sleep y DPI. En DPI, probar por separado sobrescribir la etapa activa con los cuatro valores y activar otra etapa. Ante el primer `FAIL`, dejar de probar esa fila. Restaurar los valores iniciales siempre, también si hay un error. Prueba: queda para el FRENO B.

11. **FRENO B.** El usuario valida en su V8.

    Antes de empezar, anota o captura el resto de su configuración en scyrox.net. Antes de cada prueba con HidSend cierra ScyroxTray y scyrox.net. Para comprobar un valor en scyrox.net, la abre después de la prueba y la vuelve a cerrar antes de seguir.

    Orden:
    1. `settings` en inalámbrico y con cable. Si se rechaza una trama, se corrige el protocolo antes de escribir.
    2. `lod 1`, comprobación en scyrox.net y `restore`. Si aparece otro ajuste cambiado, se frena.
    3. Un `dpi` y un `sleep`, con la misma comprobación y `restore`.
    4. `settings-all` en inalámbrico y después con cable.
    5. Persistencia: escribir con `dpi <valor> --overwrite`, `lod` y `sleep` un valor distinto del original en cada uno, apagar y encender el mouse, correr `settings` para confirmar que se mantienen y terminar con `restore`.

    Un valor que falla se quita de la lista. Si falla una fila completa en inalámbrico, se frena y se decide con el usuario. Las filas que pasan con cable se agregan a `WiredWritable`.

**Fase C: conexión con la app**

12. **`ScyroxDevice.cs`: `ReadSettings()`.** Enviar `0x03` y leer los bloques necesarios, con corte en el primer fallo. Descartar respuestas de otro comando o dirección, con un máximo de 1 s por lectura. Prueba: compila y la app arranca.

13. **`TrayApp.cs` y `MenuForm.cs`: mostrar los valores reales.** Quitar los valores de ejemplo. Leer al abrir el panel, después de dibujarlo, y dejar las tres filas en solo lectura. Prueba: los valores coinciden con `HidSend settings`. Con el mouse dormido no se marca nada y Polling Rate sigue respondiendo.

14. **`ScyroxDevice.cs`: escritura.** Agregar `SetDpi`, `SetLod` y `SetSleep`, con relectura y sin escribir si el valor ya está aplicado. `SetDpi` relee las etapas y la activa antes de escribir. En Sleep, restaurar la primera dirección si falla la segunda. Prueba: compila; todavía no se llaman desde la app.

15. **`TrayApp.cs`: habilitar la escritura.** Conectar los botones y las notificaciones. Habilitar cada fila según lectura válida, modelo confirmado y `WiredWritable`. Tras una escritura sin confirmar, descartar el estado y volver a leer una vez. Prueba: cambiar cada fila y compararla con scyrox.net.

16. **`README.md`.** Documentar el panel, las direcciones, los modos de HidSend, el respaldo y la compatibilidad V8/V6. Advertir que no hay que combinar mouse y dongle de modelos distintos.

17. **Build final.** Correr `dotnet publish app\ScyroxTray\ScyroxTray.csproj -c Release` y dar la ruta del exe. No hacer commit de la versión final hasta que el usuario la pruebe.

---

## Acceptance criteria

**Visual (`MenuForm.cs`)**

- [ ] El botón Settings mide 96x36 y muestra engranaje, texto y flecha. Abierto, tiene fondo y la flecha girada 180 grados.
- [ ] El panel mide 248x250, se abre 8 px por encima de la tarjeta y tiene las cuatro filas y los tres dividers en las posiciones del `LEEME.md`.
- [ ] El usuario aprobó el panel en tema claro y oscuro (FRENO A).
- [ ] DPI, LOD y Sleep muestran como máximo una opción en verde por fila.
- [ ] Una fila deshabilitada muestra el valor actual en verde atenuado y el resto en gris, y no responde al click.

**Polling Rate (sin cambios de comportamiento)**

- [ ] Elegir el par, intercambiar lados, aplicar el lado activo y guardar al salir funciona como en la SPEC 01.
- [ ] Con cable, 2000, 4000 y 8000 Hz están grises y no responden.
- [ ] Funciona aunque la lectura de DPI, LOD y Sleep falle.
- [ ] Las siete tramas de Polling Rate son idénticas a las anteriores.

**Protocolo (`SettingsProtocol.cs`)**

- [ ] La app y HidSend no arrancan si alguna trama del modelo de datos no coincide byte a byte con la que arma `BuildRead` o `BuildWrite`.
- [ ] Las tres capturas del V6 se decodifican como: 5 etapas, activa la 2, LOD 2 mm, etapas 0 y 1 en 400 y 800, y Sleep en 173 de 1 min.
- [ ] Una captura con el checksum alterado se rechaza e informa esa regla.

**HidSend**

- [ ] `settings` imprime la trama cruda de cada lectura, incluidas las rechazadas con la regla que falló, y no envía ningún `0x07`.
- [x] `settings` muestra la etapa activa, el DPI de cada etapa en uso y las direcciones 173 y 183.
- [ ] Sin una lectura completa y válida, los comandos de escritura no crean respaldo ni envían `0x07`.
- [ ] La primera escritura crea el respaldo y las siguientes no lo modifican.
- [ ] `restore` muestra la fecha y los valores del respaldo antes de escribir.
- [ ] `restore` deja los valores iguales a los del respaldo y se niega a escribir si el modelo no coincide.
- [ ] `dpi`, `lod` y `sleep` rechazan un valor fuera de la lista sin enviar nada.
- [x] `dpi <valor> --overwrite` cambia el DPI de la etapa activa y no cambia cuál es la etapa activa.
- [x] `settings-all` prueba tanto sobrescribir una etapa como activar otra, y al terminar `settings` muestra los valores iniciales.
- [x] En el V8, los valores escritos se mantienen después de apagar y encender el mouse (FRENO B).

**Lectura en la app**

- [ ] El panel se dibuja antes de empezar la lectura.
- [ ] Hasta tener una lectura válida, DPI, LOD y Sleep están sin marcar y tocarlos no envía nada.
- [ ] Si la lectura falla, siguen sin marcar y se reintenta al volver a abrir el panel.
- [ ] Un cambio hecho en scyrox.net o con el botón de DPI se ve al volver a abrir el panel.
- [ ] Un valor fuera de la lista no marca ninguna opción, y en el V8 se puede tocar una para cambiarlo.

**Escritura en la app**

- [ ] En el V8, tocar una opción la aplica, la marca después de confirmarla y muestra una notificación. scyrox.net muestra el mismo valor.
- [ ] Tocar la opción que ya está aplicada no envía ningún `0x07`.
- [ ] Si otra etapa en uso ya tiene el DPI elegido, cambia solo la etapa activa. Si no la hay, cambia solo el DPI de la etapa activa.
- [ ] Cambiar Sleep deja el mismo valor en 173 y 183.
- [ ] Si falla la segunda escritura de Sleep, se intenta restaurar la primera y la notificación indica si se logró. Se puede verificar revisando el código, porque es difícil de provocar con el mouse real.
- [ ] Con el mouse dormido no se envía ningún `0x07` y se muestra el aviso correspondiente.
- [ ] Con un modelo desconocido o sin detectar, no se envía ningún `0x07` de DPI, LOD ni Sleep.
- [ ] Después de un cambio de enlace, la escritura sigue bloqueada hasta volver a confirmar el modelo.
- [ ] Con cable, solo responden las filas incluidas en `WiredWritable`.

**General**

- [ ] `scyroxtray.json` conserva solo `Low`, `High` y `Active`.
- [ ] El README documenta el panel, las direcciones, los modos de HidSend, el respaldo, la compatibilidad V8/V6 y la advertencia sobre combinar mouse y dongle de modelos distintos.
- [ ] `dotnet publish app\ScyroxTray\ScyroxTray.csproj -c Release` termina sin errores.

**Pendientes de probar con un V6 real (no bloquean el cierre de esta spec)**

- [ ] El panel muestra los valores leídos de DPI, LOD y Sleep con los botones deshabilitados.
- [ ] Tocar esos botones no envía ningún `0x07`.
- [ ] Polling Rate funciona igual que antes de esta spec.

---

## Decisions

**Organización**

- **Sí:** una sola spec con dos frenos. El diseño se aprueba antes de tocar el protocolo, y el protocolo se valida en el V8 antes de conectarlo a la app.
- **No:** separar la parte visual y las funciones en dos specs. Dejaría una versión intermedia con botones que no hacen nada.

**DPI**

- **Sí:** activar una etapa que ya tenga el DPI elegido y sobrescribir la activa solo si no hay ninguna. Conserva las etapas del usuario siempre que se puede.
- **No:** sobrescribir siempre la etapa activa. Puede dejar etapas repetidas al usar el botón de DPI del mouse.
- **No:** reconfigurar el mouse con cuatro etapas fijas. Pisa la configuración existente.

**Estado**

- **Sí:** el mouse es la única fuente de DPI, LOD y Sleep. Se pueden cambiar desde scyrox.net o con el botón del mouse, y una copia en `scyroxtray.json` quedaría desactualizada.
- **Sí:** leer al abrir el panel, después de dibujarlo. No demora el menú ni agrega trabajo de fondo.
- **No:** leer cada vez que se abre el menú. Serían unas 6 lecturas aunque no se use el panel.
- **Sí:** no marcar nada ante un valor fuera de la lista, pero permitir cambiarlo. Muestra la verdad sin bloquear al usuario.
- **Sí:** bloquear la escritura hasta tener una lectura válida. Sin ella no se sabe qué etapa está activa ni qué valor restaurar.

**Protocolo**

- **Sí:** armar las tramas nuevas con una única función, a partir de valores y direcciones constantes. La dirección del DPI depende de la etapa, y una constante por combinación sería más difícil de revisar. Es una excepción a la SPEC 01, limitada a estos ajustes.
- **No:** pasar las tramas de Polling Rate a esa función. Ya funcionan y siguen hardcodeadas.
- **Sí:** compartir `SettingsProtocol.cs` entre la app y HidSend. Los bytes validados son los mismos que usa la app.
- **Sí:** limitar la regla `byte6 = 0x55 - byte5` a las escrituras de 2 bytes. En las de 4 bytes se exige que los datos sumen `0x55`.
- **Sí:** rechazar más de 8 etapas. Es un límite defensivo, no un dato confirmado del protocolo.

**Modelos y cable**

- **Sí:** habilitar la escritura solo en modelos validados. Hoy es el V8, y el V6 muestra los valores sin poder cambiarlos.
- **Sí:** permitir la escritura desde HidSend en un V6. Es la forma de validarlo más adelante.
- **Sí:** cerrar esta spec sin probar el V6. No hay uno disponible y la app no le escribe estos ajustes.
- **Sí:** volver a exigir el modelo confirmado en cada cambio de enlace. El nombre guardado en memoria podría ser de otro mouse.
- **Sí:** habilitar cada fila con cable según el resultado de HidSend.

**Escritura y validación**

- **Sí:** marcar una opción solo después de releerla. La interfaz nunca muestra un valor que el mouse no confirmó.
- **Sí:** restaurar la primera dirección de Sleep si falla la segunda. Las dos tienen que tener el mismo valor.
- **Sí:** quitar un valor suelto que falle y frenar si falla una fila completa. Lo segundo cambia el diseño aprobado y lo decide el usuario.
- **Sí:** guardar el respaldo en un archivo que no se pisa. Permite volver al estado original aunque la prueba se corte.
- **Sí:** `--overwrite` solo en HidSend. Prueba la sobrescritura y su persistencia aunque otra etapa ya tenga ese DPI.

---

## Risks

| Riesgo | Mitigación |
| --- | --- |
| El V8 guarda DPI, LOD o Sleep en otras direcciones o con otro formato que el V6. | `settings` muestra las tramas crudas y la regla que falló antes de la primera escritura. Una lectura rechazada bloquea toda escritura. |
| Una dirección equivocada pasa la validación por casualidad y se escribe sobre otro ajuste. | FRENO B empieza con un solo valor (`lod 1`), comprobado en scyrox.net. Si aparece otro ajuste cambiado, se frena. |
| `restore` no recupera un ajuste ajeno a DPI, LOD y Sleep, porque el respaldo solo guarda esos valores. | Antes del FRENO B, el usuario anota o captura el resto de su configuración en scyrox.net. |
| La prueba se corta por la mitad y el mouse queda con valores de prueba. | El respaldo existe antes de la primera escritura y `restore` lo usa en otra corrida. |
| El respaldo es viejo o de otro mouse del mismo modelo. | Incluye la fecha, y `restore` la muestra junto con los valores antes de escribir. Para renovarlo hay que borrarlo a mano. |
| El mouse acepta la escritura y la relectura coincide, pero el valor no tiene efecto o no persiste. | FRENO B compara con scyrox.net y repite la lectura después de apagar y encender el mouse. |
| ScyroxTray, scyrox.net y HidSend hablan con el mouse a la vez y se mezclan las respuestas. | Cerrar los otros dos antes de cada prueba. Las lecturas nuevas descartan respuestas de otro comando o dirección. |
| scyrox.net abierta junto a la app cambia un valor después de la lectura del panel. | Antes de escribir DPI se vuelven a leer las etapas y la activa. La opción se marca solo si la relectura coincide. |
| Falla la segunda escritura de Sleep y las direcciones quedan distintas. | Se intenta restaurar la primera y se avisa. Si tampoco se puede, no se marca ninguna opción y elegir una reescribe las dos. |
| Las escrituras desgastan la memoria flash del mouse. | No se escribe un valor ya aplicado, no hay reintentos automáticos de escritura y `settings-all` se corre solo para validar. |
| La lectura al abrir el panel congela la interfaz, porque corre en el hilo de UI. | El panel se dibuja antes, la lectura corta en el primer fallo y cada bloque espera como máximo 1 s. |
| El modelo detectado es el del dongle y no el del mouse: un V6 con el dongle de un V8 quedaría habilitado para escribir. | Sin solución en esta spec. Se documenta en el README que no hay que combinar mouse y dongle de modelos distintos. |
| Una actualización de firmware cambia las direcciones o el formato. | Correr `HidSend settings` después de actualizar. La app no escribe si la lectura no es válida. |

---

## What is **not** in this spec

- Habilitar la escritura de DPI, LOD y Sleep en el V6.
- Valores fuera de las listas y entrada libre.
- Editar la cantidad de etapas de DPI o elegir qué etapa se modifica.
- Guardar DPI, LOD o Sleep en `scyroxtray.json`, o reaplicarlos al iniciar o reconectar.
- Actualizar el panel en vivo si se cambia el DPI con el botón del mouse.
- Mostrar DPI, LOD o Sleep en el tooltip.
- Pasar las tramas de Polling Rate a la función nueva.

Cada uno de esos, si aterriza, va en su propia spec.
