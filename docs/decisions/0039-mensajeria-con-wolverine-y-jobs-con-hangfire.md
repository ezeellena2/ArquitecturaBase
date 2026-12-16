# ADR 0039: mensajería con Wolverine y jobs con Hangfire

## Estado

El [ADR 0050](0050-rabbitmq-y-calendario-por-eventos.md) define el transporte RabbitMQ y el calendario pasivo. Las reglas que siguen sobre el modo Solo describen la ruta anterior.

**Reemplazada en parte por el [ADR 0049](0049-cero-consultas-de-descubrimiento-en-reposo.md) el 2026-12-15.** Queda sin efecto la autorización de los puntos 6 y 8 para buscar trabajo periódicamente en reposo.

**Aceptada**, 2026-12-07, por decisión del titular: «Pasamos a wolverine y hangfire». Reemplaza al
[ADR 0038](0038-los-workers-esperan-un-aviso.md), que despertaba a los workers con un aviso propio de PostgreSQL. Rige con
[AB-292](https://ezequielellena0003.atlassian.net/browse/AB-292), por los cortes de
[su plan](../plans/2026-11-27-produccion-por-cliente.md#mensajería-con-wolverine-y-jobs-con-hangfire-mw-2026-12-07).

**Enmendada el 2026-12-07** con MW1 ([AB-294](https://ezequielellena0003.atlassian.net/browse/AB-294)) y la revisión de
Antigravity ([AB-293](https://ezequielellena0003.atlassian.net/browse/AB-293),
[informe](../reviews/2026-12-07-antigravity-mensajeria-wolverine.md)), verificada contra el código de Wolverine 6.67.1. Cambian
cómo entra el outbox (punto 2), el código generado (punto 4) y cuándo llega Hangfire (punto 8).

**Enmendada el 2026-12-12** con M4 de la [revisión integral](../reviews/2026-12-12-claude-revision-integral.md): que un
handler no deje escapar el texto de una excepción de terceros (punto 5) lo cumple una sola guarda, no cada servicio.
`SanitizedMessageFailures`, un middleware de Wolverine para todas las cadenas, relanza cualquier falla como
`SanitizedMessageException`, con sólo el nombre de su tipo, antes de los reintentos, el log y la cola de errores; la cancelación
sigue de largo y un handler nuevo queda cubierto sin hacer nada. Los servicios dejan pasar la excepción tal cual, así el tipo que
queda es el real. Lo prueba `MessageHandlerFailureTests`: hace fallar a todos los `*Handler` con un dato personal y lee
`wolverine_dead_letters` y el log.

Siguen vigentes:
- la transacción explícita por caso de uso ([ADR 0001](0001-transaccion-explicita-por-caso-de-uso.md));
- el contenido de lo que espera, cifrado y dentro de la transacción ([ADR 0015](0015-colas-transaccionales-cifradas.md));
- la robustez sólo para lo que sale del sistema ([ADR 0018](0018-robustez-proporcional-al-efecto.md)).

El [ADR 0045](0045-sincronizacion-jira-en-segundo-plano-y-video-en-streaming.md) aplica este patrón al refresco de Jira de Soporte.

## Contexto

Hoy hay 25 workers propios. Unos diez preguntan a la base cada 1 o 2 segundos aunque no haya trabajo, así que la Api se
cobra como activa todo el día y el log crece ([AB-271](https://ezequielellena0003.atlassian.net/browse/AB-271)). Cada uno
resolvió a su manera los reintentos, lo que falla y quién borra lo terminado.

El titular pidió separar dos clases de procesos y resolver cada una con una herramienta estándar, en lugar de
infraestructura propia:
- **lo que se prende solo**, cuando se guarda algo: responder un WhatsApp, mandar un correo, despachar un pedido a Jira, un
  turno de la IA;
- **los jobs por reloj**: las limpiezas diarias u horarias, el refresco de catálogos y el aviso del certificado de ARCA.

## Decisión

1. **Lo que se prende solo va con Wolverine** (MIT, versión 6.67; la 7 exige Npgsql 11).
   - **Modo Solo:** una instalación tiene una sola réplica.
   - **Colas locales durables:** el mensaje se guarda en la transacción y, después del commit, se procesa en el acto, sin
     consultar la base. Sin otro servidor: ni RabbitMQ ni el transporte de PostgreSQL.
2. **El outbox entra en `IUnitOfWork`.**
   - Application declara `IMessageOutbox`; Infrastructure lo implementa en `Messaging/MessageOutbox` con la API de
     Wolverine sobre nuestra transacción. EF no mapea los envelopes: el esquema `wolverine` es de Wolverine.
   - Lo publicado se junta en memoria y se guarda en la misma transacción justo antes del commit, con un contexto de
     Wolverine nuevo por unidad de trabajo. Así no lo alcanzan los savepoints de Identity, y dos unidades de trabajo de un
     mismo scope liberan las dos: un contexto de Wolverine libera una sola vez (`MultiFlushMode.OnlyOnce`).
   - `UnitOfWork` lo libera después del commit, fuera del bloque que deshace, y lo descarta si no confirma.
   - No se usan `IDbContextOutbox`, el middleware transaccional de Wolverine ni `SaveChangesAndFlushMessagesAsync`, que
     confirman por su cuenta o liberan una sola vez por scope. Un test de arquitectura lo hace cumplir.
3. **Los mensajes llevan sólo ids.** El contenido sigue en nuestras tablas, cifrado, con su plazo y su purga (ADR 0015).
   Ningún mensaje ni excepción lleva datos personales.
4. **Los handlers son adaptadores de entrada, como un controller:**
   - una clase pública por mensaje, en Infrastructure;
   - inyecta una interfaz de servicio y hace una sola llamada, sin lógica, repositorios ni `DbContext`;
   - registro explícito, sin descubrimiento por convención, con un test de inventario;
   - el código de Wolverine se genera en memoria al arrancar (`TypeLoadMode.Dynamic`). `Static` lo pide en el
     repositorio, fuera de `Modules/<M>`, nombrando a todos los módulos, y `Auto` lo escribe en la carpeta de la Api; se
     revisa cuando haya handlers de verdad (MW2);
   - siguen prohibidos `ICommand`, `IQuery` y el mediador en el recorrido HTTP.
5. **Errores:**
   - un reintento corto espera en memoria;
   - uno largo queda programado;
   - agotados los intentos, el mensaje va a la cola de errores. Por ahora no tiene pantalla (decisión del titular,
     2026-12-07): cada servicio deja su fila en un estado final que se ve en su pantalla, como «No se pudo enviar», y
     `/health` avisa si la cola tiene algo;
   - lo incierto no se repite a ciegas (ADR 0018);
   - la reserva de cada fila sigue: la entrega es al menos una vez, y al publicar la revisión nueva puede convivir con la
     vieja. Al arrancar, el modo Solo suelta todo lo guardado y lo retoma, también lo que la revisión vieja tiene en
     memoria: los handlers toleran repetirse. No se agrega nada más por esa convivencia: el titular la juzgó muy
     improbable;
   - la cola de errores guarda el texto de la excepción en claro y vence con el plazo de Wolverine (10 días). Un handler
     no deja escapar el mensaje de una excepción de terceros: lo asegura una guarda única (enmienda del 2026-12-12).
6. **La revisión periódica de Wolverine va cada 30 s.** Sirve para dos casos en que nadie puede avisar:
   - lo programado para más tarde, como un reintento a Jira en 15 minutos;
   - lo que quedó a medias si la app se cayó o se reinició: lo guardado y no liberado sale en el primer repaso después de
     arrancar, antes de los 5 s.

   El titular la aceptó como lo estándar: «si es lo profesional y correcto». Las métricas de durabilidad, que consultan la
   base y vienen prendidas, se apagan, y el log de cada mensaje baja a nada.
7. **Orden por chat y ritmo de Meta.** Por cada contacto va un aviso, «procesar el contacto», a una partición secuencial.
   El servicio saca de nuestra tabla el próximo mensaje en orden, con las respuestas primero. Si uno espera un reintento,
   frena sólo ese chat. Los 6 s entre mensajes a un contacto y la ráfaga del agente esperan en memoria, un tramo por paso.
   Lo eligió el titular el 2026-12-07, entre las opciones de la revisión de Antigravity (H7).
8. **Los jobs por reloj van con Hangfire,** con almacenamiento en PostgreSQL (Hangfire.PostgreSql, LGPL).
   - Wolverine también tiene jobs recurrentes, pero no trae un panel gratuito: su monitor, CritterWatch, es un producto
     aparte y pago. El titular eligió Hangfire por su panel, donde se ven los jobs, se corren a mano y se reintentan.
   - Entra con su primer job y su panel, en MW6. Sin jobs sólo sumaría consultas, y su almacenamiento global
     (`JobStorage.Current`) se pisa entre los hosts de los tests en paralelo.
   - Servidor mínimo: la agenda se revisa cada 1 minuto, y la cola también (`QueuePollInterval` viene en 15 s), con pocos
     trabajadores y un latido largo.
   - Al arrancar, el registro reconcilia los recurrentes por ID con lo que aporta cada módulo. Si PostgreSQL falla de
     forma transitoria, reintenta con esperas cancelables hasta completar el catálogo, y nunca antes de que venza un lock
     que dejó un proceso muerto (5 min). Mientras falte, `/health` queda en Degraded. Una falla permanente registra un error
     sanitizado (AB-318; enmienda del 2026-12-13, M2 de la revisión integral).
   - Un job sin nada que hacer no escribe en `Information`: su inicio y su fin van en `Debug` (enmienda del 2026-12-13, M1).
   - El panel queda detrás de un permiso. Nuestro ingreso usa tokens, así que el acceso al panel se resuelve en su corte.
   - Los jobs no reciben datos personales: Hangfire guarda sus argumentos y sus excepciones en claro.

## Consecuencias

- **La respuesta de WhatsApp deja de esperar vueltas de workers:** cada paso se procesa al confirmar el anterior.
- **Sin trabajo, la base recibe unas pocas consultas por minuto,** de Wolverine y de Hangfire, en lugar de unas 13 por
  segundo. Si con eso la Api pasa a la tarifa quieta de Azure se mide al terminar.
- **Dos esquemas nuevos en la base:** `wolverine` y el de Hangfire. Las dos librerías los crean al arrancar, fuera de las
  migraciones de EF. En los tests, el esquema de EF se crea antes de arrancar el host, porque `EnsureCreated` no crea nada
  si ya hay tablas.
- **Los 25 workers se migran por cortes,** cada uno con sus tests, y el worker viejo se borra cuando el nuevo pasa los
  mismos.
- **El multitenant hace lo mismo** después, con la empresa en cada mensaje y el reparto justo entre empresas.

## Alternativas descartadas

- **La pieza propia del ADR 0038** (aviso de PostgreSQL y alarma a la hora exacta): no preguntaba nunca, pero era
  infraestructura propia, y el titular eligió lo estándar.
- **MassTransit con RabbitMQ:** la versión 9 es paga, y RabbitMQ es otro servidor por instalación.
- **Hangfire para todo:** revisa sus colas cada tanto y no da orden por chat.
- **Los jobs recurrentes de Wolverine:** sin un panel gratuito.
- **Los relojes propios de hoy para los jobs:** sin reintentos comunes ni una pantalla de fallidos.
