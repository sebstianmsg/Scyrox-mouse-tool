# Menú Settings: SVG y especificación

Medidas en px a 1x. Fuente: Segoe UI Variable / Segoe UI. Reemplaza al panel "Polling Rate" y al botón del engranaje de `tray-svgs-v2`; lo demás sigue igual.

## Botón Settings (96x36, radio 8, en x=11 y=11 de la tarjeta)
- Orden: engranaje (18x18, x=6), texto "Settings" (10 bold, x=30.7), flecha ^ (12x12, x=77).
- Abierto: fondo hover (#F2F2F2, oscuro #383838) y flecha girada 180 grados.

## Panel Settings (248x250, radio 8)
- Se abre hacia arriba, 8 px por encima de la tarjeta (248x163).
- Título "Settings": 10.5 bold, x=14.7, centrado en y=22.
- Etiquetas de fila: 9 bold, x=14.6. "Polling Rate" va en dos líneas.
- Botones: 41x28, radio 14, texto 9 bold. Columnas en x = 59, 104, 149, 194.

| Fila | y | Opciones |
|---|---|---|
| Polling Rate | 41 y 77 | 125, 250, 500, 1000 / 2000, 4000, 8000 Hz |
| DPI | 121 | 400, 800, 1600, 3200 |
| LOD | 165 | 0.7 mm, 1 mm, 2 mm |
| Sleep | 209 | 1 min, 5 min, 10 min, 30 min |

- Dividers: 222x1, x=13, en y = 113, 157 y 201. Color #E3E3E3 (oscuro #3D3D3D).

## Estados de los botones
- DPI, LOD y Sleep: una sola opción elegida por fila, en verde #15803D con texto blanco.
- Polling Rate: dos elegidas, la menor en verde y la mayor en azul #2563EB. La del lado que se edita lleva anillo blanco; la del otro lado va atenuada.
- Sin seleccionar: fondo #EDEDED y texto #5C5C5C (oscuro #3A3A3A y #C8C8C8).
- Con cable, 2000, 4000 y 8000 Hz van grises (chip-*-deshabilitado-cable).

## Archivos
- menu-settings-*-abierto / cerrado: menú completo, con margen para la sombra.
- panel-settings-*: el panel solo.
- boton-settings-*, chip-*, divider-*: piezas sueltas.
- Los que no dicen claro ni oscuro sirven para los dos temas.
