# Mensajería RabbitMQ por instalación

Ver el [ADR 0050](../decisions/0050-rabbitmq-y-calendario-por-eventos.md) y la [premisa de reposo](../architecture/backend.md#trabajo-en-reposo). Los comandos de prueba crean contenedores descartables. El corte de una instalación con datos requiere una ventana y copias verificadas.

## Desarrollo

Con Aspire, el AppHost referencia `rabbitmq` y espera su disponibilidad. El origen local y los volúmenes sobreviven al reinicio. Apagá siempre con `aspire stop`. Para una base previa con trabajo, mantené el binario anterior hasta completar el drenaje. La API actual nunca ejecuta el transporte previo. No borres los volúmenes para resolver un error de arranque.

## Antes de cambiar de transporte

1. Reproducí primero el corte en una copia aislada. Guardá las copias de la base, las claves de protección y la configuración. Registrá la versión de cada réplica y el origen asignado. Reservá capacidad para tres sesiones directas de PostgreSQL por réplica con calendario (publicación, alertas y agenda), además de sus pools, y una conexión AMQP con canales para cada partición. Validá `LISTEN`, locks de sesión y permisos de triggers para las tablas del proveedor. Un pool en modo transacción no sirve para esas sesiones.
2. Usá el mismo UUID de origen, reloj sincronizado, catálogo de módulos y jobs para las réplicas de una instalación. Cada réplica de la imagen de Azure crea un nodo privado de RabbitMQ 4.4.2 con colas quorum y entrega diferida. Comprobá capacidad de memoria y espacio temporal con los módulos activos.
3. Aplicá la [migración aditiva](migracion.md) `AddDispatchOutbox`. Hacé el drenaje con una única instancia del binario anterior en modo Solo. Bloqueá nuevos ingresos y revisá las colas, el trabajo incierto y los jobs en curso. Detené todas las instancias antes de activar RabbitMQ. Nunca operes simultáneamente las dos versiones de la API sobre la misma base.
4. Si existen las tablas de Wolverine, contá los mensajes entrantes agrupados por `status` y `message_type`, los salientes y los errores. Sólo pueden quedar recibos `Handled`. Revisá los programados a futuro y los estacionados por módulos apagados. Si queda trabajo, mantené la ruta anterior hasta vaciarlo o resolverlo con el responsable del efecto. El corte no traduce, descarta ni adelanta mensajes de Wolverine.
5. Configurá en el gestor de secretos de la API `Messaging__Origin` con el UUID estable de esa instalación. Eliminá cualquier selector de transporte previo. Arrancá una réplica con los consumidores y calendario habilitados. El arranque verifica origen y drenaje. El primer enlace bloquea nuevas inserciones en las colas anteriores existentes.
6. Comprobá la salud del broker y del calendario, un correo de prueba con destino controlado, su recibo y el relevo a la segunda réplica antes de habilitar tráfico. Mantené todos los consumidores activos en cada réplica. Una réplica que publique en su nodo privado necesita sus propios consumidores. Aislá las copias de prueba de la base y de los proveedores reales.

## Publicación

El provisionador genera `messaging-origin` una vez por instalación. Respaldalo junto con la base. Antes de migrar, el workflow exige la referencia a ese secreto y rechaza una conexión externa `ConnectionStrings__rabbitmq`. La [imagen](../deploy/api.Dockerfile) usa un [arranque conjunto](../deploy/start-api.sh) con AMQPS por loopback, certificado y credencial efímeros. No expongas puertos del broker.

La persistencia entre revisiones depende de PostgreSQL. El evento queda en `dispatch.events` hasta completarse. Si cae sólo el proceso del broker, el supervisor intenta reiniciarlo hasta tres veces con sus datos locales. Si se pierde la réplica, el nuevo publicador toma el lock de sesión y ejecuta `dispatch.recover()` para volver a publicar los avisos pendientes, incluidos los confirmados sin completar. Los recibos y controles de los efectos externos siguen vigentes. No montes un directorio de datos compartido entre nodos. La pérdida de la base requiere restauración.

En actualizaciones compatibles mantené una réplica caliente en modo Single. `/alive` comprueba el proceso y `/health` devuelve 503 hasta la primera suscripción completa al broker local. Una caída posterior deja la salud degradada y permite confirmar webhooks persistidos. Verificá que vuelva a Healthy y que no crezca el pendiente. Si desaparece la única réplica, el arranque en frío y la recuperación pueden demorar los turnos. El primer corte desde Wolverine requiere la ventana indicada arriba.

## Recuperación y vuelta

Consultas puntuales de diagnóstico, sin cuerpos ni secretos.

```sql
SELECT queue, count(*) FILTER (WHERE published_at IS NULL) AS unpublished,
       count(*) FILTER (WHERE completed_at IS NULL) AS open,
       count(*) FILTER (WHERE failure IS NOT NULL) AS failed,
       min(due_at) FILTER (WHERE completed_at IS NULL) AS earliest
FROM dispatch.events GROUP BY queue ORDER BY queue;
SELECT queue, count(*) FROM dispatch.quarantine GROUP BY queue;
```

Si se pierde el nodo privado, verificá el reinicio del supervisor o reemplazá la réplica manteniendo su base y origen. Para un broker independiente, recuperá el vhost y la conectividad. La reconexión del publicador recupera los eventos sin recibo desde PostgreSQL. Si una cola fue borrada con el broker aún vivo, verificá el catálogo y reiniciá el publicador para forzar esa recuperación. Una operación con proveedor incierto requiere conciliación en su módulo antes de resolver una falla. No reenvíes en masa ni limpies la cuarentena sin identificar el origen.

Para volver a Wolverine, cortá ingresos, esperá los vencimientos y el cierre de todo evento, resolvé errores y cuarentenas y detené todos los hosts. Con el UUID correcto ejecutá `SELECT dispatch.release(@origin)` como comando parametrizado. Sólo si devuelve `true` restaurá el binario anterior compatible en una única réplica. La API nueva no puede cambiar de transporte por configuración. La vuelta conserva los recibos y vuelve a introducir las consultas de la ruta anterior. No reviertas la migración como parte del cambio de ruta. Si el drenaje es imposible, conservá RabbitMQ y los registros para investigar.

### Señal perdida y restauración

Si el aviso se pierde con la conexión aparentemente sana, un evento puede esperar hasta la siguiente señal. Ante una fila sin publicar y con el publicador conectado, ejecutá una vez `SELECT pg_notify('dispatch_ready', '')` en esa base y comprobá el recibo. Para una fila ya publicada sin recibo, revisá primero el plazo, los consumidores y las reservas. Si se perdió la cola, la recuperación al retomar el liderazgo puede producir copias físicas del mismo ID. Se omiten las que conservan su recibo. No uses el aviso de recuperación como tarea periódica.

Al restaurar una copia antigua, mantené desconectados los proveedores, los consumidores y el broker original. Conservá un inventario de los efectos posteriores a la copia y conciliá las entregas externas antes de autorizar nuevos envíos. Un reinicio normal conserva el origen. Una bifurcación de la base necesita otro origen y un broker o vhost aislado. El cambio de linaje con trabajo abierto no está automatizado y el control de origen rechaza un UUID diferente. Nunca fuerces el corte borrando filas.

La alarma técnica de calendario es la única entrega reconstruible que `dispatch.release` puede cerrar sin recibir. El registrador la recalcula al arrancar. Una alarma con falla, cualquier efecto pendiente y la cuarentena bloquean la vuelta. El estado de salud de mensajería se lee en memoria. Después de resolver fallas, verificá los contadores y renová las sesiones para refrescar ese estado.

## Medir en reposo

Usá una consola nueva en la raíz. El modo estricto levanta RabbitMQ y los módulos con proveedores de prueba. Hace un control positivo de entrega y de la instrumentación antes de contar SQL en las ventanas de uno y dos hosts. El observador usa otro rol. Mantiene los relojes de mantenimiento. Si hay trabajo efectivo durante la muestra, revisá los contadores y repetí la ventana sin actividad.

```powershell
$env:IDLE_MESSAGING_SECONDS = '65'
$env:IDLE_MESSAGING_OUTPUT = Join-Path $env:TEMP 'mensajeria-reposo.json'
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class "ArquitecturaBase.Api.IntegrationTests.Messaging.IdleMessagingTests"
```

La medición de 65 a 125 segundos controla SQL del servidor, incluso consultas sin resultados. No certifica un día completo, otras bases, tráfico de Redis, el costo del clúster ni protocolos externos. Tampoco ve un reloj que se despierta sin consultar nada, como el de los límites de pedidos ([desvíos](../architecture/backend.md#trabajo-en-reposo)).

## Medir durante entregas

La prueba de carga pausa un proveedor simulado para detectar transacciones abandonadas y después guarda veinte correos en transacciones independientes. Repite la secuencia alternando escrituras entre dos réplicas. Comprueba los intentos por destinatario y espera los recibos. El tiempo incluye el drenaje. La CPU corresponde al proceso de pruebas con los hosts y el observador. Los contadores SQL de primer nivel y sus bytes de WAL corresponden a los roles de la API.

```powershell
$env:RABBIT_LOAD_OUTPUT = Join-Path $env:TEMP 'mensajeria-carga.json'
pwsh -NoProfile -File harnesses/carril/carril.ps1 -- dotnet test --project tests/ArquitecturaBase.Api.IntegrationTests/ArquitecturaBase.Api.IntegrationTests.csproj -- --filter-class "ArquitecturaBase.Api.IntegrationTests.Messaging.RabbitLoadTests"
```
