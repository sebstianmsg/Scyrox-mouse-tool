# SVG del menú del tray

Medidas en px (1x). Fuente: Segoe UI Variable / Segoe UI.

| Archivo | Qué es |
|---|---|
| bateria-100/75/50/25/10/0.svg | Batería 30x15. Relleno verde #16A34A, ancho = 21 * % / 100 (x=3, y=3, alto 9) |
| pill-500.svg / pill-4000.svg | Selector 222x36. Fondo #EDEDED; 500 Hz = #15803D, 4000 Hz = #2563EB; texto seleccionado blanco, el otro #5C5C5C |
| inicio-on.svg / inicio-off.svg | Botón "Iniciar con Windows" 36x36. On: fondo #DCFCE7, ícono #15803D y punto verde. Off: sin fondo, ícono #5C5C5C |
| icono-power.svg / icono-salir.svg | Íconos sueltos con currentColor |
| menu-claro.svg / menu-oscuro.svg / menu-claro-4000hz.svg | Menú completo 248x158 (con margen para sombra) |

Menú: tarjeta 248 de ancho, radio 8, borde #E3E3E3 (oscuro: fondo #2B2B2B, borde #3D3D3D, texto #F3F3F3).
Orden: fila superior (90% + batería a la izquierda, botón de inicio a la derecha) / separador / píldora / separador / Salir.
Animación de la píldora: el fondo se desliza y cambia de color en 0.22 s ease.
