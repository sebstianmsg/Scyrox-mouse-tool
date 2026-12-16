# SPEC 01 — Menú de polling rate con par personalizable (125–8000 Hz)

> **Status:** Approved
> **Depends on:** —
> **Date:** 2026-12-15
> **Objective:** Reemplazar el toggle fijo 500/4000 por un menú donde el usuario elige, con botones, qué dos frecuencias de la lista fija (125, 250, 500, 1000, 2000, 4000, 8000 Hz) ocupan la píldora, manteniendo el menor a la izquierda y el mayor a la derecha.

---

## Scope

**In:**

- Soporte de 7 frecuencias fijas en el protocolo (`ScyroxDevice.cs`): 125, 250, 500, 1000, 2000, 4000, 8000 Hz, como constantes `byte[]` hardcodeadas, con el assert de checksum al arrancar para las 7.
- Decodificación inversa de `0x08 ReadFlashData` para las 7 frecuencias (`Hz = byte5 >= 16 ? byte5 / 16 * 2000 : 1000 / byte5`), con fallback al JSON si `byte6 != 0x55 - byte5` o el valor no está en la tabla.
- Rediseño de `MenuForm.cs` según `Assets/Visual ref/tray-svgs-v2` (replicado en GDI+, sin incrustar los `.svg`): fila superior con botón engranaje + flecha, píldora con el par elegido, panel "Polling Rate" desplegable hacia arriba con los 7 botones.
- Interacción del par en dos pasos, dentro de un modo edición:
  - Modo normal (por defecto): la píldora funciona como hoy; tocar un lado aplica esa frecuencia. El panel de 7 botones no está visible.
  - Botón engranaje → entra en modo edición: se despliega el panel "Polling Rate" y la píldora muestra que es editable (borde punteado o pulsando).
  - Paso 1: tocar un lado de la píldora lo selecciona para editar (resaltado claro). Por defecto, al entrar, queda seleccionado el lado izquierdo.
  - Paso 2: tocar un valor en el panel lo asigna al lado seleccionado.
    - El valor que ya ocupa el OTRO lado aparece deshabilitado (no se puede repetir).
    - El valor actual del lado seleccionado aparece marcado.
    - Si el valor elegido rompe el orden (ej. editar el izquierdo y elegir uno mayor que el derecho), los lados se intercambian automáticamente para mantener menor = izquierda (verde), mayor = derecha (azul).
  - Si el lado editado era el ACTIVO, la nueva frecuencia se aplica al mouse en el momento. Si era el inactivo, solo se guarda.
  - Salir del modo edición: tocar el engranaje de nuevo, Esc, o click fuera del menú. Se guarda en `scyroxtray.json` al salir.
  - En modo cableado: 2000/4000/8000 grises y no clickeables en el panel.
- Persistencia extendida en `scyroxtray.json`: el par elegido (2 valores) + cuál está activo, con migración del JSON viejo (`LastHz` → par 500/4000, activo = `LastHz`).
- Auto-bajar al cargar: al pasar a cableado usa el **valor más bajo del par elegido** (ya no 500 fijo).
- Límite de modo cableado (detectado por PID `0xF5F6`): los botones 2000/4000/8000 quedan visibles pero grises y no clickeables.
- Modo nuevo en `tools/HidSend`: `HidSend <hz>` acepta solo los 7 valores, setea esa frecuencia, relee con `0x08` e imprime `byte5/byte6` esperado vs leído con OK/FAIL.
- Actualización del `README.md`: nueva tabla de 7 frecuencias, su origen (fórmula del web driver de scyrox.net) y el comportamiento del menú.

**Out of scope (for future specs):**

- Detección del tipo de dongle por `info.type` (comando `0x01 EncryptionData`): queda fuera; se asume dongle 8K, los 7 valores válidos en wireless.
- Gating dinámico de frecuencias wireless según capacidad del dongle (type 1 = 4K, type 5 = 8K).
- Soporte para el Scyrox V6 u otros modelos (ya anotado como futuro en el README).
- Valores de polling fuera de la lista fija de 7 (entrada libre de frecuencia).

