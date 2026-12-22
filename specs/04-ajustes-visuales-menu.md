# SPEC 04 — Ajustes visuales del menú (textos en inglés, Polling Rate y batería)

> **Status:** Approved
> **Depends on:** SPEC 01, SPEC 03
> **Date:** 2026-12-22
> **Objective:** Pulir el menú del tray pasando sus textos en español a inglés, centrando "Polling Rate" respecto de sus dos líneas de botones y eliminando el hueco entre el porcentaje y la batería.

---

## Scope

**In:**

- Textos del menú en `app/ScyroxTray/MenuForm.cs`:

  | Actual | Nuevo |
  | --- | --- |
  | `Salir` | `Exit` |
  | `Actual: {hz} Hz` | `Current: {hz} Hz` |
  | `{hz} Hz (cable)` | `{hz} Hz (wired)` |
  | `n/d` | `N/A` |

- "Polling Rate" centrado en vertical respecto de sus dos líneas de botones. Sigue en dos líneas y alineado a la izquierda con DPI, LOD y Sleep.
- Porcentaje de batería siempre a unos 6 px a la izquierda del ícono de batería, esté cargando o no. Lo mismo vale para `N/A`.
- Rayito a unos 4 px a la izquierda del texto del porcentaje, según el ancho real de ese texto.
- Los cambios valen para los temas claro y oscuro.
- `README.md`: "Salir" pasa a "Exit" en los dos esquemas del menú, y se actualiza cualquier mención a los otros tres textos del menú.

**Out of scope (for future specs):**

- Traducir las notificaciones y el tooltip de `TrayApp.cs`. El tooltip va a seguir diciendo `(cable)` aunque el menú diga `(wired)`.
- Traducir el README completo o los comentarios del código.
- Selector de idioma o archivos de recursos.
- Cambiar tamaños, colores o la forma del rayito, la batería y los botones.
- Cambiar el rayito del ícono de la bandeja (`IconFactory.cs`).
- Actualizar los diseños de referencia de `Assets/Visual ref`.

---

## Data model

Esta feature no introduce estructuras de datos nuevas ni cambia `scyroxtray.json`.

---

## Implementation plan

1. **`MenuForm.cs`: textos.** Cambiar `Salir` en `DrawExit`, `Actual:` y `(cable)` en `DrawPill`, y `n/d` en `DrawBattery`. Actualizar también los comentarios que citan esos textos. Prueba manual: compilar, abrir el menú y ver "Exit" sin cortes.

2. **`MenuForm.cs`: "Polling Rate".** En `DrawPanel`, pasar el centro de "Polling" de y=49 a y=67 y el de "Rate" de y=61 a y=79. El conjunto queda centrado en y=73, el punto medio de las dos líneas de botones. Prueba manual: abrir Settings y comparar con los botones.

3. **`MenuForm.cs`: batería y rayito.** En `DrawBattery`:
   - Alinear el borde derecho del texto a x=195, 6 px antes del ícono de batería (x=201), que no se mueve.
   - Medir el ancho real del texto, sin el margen que agrega `DrawString`.
   - Dibujar el rayito, con su tamaño actual de 20 px, de modo que termine 4 px antes del texto. Sigue centrado en vertical.

   Prueba manual: abrir el menú con y sin cable.

4. **`README.md`.** Cambiar "Salir" por "Exit" en las líneas 23 y 45, y actualizar las menciones a los otros textos del menú si las hay. Revisar que los esquemas sigan alineados.

Hay lugar de sobra para el caso más ancho: con `100%` y el rayito, el conjunto empezaría cerca de x=143, y el botón Settings termina en x=107.

Todas las medidas están en px a escala 100% y se escalan con `Sc()`, como el resto del menú.

---

## Acceptance criteria

- [ ] `dotnet build` de la app termina sin errores.
- [ ] El botón de salida dice "Exit", se ve completo y cierra la app al hacer clic.
- [ ] Si los Hz aplicados no coinciden con ningún lado del par, la píldora muestra `Current: {hz} Hz`.
- [ ] En ese mismo caso, con el límite del cable activo, la píldora muestra `{hz} Hz (wired)`.
- [ ] Sin lectura de batería, el menú muestra `N/A`.
- [ ] En `MenuForm.cs` no queda ningún texto visible en español.
- [ ] El centro vertical de "Polling Rate" coincide con el punto medio entre sus dos líneas de botones (±1 px a escala 100%).
- [ ] "Polling", "Rate", "DPI", "LOD" y "Sleep" empiezan en la misma x.
- [ ] Sin cable, el porcentaje queda a 6 px del ícono de batería (±1 px a escala 100%).
- [ ] Al conectar el cable, el borde derecho del porcentaje no se mueve.
- [ ] Con cable, el rayito aparece a la izquierda del porcentaje, a 4 px (±1 px a escala 100%), y no hay nada entre el porcentaje y la batería.
- [ ] Con `5%` y con `100%`, el rayito mantiene esa distancia y no toca el botón Settings.
- [ ] Todo lo anterior se ve igual en tema claro y oscuro.
- [ ] El README muestra "Exit" en los dos esquemas del menú.

Los casos `5%`, `100%` y `N/A` son difíciles de reproducir con el mouse real. Se pueden verificar fijando el valor temporalmente en el código, sin dejar ese cambio en el commit.

---

## Decisions

- **Sí:** centrar "Polling Rate" solo en vertical. Mantiene pareja la columna de títulos con DPI, LOD y Sleep.
- **No:** centrarlo también en horizontal. Quedaría desalineado del resto de los títulos.
- **Sí:** dejar el porcentaje siempre pegado a la batería. Elimina el hueco también sin cable, y el número no se mueve al enchufarlo.
- **No:** mover el porcentaje solo durante la carga. Dejaría el hueco en el uso normal.
- **Sí:** ubicar el rayito según el ancho real del texto. Una posición fija para `100%` dejaría un hueco con números más cortos.
- **Sí:** mantener fijo el ícono de batería y mover solo el texto y el rayito. Conserva el margen derecho del menú.
- **Sí:** pasar a inglés los cuatro textos del menú. Cambiar solo "Salir" lo dejaría con dos idiomas mezclados.
- **Sí:** `(wired)` en lugar de `(cable)`. "Wired" es el término habitual en inglés para un mouse conectado por cable.
- **No:** traducir las notificaciones y el tooltip en esta spec. Son muchos más textos y están en otro archivo. Hasta entonces conviven el menú en inglés y los avisos en español.
- **No:** agregar un sistema de idiomas. Es demasiado para cuatro textos fijos.

---

## What is **not** in this spec

- Traducción de las notificaciones, el tooltip o el README completo.
- Selector de idioma.
- Cambios de tamaño, color o forma en los íconos y botones.
- Cambios en el ícono de la bandeja o en los diseños de referencia.

Cada uno de esos puntos, si se hace, va en su propia spec.
