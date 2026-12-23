# SPEC 05 — Efecto glass permanente y tipografía Inter

> **Status:** Approved
> **Depends on:** SPEC 03, SPEC 04
> **Date:** 2026-12-22
> **Objective:** Dar al menú del tray un fondo translúcido que no dependa del modo de energía de Windows y pasar sus textos a Inter, sin cambiar la disposición ni los colores.

---

## Scope

**In:**

- Fondo glass dibujado por la app (`GlassBackdrop.cs`): captura de lo que hay detrás, desenfoque y tinte con `Theme.CardBg` al 60%.
- Inter Regular y SemiBold incluidas en el exe (`AppFonts.cs`, `Fonts/`), con su licencia.
- Reflejo tenue en el borde superior de las dos tarjetas.
- Temas claro y oscuro.
- `README.md`.

**Out of scope (for future specs):**

- Animaciones.
- Fondo que se actualice con el menú abierto.
- Cambios de colores, disposición o tamaño de los botones.

---

## Data model

No introduce datos persistidos ni cambia `scyroxtray.json`. La captura vive solo en memoria y se descarta al ocultar el menú.

---

## Implementation plan

1. **`GlassBackdrop.cs`.** Capturar con margen, reducir a 1/8, desenfocar, ampliar y teñir. Si la captura falla, el menú usa el fondo sólido.
2. **`MenuForm.cs`: fondo.** Capturar antes de `Show()` una zona que incluya el panel Settings.
3. **`AppFonts.cs`.** Cargar las fuentes incluidas. Si fallan, usar Segoe UI.
4. **`MenuForm.cs`: textos.** Reemplazar Segoe UI. Botones de Polling Rate a 8.25 px; los de DPI, LOD y Sleep, igual pero con un mínimo de 9 px reales.
5. **`README.md`.**

---

## Acceptance criteria

- [ ] `dotnet build` de la app termina sin errores.
- [ ] El glass se ve igual con ahorro de batería y con los efectos de transparencia desactivados.
- [ ] El texto se lee sobre fondos blancos, negros y con mucho detalle, en los dos temas.
- [ ] Ningún texto sobresale ni se recorta a 100%, 125%, 150% y 175%.
- [ ] El hueco entre las dos tarjetas sigue transparente.
- [ ] Al abrir Settings, el fondo no muestra el propio menú.
- [ ] Capturar y desenfocar tarda menos de 30 ms.
- [ ] Abrir y cerrar el menú muchas veces no aumenta la memoria de forma sostenida.
- [ ] Todas las funciones del menú siguen respondiendo.

---

## Decisions

- **No:** Acrylic de Windows. El sistema lo reemplaza por un color sólido con el ahorro de batería.
- **Sí:** fondo fijo, capturado al abrir. El menú se abre por pocos segundos y así no hay trabajo continuo.
- **Sí:** incluir Inter en el exe. No requiere instalarla en cada equipo.
- **Sí:** dos tamaños de botón a escala 100%. A 8.25 px "1600" se confunde con "1800"; a 9 px "4000 Hz" queda casi sin margen.