---

## Data model

### Separación de estado

- **Persistido (JSON):** `Low`, `High`, `Active` = la preferencia del usuario. Invariante: `Active ∈ {Low, High}`.
- **Runtime (NO se guarda):** `AppliedHz` = lo que el mouse tiene realmente (leído con `0x08` o el último enviado con éxito).

Casos en que `AppliedHz ∉ {Low, High}`:

- Cableado con par `> 1000` → `AppliedHz = 1000`; la UI muestra "1000 Hz (cable)" y ningún lado de la píldora como activo. `Active` no cambia.
- Al iniciar, `0x08` devuelve una frecuencia válida pero fuera del par (ej. cambiada desde scyrox.net) → NO escribir nada al mouse automáticamente; la UI muestra el valor real (ej. "Actual: 1000 Hz") y ningún lado activo hasta que el usuario toque uno.

Reglas asociadas:

- Al volver a wireless: se aplica `Low`, y `Active = Low` (se guarda).
- El tooltip del ícono muestra siempre `AppliedHz` (lo real), no `Active`.

### `scyroxtray.json` (persistencia extendida)

```jsonc
{
  "Low": 500,     // frecuencia del lado izquierdo (menor del par)
  "High": 4000,   // frecuencia del lado derecho (mayor del par)
  "Active": 500   // cuál de las dos está aplicada en el mouse (== Low o == High)
}
```

- Invariante: `Low < High`, ambos ∈ `{125, 250, 500, 1000, 2000, 4000, 8000}`, y `Active ∈ {Low, High}`.
- **Migración** del formato viejo (`{ "LastHz": 500 }` o `{ "LastHz": 4000 }`): `Low=500`, `High=4000`, `Active=LastHz`. Si falta todo o es inválido, default `Low=500, High=4000, Active=500`.
- `Settings.cs` pasa de exponer `LastHz` a exponer `Low`, `High`, `Active` (con validación en `Load()`). Se mantiene lectura tolerante del campo `LastHz` legado.
- Nota: el JSON real no lleva comentarios (los `//` son solo ilustrativos del spec).

### Tabla de frecuencias en `ScyroxDevice.cs`

Constantes `byte[]` (payload de 16, reportId `0x08`, checksum `0xEF`), una por frecuencia. `byte5 = Hz <= 1000 ? 1000/Hz : Hz/2000*16`; `byte6 = 0x55 - byte5`:

| Hz   | byte5 | byte6 |
|------|-------|-------|
| 125  | 0x08  | 0x4D  |
| 250  | 0x04  | 0x51  |
| 500  | 0x02  | 0x53  |
| 1000 | 0x01  | 0x54  |
| 2000 | 0x10  | 0x45  |
| 4000 | 0x20  | 0x35  |
| 8000 | 0x40  | 0x15  |

- Lista canónica ordenada: `static readonly int[] SupportedHz = { 125, 250, 500, 1000, 2000, 4000, 8000 }`.
- Lectura `0x08`: `Hz = byte5 >= 16 ? byte5/16*2000 : 1000/byte5`; válido solo si `byte6 == 0x55 - byte5` y `Hz ∈ SupportedHz`, si no → `null` (fallback al JSON).
- Límite cableado: `static readonly int WiredMaxHz = 1000` (frecuencias `> WiredMaxHz` deshabilitadas en modo `Link.Wired`).

### Estado de UI en `MenuForm.cs` (en memoria, no persistido aparte)

```csharp
int Low, High;        // par actual (reflejo de Settings)
int Active;           // lado aplicado
int AppliedHz;        // lo que el mouse tiene realmente (runtime)
bool EditMode;        // panel desplegado
enum Side { Low, High }
Side EditingSide;     // lado en edición (default Low al entrar)
```

---

## Implementation plan

