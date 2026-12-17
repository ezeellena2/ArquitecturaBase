# Control de diseño de Notificaciones

Prueba local de [C8](../../docs/plans/2026-11-19-procesos-cargados-a-mano.md#c8-notificaciones) con Node y sin dependencias. Usa el ejecutor de pruebas de Node. No llama al asistente ni ejecuta el HTML.

## Entradas y ejecución

Desde la raíz del backend, para revisar la [matriz](../../docs/specs/2026-12-16-notificaciones-casos.md) más el visor local exportado, en una consola de PowerShell:

```powershell
$env:NOTIFICATIONS_VIEWER = Join-Path $HOME 'Desktop/Notificaciones - ArquitecturaBase/Notificaciones.html'
node --test harnesses/notifications/design.test.mjs
```

Si la copia está en otro lugar, usar su ruta. Sin la variable sólo se controla la matriz. El segundo test se informa como omitido. Con una ruta incorrecta debe fallar. El visor conserva el catálogo JSON de capturas y enlaces dentro del propio HTML. Si cambia el formato, revisar el lector y conservar los controles. No subir el visor privado al repositorio.

## Interpretación

- Cada fila AV tiene identificador único, corte, nivel de prueba, referencia visual o guion largo, condición y resultado esperado. Los cortes van de C8.0 a C8.6. Cada número corresponde a un tablero del índice.
- El visor debe tener cada tablero una sola vez en el índice. Se verifican firma y dimensiones declaradas de los PNG, destino y límites de las zonas enlazadas y continuidad de las secuencias con flechas en los tres anchos. El fallo identifica el caso o el tablero. Para un control negativo, en una copia del visor quitar el vínculo de NOT-18 a NOT-19 en 390 px. Debe fallar AV-33. Nunca editar el original para probar.
- El resultado no dice si el botón correcto ocupa la zona, si la pantalla es accesible o si se envió un correo. Revisar visualmente [el recorrido](../../../ArquitecturaBaseFront/docs/design/notificaciones.md). La lógica requiere servicios y pruebas reales por corte. Un test omitido no es evidencia de un visor válido.

Registrar fecha, versión de diseño, anchos, pruebas ejecutadas, fallas y pendientes en la [revisión](../../docs/reviews/2026-12-16-notificaciones.md). El producto no depende de estos archivos.
