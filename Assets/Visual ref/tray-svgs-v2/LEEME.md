# Menú del tray: SVG y especificación (v2)

Medidas en px a 1x. Fuente: Segoe UI Variable / Segoe UI.

## Estructura del menú (tarjeta de 248 de ancho, radio 8, padding 8)
1. Fila superior (40 de alto)
   - Izquierda: botón engranaje + flecha ^ (50x36). Abre/cierra el panel Polling Rate.
   - Derecha: "90%" + rayo de carga (solo si está cargando) + batería. Separación 8 entre cada uno.
2. Separador 1 px
3. Píldora (222x36): muestra las 2 frecuencias elegidas. Menor SIEMPRE a la izquierda (verde #15803D), mayor SIEMPRE a la derecha (azul #2563EB). El fondo se desliza en 0.22 s ease.
4. Separador 1 px
5. Fila inferior (40 de alto): izquierda botón "Iniciar con Windows" (36x36), derecha botón "Salir".

## Panel Polling Rate
- Se despliega HACIA ARRIBA, 8 px por encima del menú, mismo ancho (248), padding 12.
- Animación: opacidad 0 a 1 en 0.2 s y desplazamiento de 12 px a 0 en 0.24 s (cubic-bezier(.2,.8,.2,1)). La flecha ^ gira 180 grados al abrir; el engranaje queda con fondo #F2F2F2.
- Título "Polling Rate" (13 semibold). Debajo, grilla de 4 columnas, separación 6, botones 51x34 redondeados:
  125, 250, 500, 1000, 2000, 4000, 8000 Hz.
- Siempre hay exactamente 2 elegidas. Tocar una no elegida reemplaza a la más antigua de las dos. Tocar una ya elegida no hace nada.
- Colores: la elegida menor en verde, la mayor en azul (igual que su lado en la píldora), las demás fondo #EDEDED texto #5C5C5C.
- Al cambiar el par, el lado seleccionado de la píldora (izq/der) se mantiene.

## Colores
Claro: tarjeta #FFFFFF, borde #E3E3E3, texto #1B1B1B, secundario #5C5C5C, fondo píldora #EDEDED, hover #F2F2F2.
Oscuro: tarjeta #2B2B2B, borde #3D3D3D, texto #F3F3F3, secundario #C8C8C8, fondo píldora #3A3A3A, hover #383838.
Batería: relleno #16A34A (oscuro #22C55E), ancho = 21 * % / 100.
Carga: círculo #FEF9C3 (oscuro rgba(250,204,21,0.22)), rayo #FACC15 con borde #1B1B1B de 1 px.
Iniciar con Windows activo: fondo #DCFCE7, ícono y punto #15803D (oscuro: #1F3A2A, #4ADE80, #22C55E).

## Archivos
- menu-*-abierto / cerrado: menú completo de referencia (con margen para la sombra).
- menu-claro-ejemplo-125-8000-der: ejemplo con otro par, lado derecho elegido y sin carga.
- panel-polling-rate-*: el panel solo.
- chip-*: los 3 estados de un botón de frecuencia.
- boton-engranaje-cerrado / abierto, icono-engranaje, icono-flecha-arriba.
- pill-izq / pill-der, bateria-*, icono-cargando*, inicio-on / off, icono-power, icono-salir.
Los íconos sueltos usan currentColor. La batería y la píldora conviene hacerlas en código (cambian con datos y se animan); los SVG son la referencia exacta.