1. **`ScyroxDevice.cs` — tabla de 7 frecuencias.** Reemplazar `Cmd500`/`Cmd4000` por un `Dictionary<int, byte[]>` (o 7 constantes + lookup) indexado por Hz, añadir `SupportedHz` y `WiredMaxHz`. Extender `AssertChecksums()` para validar las 7. Mantener firma `Set(int hz)` pero resolviendo el payload desde la tabla; `hz` no soportado → excepción de assert (nunca debería llegar desde la UI). Test manual: `dotnet build`, el assert de arranque pasa.

2. **`ScyroxDevice.cs` — decodificación `0x08` para las 7.** Reescribir `ReadFlashMode()` para usar `Hz = byte5 >= 16 ? byte5/16*2000 : 1000/byte5`, validando `byte6 == 0x55 - byte5` y `Hz ∈ SupportedHz`; si no, `null`. Test manual con `HidSend` (paso 9) tras tenerlo.

3. **`tools/HidSend` — modo `HidSend <hz>`.** Aceptar solo los 7 valores (rechazo con lista de válidos), setear con la secuencia `0x03`→`0x07`, releer con `0x08`, imprimir `byte5/byte6` esperado vs leído y un `OK`/`FAIL` final. Reusar la tabla de bytes. Si el mouse está en modo cableado (PID `0xF5F6`) y se pide 2000/4000/8000, rechaza con "> 1000 Hz solo en wireless" sin enviar nada. Agregar `HidSend all`: recorre las 7 frecuencias en orden (set + releer `0x08`), imprime una tabla `Hz / esperado / leído / OK-FAIL` y al final vuelve a dejar la frecuencia que tenía al empezar. Test manual: `HidSend 1000` en la PC con el mouse, verificar en scyrox.net.

   **CHECKPOINT:** frenar y esperar confirmación del usuario. Va a correr `HidSend all` y verificar en scyrox.net antes de tocar `MenuForm`. Si alguna frecuencia da FAIL, se saca de `SupportedHz` antes de seguir.

4. **`Settings.cs` — modelo `Low`/`High`/`Active` + migración.** Cambiar propiedades, validar invariantes en `Load()` (orden, pertenencia a `SupportedHz`, `Active ∈ {Low,High}`), migrar `LastHz` legado, default 500/4000/500. Test manual: borrar JSON → arranca con default; JSON viejo con `LastHz:4000` → migra a par 500/4000 activo 4000.

5. **`MenuForm.cs` — layout base rediseñado (modo normal).** Redibujar la tarjeta con la nueva fila superior (engranaje + flecha a la izquierda; %, rayo, batería a la derecha), píldora con `Low`/`High` dinámicos (ya no texto fijo), fila inferior (inicio + salir). Sin panel aún. Hit-testing de los dos lados de la píldora aplica esa frecuencia (comportamiento actual). Test manual: menú abre, píldora muestra el par guardado, tocar cada lado cambia la frecuencia.

6. **`MenuForm.cs` — píldora dinámica y estado `AppliedHz`.** Dibujar el thumb/activo según `Active`; manejar el caso `AppliedHz ∉ {Low,High}` (sin lado activo, etiqueta "Actual: N Hz" / "1000 Hz (cable)"). `TrayApp` setea `AppliedHz`. Test manual: forzar un valor fuera del par desde scyrox.net, abrir menú → ningún lado activo + etiqueta real.

7. **`MenuForm.cs` — panel Polling Rate y modo edición.** Engranaje despliega el panel hacia arriba (alto del form crece), flecha rota, grilla de 7 botones. Implementar el flujo de 2 pasos: seleccionar lado (default izquierdo), asignar valor, deshabilitar el valor del otro lado, marcar el actual, auto-swap para mantener `Low<High`, aplicar al mouse si el lado editado era el activo. Salir con engranaje/Esc/click-fuera guarda en JSON. Test manual: editar cada lado, verificar swap y persistencia.

