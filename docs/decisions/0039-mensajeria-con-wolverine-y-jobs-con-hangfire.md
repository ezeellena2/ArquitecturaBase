# ADR 0039: mensajería con Wolverine y jobs con Hangfire

## Estado

**Aceptada**, 2026-12-07, por decisión del titular: «Pasamos a wolverine y hangfire». Reemplaza al
[ADR 0038](0038-los-workers-esperan-un-aviso.md), que despertaba a los workers con un aviso propio de PostgreSQL. Rige con
[AB-292](https://ezequielellena0003.atlassian.net/browse/AB-292), por los cortes de
[su plan](../plans/2026-11-27-produccion-por-cliente.md#mensajería-con-wolverine-y-jobs-con-hangfire-mw-2026-12-07).

Siguen vigentes:
- la transacción explícita por caso de uso ([ADR 0001](0001-transaccion-explicita-por-caso-de-uso.md));
- el contenido de lo que espera, cifrado y dentro de la transacción ([ADR 0015](0015-colas-transaccionales-cifradas.md));
- la robustez sólo para lo que sale del sistema ([ADR 0018](0018-robustez-proporcional-al-efecto.md)).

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
   - Application declara un puerto para encolar; Infrastructure lo implementa con `IDbContextOutbox<ApplicationDbContext>`.
   - `ApplicationDbContext` mapea los envelopes de Wolverine, así el guardado de la unidad de trabajo los incluye.
   - `UnitOfWork` vacía el outbox después de confirmar y lo descarta si no confirma.
   - No se usan el middleware transaccional de Wolverine ni `SaveChangesAndFlushMessagesAsync`, que confirman por su
     cuenta. Un test de arquitectura lo hace cumplir.
3. **Los mensajes llevan sólo ids.** El contenido sigue en nuestras tablas, cifrado, con su plazo y su purga (ADR 0015).
   Ningún mensaje ni excepción lleva datos personales.
4. **Los handlers son adaptadores de entrada, como un controller:**
   - una clase pública por mensaje, en Infrastructure;
   - inyecta una interfaz de servicio y hace una sola llamada, sin lógica, repositorios ni `DbContext`;
   - registro explícito, sin descubrimiento por convención, con un test de inventario;
   - código generado de antemano (`TypeLoadMode.Static`);
   - siguen prohibidos `ICommand`, `IQuery` y el mediador en el recorrido HTTP.
5. **Errores:**
   - un reintento corto espera en memoria;
   - uno largo queda programado;
   - agotados los intentos, el mensaje va a la cola de errores, que se ve y se reintenta desde una pantalla con permiso;
   - lo incierto no se repite a ciegas (ADR 0018);
   - la reserva de cada fila sigue: la entrega es al menos una vez, y al publicar la revisión nueva puede convivir con la
     vieja.
6. **La revisión periódica de Wolverine va cada 30 s.** Sirve para dos casos en que nadie puede avisar:
   - lo programado para más tarde, como un reintento a Jira en 15 minutos;
   - lo que quedó a medias si la app se cayó o se reinició.

   El titular la aceptó como lo estándar: «si es lo profesional y correcto». Las métricas y las trazas de los agentes de
   Wolverine se apagan, y el log de cada mensaje baja a nada.
7. **Orden por chat y ritmo de Meta.** Los mensajes de un mismo contacto van a una partición secuencial. Los 6 s entre
   mensajes a un contacto y la ráfaga del agente esperan en memoria, en esa partición, sin programar nada.
8. **Los jobs por reloj van con Hangfire,** con almacenamiento en PostgreSQL (Hangfire.PostgreSql, LGPL).
   - Wolverine también tiene jobs recurrentes, pero no trae un panel gratuito: su monitor, CritterWatch, es un producto
     aparte y pago. El titular eligió Hangfire por su panel, donde se ven los jobs, se corren a mano y se reintentan.
   - Servidor mínimo: la agenda se revisa cada 1 minuto, con pocos trabajadores y un latido largo.
   - El panel queda detrás de un permiso. Nuestro ingreso usa tokens, así que el acceso al panel se resuelve en su corte.
   - Los jobs no reciben datos personales: Hangfire guarda sus argumentos y sus excepciones en claro.

## Consecuencias

- **La respuesta de WhatsApp deja de esperar vueltas de workers:** cada paso se procesa al confirmar el anterior.
- **Sin trabajo, la base recibe unas pocas consultas por minuto,** de Wolverine y de Hangfire, en lugar de unas 13 por
  segundo. Si con eso la Api pasa a la tarifa quieta de Azure se mide al terminar.
- **Dos esquemas nuevos en la base:** los envelopes de Wolverine y las tablas de Hangfire. Las dos librerías los crean al
  arrancar. Los dos envelopes que mapea EF quedan con un dueño, que fija el primer corte con su test.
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