8. **`MenuForm.cs` — gris en cableado.** En `Link.Wired`, botones `2000/4000/8000` grises y no clickeables en el panel. Test manual: conectar cable, abrir panel → esos 3 deshabilitados.

9. **`TrayApp.cs` — integración de comportamientos.** `Apply` usa el par; tooltip muestra `AppliedHz`; al iniciar, si `0x08` da valor fuera del par no escribe nada. Lógica de cable:
   - Si `Low <= 1000` → aplicar `Low`, `Active = Low` (se guarda).
   - Si `Low > 1000` → aplicar 1000 (`WiredMaxHz`); `Active` NO cambia; UI muestra "1000 Hz (cable)" sin lado activo.
   - Al volver a wireless → aplicar `Low`, `Active = Low` (se guarda).

   Test manual: ciclo conectar/desconectar cable con par 500/4000 Y con par 2000/8000; revisar tooltip y JSON.

10. **`README.md` — documentación.** Nueva tabla de 7 frecuencias con su origen (fórmula del web driver de scyrox.net), el flujo del menú/modo edición, el límite de cableado y el nuevo modo de `HidSend`. Actualizar el diagrama ASCII del panel.

Cada paso deja la app compilable.

---

## Acceptance criteria

**Protocolo (`ScyroxDevice.cs`)**
- [ ] El assert de arranque valida las 7 frecuencias; si alguna tuviera checksum ≠ `0xEF` o `byte6 ≠ 0x55 - byte5`, la app no arranca.
- [ ] `Set(hz)` con cada uno de los 7 valores envía la secuencia `0x03`→`0x07` correcta y scyrox.net muestra esa frecuencia.
- [ ] `ReadFlashMode()` devuelve el Hz correcto para los 7 valores y `null` cuando `byte6 ≠ 0x55-byte5` o el valor no está en `SupportedHz`.

**HidSend (`tools/HidSend`)**
- [ ] `HidSend 1000` setea 1000 Hz, relee con `0x08` e imprime `byte5/byte6` esperado vs leído con `OK` final.
- [ ] `HidSend 333` (o cualquier valor fuera de los 7) no envía nada y lista los 7 válidos.
- [ ] En cableado, `HidSend 4000` (o 2000/8000) rechaza con "> 1000 Hz solo en wireless" sin enviar.
- [ ] `HidSend all` recorre las 7 en orden, imprime tabla `Hz / esperado / leído / OK-FAIL` y restaura la frecuencia inicial al terminar.

**Persistencia (`Settings.cs`)**
- [ ] Sin JSON → arranca con `Low=500, High=4000, Active=500`.
- [ ] JSON viejo `{"LastHz":4000}` → migra a `Low=500, High=4000, Active=4000`.
- [ ] Tras editar el par y salir del menú, el JSON refleja `Low`/`High`/`Active` con `Low<High` y `Active ∈ {Low,High}`.

**Menú — modo normal (`MenuForm.cs`)**
- [ ] La píldora muestra el par guardado, menor a la izquierda (verde), mayor a la derecha (azul).
- [ ] Tocar un lado aplica esa frecuencia al mouse y la marca como activa.
- [ ] Si `AppliedHz ∉ {Low,High}`, ningún lado aparece activo y se muestra la etiqueta "Actual: N Hz" (o "1000 Hz (cable)" en cableado).

**Menú — modo edición**
- [ ] El engranaje despliega el panel hacia arriba con los 7 botones y la flecha rota.
- [ ] Al entrar en edición queda seleccionado el lado izquierdo por defecto.
- [ ] Tocar un valor del panel lo asigna al lado seleccionado; el valor del otro lado aparece deshabilitado; el valor actual del lado aparece marcado.
- [ ] Elegir un valor que rompe el orden intercambia los lados para mantener menor=izquierda / mayor=derecha.
- [ ] Editar el lado activo aplica la frecuencia al mouse en el momento; editar el inactivo solo guarda.
- [ ] Al editar el lado activo con un valor que provoca intercambio (ej. par 500/4000 activo 500, editar izquierdo → 8000 ⇒ par 4000/8000), `Active` pasa a ser el valor recién aplicado (8000), aunque haya quedado del lado derecho.
- [ ] Salir con engranaje, Esc o click fuera cierra el panel y guarda en JSON.
- [ ] En cableado, los botones 2000/4000/8000 del panel están grises y no responden al click.

**Comportamiento de cable (`TrayApp.cs`)**
- [ ] Con par 500/4000, al conectar el cable se aplica 500 (Low), `Active=500`, y queda guardado.
- [ ] Con par 2000/8000, al conectar el cable se aplica 1000 Hz, `Active` no cambia, y la UI muestra "1000 Hz (cable)" sin lado activo.
- [ ] Al volver a wireless se aplica `Low` y `Active=Low`.
- [ ] El tooltip del ícono muestra siempre `AppliedHz` (lo real), no `Active`.
- [ ] Al iniciar, si `0x08` devuelve un valor válido fuera del par, no se escribe nada al mouse y la UI muestra el valor real.

**Robustez (`TrayApp.cs` / `ScyroxDevice.cs`)**
- [ ] Mouse dormido (`0x03` devuelve offline): en cualquier flujo que escriba (tocar píldora, editar el lado activo, conectar/desconectar cable) no se envía el `0x07`, se muestra "Mouse dormido o desconectado — movelo y probá de nuevo", y ni `AppliedHz` ni `Active` cambian.
- [ ] Si el envío falla o el `0x08` posterior no confirma el valor, `AppliedHz` y `Active` quedan como estaban y se muestra el error; la UI nunca muestra como aplicada una frecuencia que el mouse no tiene.

---

## Decisions

- **Sí:** 7 frecuencias como `byte[]` hardcodeados verificados contra la fórmula del web driver de scyrox.net (`byte5 = Hz<=1000 ? 1000/Hz : Hz/2000*16`). Fiel a la regla del proyecto "no se generan los bytes"; la fórmula solo documenta el origen, los valores van como constantes con assert.
- **No:** generar los bytes en runtime con la fórmula. Rompería el principio de bytes capturados/constantes y el assert de arranque dejaría de tener sentido.
- **Sí:** checkpoint tras el paso 3 para validar las 7 con `HidSend all` en hardware real antes de tocar la UI. Si alguna da FAIL, se saca de `SupportedHz` antes de seguir, evitando construir UI sobre un protocolo no confirmado.
- **Sí:** separar estado persistido (`Low/High/Active`, la preferencia) de runtime (`AppliedHz`, lo real). Permite reflejar con fidelidad lo que el mouse tiene aunque difiera del par (cable, cambio externo desde scyrox.net).
- **No:** forzar la escritura al mouse al iniciar si `0x08` devuelve un valor fuera del par. Evita pisar un cambio hecho por el usuario en scyrox.net; se muestra el valor real y se espera acción explícita.
- **Sí:** flujo de edición en dos pasos (seleccionar lado → asignar valor) dentro de un modo edición. Evita cambios accidentales del par en el uso normal y mantiene la píldora como toggle rápido por defecto.
- **No:** entrada libre de frecuencia. El pedido explícito es botones con valores predeterminados para no dar "libre albedrío".
- **Sí:** auto-swap para mantener `Low<High`. El pedido fija menor=izquierda (verde) / mayor=derecha (azul) como invariante visual.
- **Sí:** límite de cableado por PID `0xF5F6` (ya detectado hoy), sin leer `info.type`. El límite de 1000 Hz en cable no depende del tipo de dongle; `info.type` sale del `0x01 EncryptionData` (bytes aleatorios) y queda fuera de alcance.
- **No:** gating de frecuencias wireless por capacidad del dongle (type 1 = 4K, type 5 = 8K). Se asume dongle 8K; queda como spec futura.
- **Sí:** migración tolerante del JSON viejo (`LastHz` → par 500/4000, activo = `LastHz`). No rompe instalaciones existentes.
- **Sí:** replicar el diseño `tray-svgs-v2` en GDI+ (como el `MenuForm` actual), no incrustar los `.svg`. Coherente con el `LEEME.md` (batería y píldora cambian con datos y se animan).

---

## Risks

| Riesgo | Mitigación |
| --- | --- |
| Alguna de las 5 frecuencias nuevas (125/250/1000/2000/8000) no responde igual en el firmware real pese a coincidir la fórmula. | Checkpoint tras el paso 3: `HidSend all` valida las 7 contra scyrox.net antes de tocar la UI; la que dé FAIL se saca de `SupportedHz`. |
| `0x08 ReadFlashData` devuelve `byte5` con otra codificación para valores no capturados (solo 500/4000 estaban confirmados). | La decodificación valida `byte6 == 0x55-byte5` y pertenencia a `SupportedHz`; ante cualquier mismatch cae al JSON en vez de mostrar un valor falso. |
| Enviar 2000/4000/8000 en modo cableado (máx. real 1000) deja el mouse en estado inconsistente. | UI gris + no clickeable para esos 3 en cable; `HidSend` los rechaza; al cargar se aplica `Low` (o 1000 si `Low>1000`) en lugar del valor alto. |
| La UI muestra como aplicada una frecuencia que el mouse no tiene (envío fallido, mouse dormido, 0x08 sin confirmar). | `AppliedHz`/`Active` solo cambian tras confirmación; en fallo/dormido se mantiene el estado previo y se muestra el error. |
| El par guardado en JSON queda inválido por edición manual o versión futura (orden roto, valor fuera de los 7, `Active` fuera del par). | `Settings.Load()` valida invariantes y cae al default 500/4000/500 ante cualquier inconsistencia. |
| El panel desplegable hacia arriba se sale de la pantalla cerca del borde superior. | Reusar el clamp de `ShowAtCursor` al `WorkingArea`, recalculando alto/posición al abrir el panel. |
| Dongle no-8K (type 1 = 4K): el usuario podría elegir 8000 y no aplicarse. | Fuera de alcance declarado; se asume dongle 8K. Documentado en README como limitación conocida y spec futura. |
| Desgaste de flash: `0x07` es WriteFlashData, cada cambio de Hz escribe en la memoria del mouse. Un bug que escriba en bucle (reintentos infinitos, eventos de cable repetidos) la desgasta. | Nunca escribir si `AppliedHz` ya es el valor pedido. Máximo 2 reintentos por acción. Debounce de eventos de cable (ignorar cambios de PID repetidos en < 2 s). |
| Carrera al conectar/desconectar el cable: al cambiar el PID, el dispositivo tarda en estar listo y el envío inmediato puede fallar. | Esperar ~500 ms tras detectar el nuevo PID antes de escribir; si falla, 1 reintento a los 1000 ms; si vuelve a fallar, mostrar error sin más reintentos. |
| Actualización de firmware del mouse/dongle cambia el protocolo (bytes, checksum o codificación de `0x08`). | Documentar en README que el protocolo es del firmware 2.22. Tras actualizar firmware, correr `HidSend all` antes de usar la app; si hay FAIL, no usar la app hasta re-capturar. |
| Batería: a 8000 Hz la autonomía baja bastante respecto a 4000. | Sin cambio de lógica. Mencionarlo en README; opcional: en el tooltip, si `AppliedHz = 8000`, agregar "(alto consumo)". |

---

## What is **not** in this spec

- Detección del tipo de dongle por `info.type` (`0x01 EncryptionData`).
- Gating dinámico de frecuencias wireless según capacidad del dongle (4K vs 8K).
- Soporte para el Scyrox V6 u otros modelos.
- Entrada libre de frecuencia (fuera de los 7 valores predeterminados).

Cada uno de esos, si aterriza, va en su propia spec.
