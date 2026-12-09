# ADR 0036: Soporte como módulo opcional, con Jira fijado por el despliegue

## Estado

**Aceptada**, 2026-11-29, por el titular. Recoge lo que decidió ese día ([JT8 a JT15](#las-decisiones-del-titular)) y
en el diseño de la fase 1 (los tableros SO1 a SO3 y SO5,
[registrados en el front](../../../ArquitecturaBaseFront/docs/design/soporte.md)),
y rige desde esa fase. Sigue el modelo de módulos de los ADR [0007](0007-whatsapp-como-modulo-opcional.md),
[0010](0010-catalogo-de-permisos-extensible.md) y [0013](0013-composicion-de-modulos-en-tests.md), y el
[0018](0018-robustez-proporcional-al-efecto.md) para el efecto en Jira.

## Contexto

Hasta el multitenant, cada empresa tiene su instalación
([producción por cliente](../plans/2026-11-27-produccion-por-cliente.md), PR1). Quien provee la app quiere ver en su
Jira lo que le piden todas, separado por empresa (JT8), y que la persona lo pida desde una sección «Soporte», con «Nuevo
pedido» y «Mis pedidos». Crear un ticket es un efecto fuera del sistema y Jira no lo hace idempotente. Un proyecto
derivado puede no tener un soporte en Jira.

## Decisión

1. **Módulo opcional `Helpdesk`** (la sección «Soporte»), en `Modules/Helpdesk` de cada capa, como ARCA
   ([ADR 0023](0023-arca-como-modulo-opcional.md)). No se llama `Support` porque los tests ya usan ese nombre para sus
   ayudantes (`tests/*/Support`):
   - ni el núcleo ni los otros módulos lo nombran; sus migraciones van en la cadena única, sus reglas en
     `docs/features/soporte.md` y tiene su guía para quitarlo;
   - suma dos permisos con `IPermissionCatalogSource`: `helpdesk.request` («Pedir ayuda al soporte»: enviar pedidos y
     ver los propios) y `helpdesk.readall` («Ver los pedidos de la empresa»), que incluye al primero;
   - el cliente de Jira (la API REST v3 de Jira Cloud) vive en su Infrastructure, sin loggers ni reintentos automáticos
     de HTTP, como el de ARCA. No hay un puerto neutral de tickets ni un módulo `Integrations`: el motor de formularios
     no usa Soporte (JT11), y el 0023 los dejaba para un segundo proveedor de ese motor.
2. **La conexión la fija el despliegue (JT9).** `Helpdesk:Jira` lleva la dirección de la API, la clave del proyecto,
   los ids de los tipos «Error» (un problema) y «Tarea» (una mejora), y el correo y el token de la cuenta.
   `Helpdesk:CustomerLabel` lleva la etiqueta `cliente-<nombre corto>` (JT10). `provision-azure.sh` los carga en la
   Container App, con el token como secreto; no hay pantalla de configuración ni nada en la base.
   - La dirección prende el módulo, como el número a WhatsApp. Con ella, un validador de las opciones exige el resto y
     la forma de la etiqueta: si falta algo, la Api no arranca.
   - Apagado, una convención saca sus rutas, como las de WhatsApp, e `installedFeatures` no trae `helpdesk`.
3. **Una sola cuenta de Jira para todas las instalaciones (JT14),** propia del soporte y nunca la de una persona: una
   cuenta de servicio de Atlassian o, si el sitio no las tiene, un usuario común. Sólo puede ver, crear, comentar y
   adjuntar en el proyecto `SOP` (JT13). El token no sale del servidor: ni en logs, ni en respuestas, ni en el ticket.
4. **El pedido (`HelpdeskRequest`)** se guarda en la base de la instalación con `ExecuteInTransactionAsync`: el tipo
   (problema o mejora), el título, la descripción y quién lo pidió.
   - Las capturas suben antes de la transacción y quedan como `StoredFile` confirmados en el mismo límite, como las
     fotos de un formulario. Se conservan con el pedido. Sin almacenamiento privado, el tope de capturas es cero.
   - El cliente manda sólo la pantalla anterior a Soporte (su nombre y su dirección, sin la consulta) y el `traceId`
     del último error, validados por su forma. El nombre y el correo salen de la cuenta. La versión es el commit que
     Source Link le suma a la versión informativa de la Api, y la lee el módulo. Nunca teléfonos, códigos ni tokens.
   - Un `GET` le da al diálogo los topes de las capturas, los largos del título y la descripción, y la versión.
   - El tope de pedidos por persona es una política de rate limit por actor, con su valor en `appsettings` porque es
     un límite de abuso, y responde 429.
   - El alta no lleva un id del cliente: ante un 5xx, la pantalla dice que no se sabe si se guardó y vuelve a leer la
     lista.
5. **El ticket se crea fuera de la transacción y sin duplicarse** (ADR 0018). La fila del pedido es su cola, no
   `QueuedDeliveries`, que vence al día y no reintenta lo reservado:
   - el alta guarda en su único límite, despierta al worker del módulo con un aviso en memoria, como
     `IWhatsAppInboundSignal`, y espera unos segundos leyendo la fila para devolver el número si ya llegó. La revisión
     periódica del worker encuentra lo que el aviso no despertó;
   - el worker separa la reserva (dueño y vencimiento en la fila), el efecto y la confirmación en scopes nuevos, sin
     transacción durante el HTTP, como los de ARCA y Formularios;
   - el ticket lleva las etiquetas `cliente-<nombre corto>` y `pedido-<id>`, y arriba de la descripción quién lo pidió
     (nombre y correo), la pantalla, la versión y el último error. Su clave se guarda apenas existe; las capturas suben
     después como adjuntos, y un reintento lee las del ticket antes de volver a subirlas;
   - si el alta del ticket quedó incierta, el intento siguiente busca `pedido-<id>` antes de crear otro, y la busca
     después de una espera, porque la búsqueda de Jira tarda en ver lo recién creado;
   - el pedido queda «Recibido» cuando el ticket y sus capturas están en Jira. Lo que falla se reintenta con una espera
     creciente. Después de unos intentos el pedido se ve «No se pudo enviar» y `/health` queda en Degraded, nunca en
     Unhealthy, porque la Readiness lo mira. Se sigue intentando, así que se reenvía solo cuando se arregla la conexión;
   - las esperas, los intentos y los topes son técnicos y van en el código.
6. **«Mis pedidos»** lee sólo la base de la instalación: los de quien entra y, con `helpdesk.readall`, «De todos», con
   quién lo pidió. Muestra el número del ticket, el tipo, el título, la fecha de envío y el estado del envío
   («Enviando», «Recibido» o «No se pudo enviar»). El estado del ticket en Jira y sus comentarios llegan con la fase 2.
7. **El pedido desde el asistente** (SO4, JT12) es una acción declarada del
   [ADR 0034](0034-acciones-del-asistente.md) y entra cuando esté la primera etapa de su motor.

## Consecuencias

- **El titular** crea el proyecto `SOP`, la cuenta con permisos sólo ahí y su token. Un usuario común ocupa una
  licencia del plan. El alta de un cliente suma sus valores para `provision-azure.sh`, con la misma cuenta y su propia
  etiqueta.
- **El riesgo aceptado (JT14):** una instalación comprometida puede leer, crear y comentar los pedidos de todas las
  empresas en `SOP`, y nada fuera de ese proyecto. Cambiar el token es cambiar el secreto en todas las instalaciones.
- **Lo que llega a Jira:** el nombre y el correo de quien pidió, la pantalla, la versión y el último error. El diálogo
  lo dice antes de enviar.
- **Pruebas:** un Jira simulado en los tests, con dos hosts sobre el mismo pedido, la respuesta perdida y la búsqueda
  que todavía no ve el ticket (ADR 0018). Contra el Jira real lo prueba el titular en dev.
- **Multitenant:** la cuenta sigue siendo una y la etiqueta pasa a ser por organización (JT8).
- **Fase 2:** la ida y vuelta y qué comentario le llega a la persona (la parte de Software de JT3) se decidieron con su
  tablero el 2026-12-02: a pedido, sin webhook ni consulta periódica (ver la
  [enmienda](#enmienda-2026-12-02-la-fase-2-ver-la-respuesta)).
- **Fase 4:** quién abre un pedido ajeno y quién lo responde cambiaron con los pedidos parecidos (ver la
  [enmienda](#enmienda-2026-12-02-la-fase-4-pedidos-parecidos)).

## Alternativas descartadas

- **En el núcleo:** nombraría a un proveedor, y un proyecto derivado no siempre lo quiere.
- **La conexión en «Configuración → Jira»** (JT4): la reemplazó JT9; el cliente no la ve ni la cambia.
- **El token cifrado en la base con un anillo propio,** como ARCA o la IA: sirve cuando una persona lo carga en la app.
  Acá lo pone el despliegue, como la contraseña del correo.
- **Una cuenta por instalación con un nivel de seguridad:** cada una vería sólo lo que creó, pero el titular eligió una
  sola cuenta (JT14).
- **El token del titular,** como el bot: le daría a cada instalación todo el sitio de Jira, no sólo `SOP`.
- **Jira Service Management** (JT13): crear pedidos por la API como cliente no está documentado y no deja poner
  etiquetas.
- **La acción de regla y el estándar «Ticket de Jira»** de G.3: los reemplazó la sección (JT11).
- **Llamar a Jira dentro del alta:** sumaría límites al método que guarda ([ADR 0001](0001-transaccion-explicita-por-caso-de-uso.md))
  y ataría la respuesta de la pantalla a la de Jira.
- **El worker sin aviso ni espera:** el aviso de la pantalla casi nunca traería el número (SO3).
- **Un id del pedido que manda el cliente para reintentar sin duplicar:** un pedido repetido es un ticket de más que
  el soporte cierra, y la pantalla vuelve a leer la lista antes de que se reintente.

## Enmienda (2026-12-02): la fase 2, ver la respuesta

El [ADR 0045](0045-sincronizacion-jira-en-segundo-plano-y-video-en-streaming.md) enmienda el refresco y la reproducción de video desde EC-8.

Decidida por el titular al diseñar la fase 2 con sus tableros: [JT16 y JT17](#las-decisiones-del-titular), y SO6-A, SO7-A
y SO8 en el
[diseño del front](../../../ArquitecturaBaseFront/docs/design/soporte.md). Completa el punto 6 y la consecuencia de la
fase 2.

1. **La ida y vuelta es a pedido.** La app consulta el Jira del proveedor al entrar a «Soporte» o a un pedido, y con
   «Actualizar»: busca los tickets de su etiqueta que cambiaron desde la consulta anterior y lee los comentarios sólo de
   esos. Como mucho hace una consulta por minuto en cada instalación, también con varios hosts. La pantalla muestra lo
   guardado y se completa con la respuesta de Jira. Si Jira falla, lo guardado no cambia y la pantalla lo avisa. «Mis
   pedidos» y el detalle leen sólo la base.
2. **Lo que se guarda:**
   - el estado, por su categoría en Jira: «Recibido», «En curso» o «Resuelto»;
   - los comentarios que empiezan con `#cliente` (la parte de Software de JT3, por JT13), sin la marca y al día si se
     editan o se borran. Nunca un comentario sin la marca;
   - cuándo llegó lo último nuevo.
3. **La respuesta de la persona** es un efecto fuera del sistema y sigue el punto 5:
   - se guarda en la base y la manda el worker del envío, sin transacción durante el HTTP;
   - el comentario lleva el id de la respuesta y, después de un alta incierta, se lo busca antes de reintentar;
   - la escribe sólo quien pidió, y cuando el ticket existe.
4. **Sin avisos que lleguen solos (JT17).** Lo nuevo se marca en la lista para quien pidió, hasta que abre el pedido.
5. **La cuenta del soporte no cambia.** Ya tiene permiso para leer el estado y los comentarios, y para comentar.

### Consecuencias de la enmienda

- No hay nada que configurar en Jira por instalación ni tráfico en segundo plano. Si nadie entra a «Soporte», la
  instalación no le pide nada a Jira, salvo enviar lo pendiente.
- Quien pidió se entera de una respuesta cuando entra a «Soporte», no por un aviso. Sumar avisos pide algo que revise
  solo.
- La búsqueda de Jira tarda en ver lo recién cambiado. Por eso la consulta mira desde la anterior con un margen y
  descarta lo repetido por el id de cada comentario.
- El riesgo de JT14 no cambia: la cuenta ya podía leer los comentarios internos, y la app no los guarda.

### Alternativas descartadas en la enmienda

- **Un webhook por instalación:**
  - cada instalación vive en su servidor, así que haría falta uno por empresa, registrado por un administrador de Jira
    con su secreto;
  - el sitio admite 100 webhooks activos;
  - Jira no asegura la entrega, así que igual haría falta una consulta de respaldo.
- **Una consulta periódica, cada minuto:** es tráfico de más para los pocos pedidos que hay.
- **Los avisos** (el número en el menú, el aviso con la app abierta y WhatsApp): necesitan una de las dos anteriores y
  quedan para cuando hagan falta.

## Enmienda (2026-12-02): la fase 3, video y borrar pedidos

Decidida por el titular al diseñar la fase 3 con sus tableros: [JT30 a JT38](#las-decisiones-del-titular), y SO30-B,
SO31-A y SO32 a SO35 en el [diseño del front](../../../ArquitecturaBaseFront/docs/design/soporte.md). Completa el punto 4
con el video y le suma al módulo el borrado de pedidos.

1. **El video sube directo al Storage de la instalación, no por la Api** (JT34). Es la excepción a la regla de
   `Infrastructure/Files`, que no le da al navegador permisos del Storage:
   - la Api da un permiso de delegación de usuario que sólo deja crear una clave, que arma el servidor con el id de
     quien pide, y vence en una hora. No deja leer, listar ni sobrescribir;
   - el alta controla que el objeto exista, que la clave sea de quien pide, el tamaño contra el tope y que sea un video
     por sus bytes (MP4, MOV o WebM). Lo guarda como `StoredFile` en el mismo límite que el pedido, como las capturas;
   - lo que se sube y no llega a un pedido lo borra la limpieza de archivos privados, al día.
2. **El video llega a Jira como un adjunto más** (JT30), de hasta 100 MB, por el envío del punto 5. Va después de las
   capturas, con nombre fijo, sin cargarse entero en memoria, y con su propia espera, que la reserva cubre.
3. **«Configuración › Soporte»**, la página de la enmienda de la fase 6, suma los topes del video (JT31) y el plazo de
   borrado (JT37), con sus límites, su revisión y 409.
4. **Borrar un pedido** (JT35 y JT36). Se puede sólo si está cerrado: el ticket está en la categoría «Listo» o fue
   eliminado en Jira. Lo borra quien lo pidió o quien tiene `helpdesk.delete` («Borrar pedidos de la empresa», que
   incluye `helpdesk.readall`). Se borran la fila, sus respuestas, sus comentarios y sus archivos; el ticket sigue en
   Jira.
   - «Eliminado en Jira» es un estado nuevo. Al abrir el pedido, la consulta pregunta por su ticket y, si no existe o
     la cuenta ya no lo ve, lo marca.
   - Una pasada diaria del módulo borra los cerrados cuando vence el plazo, contado desde que Jira cambió la categoría
     del estado. No llama a Jira y no borra uno que espera «¿Se arregló?».
5. **«Nuevo pedido» es una pantalla propia** (JT38). «Reportar el problema» lleva a ella; ya no la abre encima de la
   pantalla, como decía el punto 5 de la enmienda de la fase 6.

### Consecuencias de la enmienda

- `provision-azure.sh` suma dos cosas al Storage: el rol de la Api que firma la delegación, en la cuenta y no sólo en
  el contenedor, y CORS para el origen de la app, sólo con `PUT`. La CSP de la Api suma el Storage a `connect-src`.
- Un permiso filtrado deja crear un objeto en esa clave durante una hora, nada más. La Api no lo acepta si no es de
  quien pide ni si pasa el tope.
- Borrar es para siempre en la app: no hay papelera. El ticket queda en Jira con sus adjuntos.
- La cuenta del soporte no cambia: ya puede ver y adjuntar.

### Alternativas descartadas en la enmienda

- **El video por la Api, como las capturas:** 100 MB pasarían por el mismo proceso que atiende las pantallas, con los
  topes de la petición y del ingreso de Azure.
- **Un enlace al video en lugar del adjunto:** pediría un usuario del soporte en cada instalación, o un enlace firmado
  que vence a los 7 días.
- **Borrar sólo a mano:** el titular pidió el plazo.
- **Borrar el ticket en Jira:** es el registro del soporte, y la cuenta no tiene ese permiso.

## Enmienda (2026-12-02): la fase 4, pedidos parecidos

Decidida por el titular al diseñar la fase 4 con sus tableros: [JT40 a JT42](#las-decisiones-del-titular), y SO40-A,
SO41, SO42 y SO43 en el [diseño del front](../../../ArquitecturaBaseFront/docs/design/soporte.md). Cambia quién abre un pedido
ajeno y quién lo responde, del punto 6 y de la enmienda de la fase 2.

1. **Los parecidos salen de la base de la instalación, nunca de Jira.** Son los pedidos abiertos (con ticket y sin
   resolver) de la empresa, buscados con la búsqueda de texto de Postgres sobre un texto normalizado del pedido, sin
   extensiones. La base tiene todos los de la empresa y ninguno de otra.
2. **Un pedido abierto de la empresa lo abre cualquiera que pueda pedir ayuda** (JT40): entero, con quién lo pidió.
   `helpdesk.readall` sigue siendo «De todos» y el resto de los pedidos ajenos, que sin él responden 404.
3. **Quien toca «A mí también me pasa» sigue el pedido** (JT41): lo tiene en «Mis pedidos», con su propio lo nuevo, y lo
   responde con su nombre. Se suma una vez; no se suma quien lo pidió, ni a un pedido sin ticket o resuelto.
4. **La adhesión es un comentario en el ticket que ya existe** (JT42), con quién se suma, la pantalla, la versión, el
   último error y lo que escriba, sin capturas. Es un efecto fuera del sistema y viaja por la cola de la respuesta del
   punto 3 de la enmienda de la fase 2: se guarda como una respuesta de otro tipo, con su autor, y el worker la manda sin
   duplicar, con su marca.
5. **La cuenta del soporte no cambia:** comentar ya lo podía.

### Consecuencias de la enmienda

- Una persona lee los pedidos abiertos de sus compañeros, con su nombre, su descripción y sus capturas. El titular lo
  aceptó porque son de la misma empresa.
- El soporte ve en el ticket quiénes más tienen el problema, y no recibe un ticket por cada uno.
- Lo nuevo deja de ser sólo de quien pidió: cada seguidor tiene el suyo.

### Alternativas descartadas en la enmienda

- **Buscar en Jira:** la cuenta ve los pedidos de todas las empresas (JT14), así que un error mostraría los de otra, y
  cada búsqueda sería una llamada a Jira mientras se escribe.
- **Ver sólo el encabezado, sin abrir el pedido:** el titular quiso poder verlo entero antes de sumarse.
- **Sumarse sin seguir el pedido:** la persona no se enteraría de que se resolvió y volvería a abrir el suyo.
- **Elegir el pedido en el mismo diálogo (SO40-B):** se podía sumar sin ver el pedido.
- **Los votos o los observadores de Jira:** la cuenta es una sola, así que contarían uno por empresa.
- **Las capturas en la adhesión:** sumarían subir archivos al envío del comentario, que la respuesta no tiene.

## Enmienda (2026-12-02): la fase 5, la clasificación con IA

Decidida por el titular al diseñar la fase 5 con su tablero: [JT50 a JT53](#las-decisiones-del-titular), y SO50-A en el
[diseño del front](../../../ArquitecturaBaseFront/docs/design/soporte.md). Suma una dependencia de Soporte con el motor
de IA del [ADR 0020](0020-motor-unico-de-ia-con-capacidades.md), siempre por los puertos neutrales del núcleo.

1. **Clasifica la IA de la instalación** (JT50): al enviar, elige el componente y la prioridad del ticket. Soporte la
   pide con `IAssistantOperations`, en su canal `helpdesk-classification` y con quien pidió como Actor, y aporta la
   capacidad de propuesta `helpdesk.classify@1` con `IAssistantCapabilitySource`. Ni la IA ni el núcleo nombran a
   Soporte. Sin el módulo de IA, o con la IA no disponible, no hay clasificación.
2. **Las opciones son del Jira del proveedor** (JT51): los componentes de `SOP` y las prioridades de su esquema, con su
   descripción, leídos al clasificar con la misma cuenta y guardados con el pedido. Nada se configura en la app ni en el
   despliegue. Lo elegido va en los campos «Componentes» y «Prioridad» del alta, y una línea del encabezado dice qué
   eligió la IA y por qué, o por qué no clasificó.
3. **La IA lee** el tipo, el título, la descripción y la pantalla, como datos. Nunca el nombre, el correo, la versión ni
   el último error. La propuesta sólo vale con las opciones guardadas, y la capacidad no escribe nada.
4. **El ticket espera a la IA un minuto como mucho** (JT52). El worker pide la clasificación antes del alta y vuelve a
   mirarla cada pocos segundos, sin frenar a los demás pedidos; pasado el minuto, cancela la operación y crea el ticket
   sin ella. El alta sigue siendo el único efecto fuera del sistema (punto 5). Si Jira rechaza el componente o la
   prioridad, se repite sin ellos: el rechazo es cierto y no duplica.
5. **La persona lo ve en el diálogo** (JT53): «Lo ordena: La IA de la app» en «Lo que se envía», cuando
   `GET api/helpdesk/limits` dice `classifies`. Nunca ve la clasificación.

### Consecuencias de la enmienda

- La cuenta del soporte no cambia: ya puede leer los componentes y las prioridades, y crear con ellos.
- La persona casi nunca ve el número en el diálogo: la IA tarda más que la espera de 5 s del alta, y el número llega a
  la lista solo (SO3).
- Cada pedido clasificado cuenta en el consumo y en los cupos de IA de la instalación, unos US$ 0,01 con el modelo de
  hoy. Pasado el cupo de la persona, sale sin clasificar.
- La capacidad decide sobre lenguaje, así que tiene casos de ejemplo en el arnés de calificación (ADR 0020, punto 6).
- La guarda de los topes del front es estricta: el front que acepta `classifies` se sube antes que el back que lo manda.

### Alternativas descartadas en la enmienda

- **Una regla automática de Jira:** el plan Standard no asegura la IA en las reglas, sin IA sólo clasifica por palabras
  y las 1.700 ejecuciones por mes se comparten con el bot.
- **Las áreas y las gravedades en la Configuración de cada empresa:** su administrador armaría una lista para algo que
  no ve, y cada empresa tendría la suya. **En el despliegue:** cambiarlas sería volver a correr el script en cada
  instalación.
- **Las etiquetas `area-…` y `gravedad-…`:** los campos de Jira ya existen, ordenan el tablero y filtran sin etiquetas
  de más.
- **Crear el ticket enseguida y clasificarlo después:** la cuenta necesitaría editar todos los tickets de `SOP`, y la IA
  podría pisar la prioridad que ya puso el soporte.
- **Despertar al worker con el aviso de cierre del motor:** `IAssistantOperationCompletionSignal` es uno solo y lo
  reemplaza WhatsApp; volverlo una colección tocaría el núcleo y WhatsApp para ganar unos segundos.

## Enmienda (2026-12-02): la fase 6, reportar el problema y el cierre

Decidida por el titular al diseñar la fase 6 con sus tableros: [JT60 a JT65](#las-decisiones-del-titular), y SO60-A,
SO61-A, SO62-A, SO63 y SO64 en el [diseño del front](../../../ArquitecturaBaseFront/docs/design/soporte.md). Cambia lo que
puede la cuenta del punto 3 y le suma al módulo una entrada: las fallas que la app anota.

1. **La cuenta del soporte puede mover tickets en `SOP`** (JT61): suma «Transicionar incidencias» a ver, crear, comentar
   y adjuntar. Sólo lo usa para volver a «Por hacer» un ticket «Listo»: el cliente de Jira pide las transiciones del
   ticket y usa la que lleva a un estado de la categoría «Por hacer».
2. **Confirmar o reabrir es una respuesta de otro tipo** (JT62), que viaja por la cola de la respuesta (punto 3 de la
   enmienda de la fase 2). «Se arregló» comenta; «Sigue pasando» mueve el ticket y después comenta.
   - Antes de mover, el worker lee el estado: si ya no está «Listo», no lo toca, así un reintento no lo reabre dos veces.
   - La pregunta la decide el servidor: el pedido es un problema, es de quien pregunta, está «Resuelto», no tiene una
     confirmación desde que se resolvió y no venció el plazo. El plazo cuenta desde que Jira cambió la categoría del
     estado, no desde la consulta que lo vio.
3. **El plazo es una regla ajustable del módulo,** en su propia página de Configuración (`api/helpdesk/settings`, con
   `settings.manage`), como la de Formularios: se guarda con su límite, su revisión y 409.
4. **Las fallas que la app anota crean pedidos «Sistema»** (JT64):
   - el módulo registra un proveedor de logs (`ILoggerProvider`) que toma Error y Critical y los deja en una cola en
     memoria acotada. Nunca bloquea ni lanza, descarta si se llena y no mira las categorías del módulo, así una falla
     al guardar no se realimenta. El núcleo no lo nombra: lo compone la registración del módulo;
   - un worker del módulo agrupa por falla (la categoría, el EventId y el tipo de la excepción; en la Api, la ruta que
     `GlobalExceptionHandler` suma al log) y guarda un pedido por falla, sin persona, con origen «Sistema» y una huella
     única;
   - el envío y la ida y vuelta son los de cualquier pedido, con la etiqueta `origen-sistema`. Si la falla vuelve con
     el pedido «Resuelto», se reabre como en el punto 2;
   - el tope de pedidos «Sistema» nuevos por día es técnico y va en el código;
   - el ticket lleva dónde pasó, la falla, el código y la versión. Nunca el texto de la excepción ni su pila, que
     pueden traer datos de personas: con el código se la busca en los logs de la instalación.
5. **«Reportar el problema»** (JT60) no cambia el alta: el pedido ya lleva la pantalla y el último error (punto 4).
   Desde el aviso van la pantalla actual y el código de ese aviso.

### Consecuencias de la enmienda

- Antes de la prueba, el titular le da a la cuenta del soporte «Transicionar incidencias» en `SOP`. El riesgo de JT14
  crece: una instalación comprometida también puede mover los tickets de otras empresas, pero no borrarlos ni editarlos.
- El soporte se entera de las fallas sin que nadie las reporte, una vez por falla. La alerta `api-5xx` de Azure sigue
  para cuando la app entera no responde, que es justo cuando no puede crear el pedido.
- Una falla en cascada crea pedidos hasta el tope del día; lo demás queda en los logs.
- Vencido el plazo, la pregunta no vuelve: lo que siga pasando entra como un pedido nuevo.

### Alternativas descartadas en la enmienda

- **Reabrir con sólo un comentario:** el ticket seguiría «Listo», fuera de la vista del tablero, y la persona lo vería
  «Resuelto».
- **Un ticket nuevo enlazado al anterior:** parte la historia en dos.
- **Una extensión de Chrome o skills de Claude:** habría que instalarlas en cada computadora, no andan en el celular y
  saben menos que la app. Las skills, además, son para quien usa Claude, no para las personas de cada empresa.
- **Sólo las fallas de los procesos en segundo plano:** las de la Api quedarían en el correo de Azure, sin decir cuál.
- **Un recorrido guiado o una guía:** una pieza nueva y un contenido que mantener, contra la regla de no explicar la
  pantalla.
- **Mandar el texto de la excepción o su pila:** pueden traer datos de personas, y el código alcanza para buscarla.

## Enmienda (2026-12-02): la fase 7, pedidos por WhatsApp

Decidida por el titular al diseñar la fase 7 con sus tableros: [JT70 a JT74](#las-decisiones-del-titular), y SO70,
SO71-A y SO72-A en el [diseño del front](../../../ArquitecturaBaseFront/docs/design/soporte.md). Completa el punto 7.

1. **Un pedido también nace en el chat de WhatsApp.** El asistente automático lo propone con lo que la persona contó en
   un texto, un audio o una foto, y «Crear pedido» lo crea en el mismo chat (JT70). No espera el motor del
   [ADR 0034](0034-acciones-del-asistente.md), que suma por eso su excepción a la regla 6.
2. **Un puerto del núcleo, `ISupportRequestChannel`,** con su versión apagada, deja que un canal cree un pedido sin
   nombrar a Soporte. La persona va explícita, no sale de la sesión, y el pedido lleva su origen. Soporte aporta además
   la capacidad de propuesta `helpdesk.propose-request@1`.
3. **El pedido es el mismo** que el de la app (punto 4): se guarda, se envía sin duplicarse y se ve en «Mis pedidos». En
   lugar de la pantalla lleva el origen WhatsApp, y sus capturas son las fotos del chat, que Soporte copia a su
   almacenamiento. El tope por persona cuenta los dos orígenes, en la base.
4. **Una propuesta crea un solo pedido,** y la respuesta trae su número si el ticket llega en la espera del alta.

### Consecuencias de la enmienda

- A Jira le llega lo mismo, más el origen. Nada de lo que escribe la IA sale sin que la persona toque «Crear pedido», y
  lo crea quien tiene el permiso, desde su número vinculado.
- WhatsApp y Soporte siguen sin nombrarse: los une el puerto del núcleo, como a Formularios con WhatsApp.
- Sin WhatsApp, sin IA o sin Soporte no hay pedidos por WhatsApp, y nada más cambia.

### Alternativas descartadas en la enmienda

- **«Revisar en la app»** (JT12): pedía entrar a la app desde el teléfono y esperar el motor del ADR 0034.
- **Un formulario de WhatsApp propio de Soporte:** hoy los formularios de WhatsApp son de Formularios, y uno de Soporte
  pedía su publicación en Meta, su sesión y su recepción.
- **Esperar el motor del ADR 0034:** su etapa 1 no está programada, y su regla 6 pide lugar para dos herramientas que el
  asistente automático no tiene.

## Las decisiones del titular

Las tomó al diseñar cada fase con sus tableros: JT8 a JT15 el 2026-11-29 y las demás el 2026-12-02. Estaban en la
sección G.0 del estudio de integraciones, que se retiró el 2026-12-06 ([procedencia](../history/README.md#soporte-2026-12-06)).
JT1 a JT7 son del plan de tickets desde formularios ([G.2](../plans/integraciones/estudio-2026-10-22.md#g2-decisiones)).

| Id | Decisión del titular | Reemplaza |
| --- | --- | --- |
| JT8 | Un solo Jira, el de quien provee la app, para todas las empresas: cada instalación crea ahí sus tickets. Con el multitenant rige igual, por organización | — |
| JT9 | La conexión la fija el despliegue: el sitio, el proyecto, los tipos y la credencial son secretos de la instalación. El cliente no la ve ni la cambia: no hay «Configuración → Jira» | JT4 |
| JT10 | Cada ticket lleva la etiqueta `cliente-<nombre corto>`, que pone la instalación. Las épicas las asigna el soporte al ordenar el tablero: no hay una por empresa | — |
| JT11 | Lo que se pide no lo arma el cliente desde la biblioteca: viene en la instalación, atado al proyecto de soporte. Un problema va como «Error» y una mejora como «Tarea» | JT5 |
| JT12 | La persona se lo puede contar al asistente: el asistente prepara el pedido, la persona lo revisa y lo envía, y recibe el número del ticket | Suma un disparador a JT1. Por WhatsApp lo reemplazó JT70 |
| JT13 | Los pedidos caen en `SOP`, un proyecto de Jira Software gestionado por la empresa, creado el 2026-11-29; AB queda para el desarrollo y el bot. A la persona le llega lo que JT3 dice de Software: el comentario que empieza con `#cliente` | Elige entre las dos de JT3 |
| JT14 | Una sola cuenta de Jira para todas las instalaciones, y cada una filtra lo suyo por su etiqueta. Se acepta que una instalación comprometida pueda leer los pedidos de las otras | La cuenta por instalación que proponía el diseño |
| JT15 | Los tipos se llaman «Problema» y «Mejora», porque «Pedido» se confundía con la sección | El nombre de JT11 |
| JT16 | La ida y vuelta es a pedido: la app consulta Jira al entrar a «Soporte» o a un pedido, y con «Actualizar». Sin webhook ni consulta periódica: un webhook sería uno por instalación, y consultar cada minuto es tráfico de más para los pocos pedidos que hay | La vía de la ida y vuelta, que quedaba para la fase 2 |
| JT17 | Sin avisos que lleguen solos, por ahora: ni el número en el menú, ni el aviso con la app abierta, ni WhatsApp. Lo nuevo se marca en la lista hasta que quien pidió abre el pedido | Los avisos de la fase 2 y lo que JT2 dice de WhatsApp |
| JT30 | El video llega a Jira como adjunto, como las capturas, de hasta 100 MB | El enlace al video, que pediría un usuario del soporte en cada instalación o un enlace firmado que vence a los 7 días |
| JT31 | Los topes del video van en «Configuración › Soporte»: el tamaño (100 MB por omisión, no más) y la duración de una grabación (5 minutos por omisión, de 1 a 10). La grabación se corta en lo primero que llegue; un video adjuntado se controla sólo por el tamaño | — |
| JT32 | El video se guarda con el pedido, como las capturas | — |
| JT33 | «Grabar la pantalla» aparece sólo donde el navegador puede grabar: se pregunta por la capacidad, no por el equipo. «Adjuntar video» aparece siempre que haya video, y en el celular abre la galería o la cámara | — |
| JT34 | El envío va en tres pasos: el navegador sube el video al Storage con un permiso que sólo crea esa clave y vence en una hora; el alta controla que esté, que sea de quien pide, el tope y que sea un video por sus bytes; el worker lo sube a Jira como un adjunto más, sin duplicar | — |
| JT35 | Se puede borrar de la app un pedido con el ticket en cualquier estado de la categoría «Listo» de Jira, o eliminado en Jira; los abiertos y los «No se pudo enviar», no. El ticket sigue en Jira | — |
| JT36 | Quien pidió borra los suyos; los ajenos, quien tenga el permiso «Borrar pedidos de la empresa» | — |
| JT37 | Los pedidos cerrados se borran solos después del plazo de «Configuración › Soporte» (90 días por omisión, de 1 a 3.650), contados desde que el ticket se cerró en Jira | — |
| JT38 | «Nuevo pedido» es una pantalla propia, con zonas (SO30-B). «Reportar el problema» lleva a ella con «Problema», la pantalla y el código, y al cancelar o enviar vuelve a la pantalla de antes | El diálogo de SO2, y lo que JT60 decía de abrirlo encima de la misma pantalla |
| JT40 | Un pedido parecido se ve con su encabezado y un enlace que lo abre entero, si es de la misma empresa: cualquiera que pueda pedir ayuda abre el pedido abierto de un compañero | Lo de la fase 2 sobre un pedido ajeno (sólo con `helpdesk.readall`), para los abiertos |
| JT41 | Quien toca «A mí también me pasa» sigue el pedido como si fuera suyo: lo ve en «Mis pedidos» con lo nuevo, lo abre entero y responde con su nombre | Lo de la fase 2 sobre la respuesta, que escribía sólo quien pidió |
| JT42 | El comentario que llega a Jira lleva quién se suma (nombre y correo), la pantalla, la versión, el último error y lo que escriba, sin capturas | — |
| JT50 | Clasifica la IA de la instalación, no una regla automática de Jira | Clasificar con la automatización de Jira |
| JT51 | Las áreas son los componentes de `SOP` y las gravedades, sus prioridades, cada una con la descripción que lee la IA: una sola lista para todas las empresas, que el soporte cambia en Jira sin desplegar. Lo elegido va en «Componentes» y «Prioridad» | Las etiquetas `area-…` y `gravedad-…` |
| JT52 | El ticket espera a la IA un minuto como mucho: sin IA prendida no espera, y si la IA no contesta, sale sin clasificar. La cuenta del soporte no cambia | — |
| JT53 | «Nuevo pedido» dice «Lo ordena: La IA de la app» en «Lo que se envía» cuando la instalación clasifica (SO50-A) | — |
| JT60 | «Reportar el problema» va sólo en el aviso de abajo que trae código (una lectura con 5xx o un guardado incierto), como un botón del aviso, con «Problema», esa pantalla y ese código. No va sin código, en el error de una regla, junto a «Reintentar» ni en la página «No se pudo cargar» | — |
| JT61 | «Sigue pasando» mueve el ticket a «Por hacer» y le suma el comentario de la persona: la cuenta del soporte suma «Transicionar incidencias» en `SOP` | Lo que la cuenta podía en `SOP`: ver, crear, comentar y adjuntar |
| JT62 | «¿Se arregló?» se le pregunta en el pedido a quien lo pidió, sólo en un problema, mientras esté «Resuelto» y no haya contestado. Si no contesta en los días que fija Configuración, se toma como arreglado | — |
| JT63 | Todo va dentro de la app: ni una extensión del navegador ni skills de Claude, que son para el proveedor y no para las personas de cada empresa | — |
| JT64 | Toda falla que la app anota como error, de la Api o de un proceso que corre solo, crea un pedido «Sistema»: uno por falla distinta, que se reabre si vuelve después de resuelta, con un tope de pedidos nuevos por día. La alerta de 5xx de Azure sigue, porque cubre la app caída | Las fallas sin nadie mirando, que quedaban para después |
| JT65 | Para aprender a usar Soporte no hay nada aparte: el botón del aviso, el vacío de «Mis pedidos» con «Nuevo pedido» y el asistente. Ni un recorrido guiado ni una guía | — |
| JT70 | Por WhatsApp el pedido se confirma en el chat: el asistente lo propone con «Crear pedido» y «Cambiar algo», como cuando arma un formulario (IA3-A), y «Crear pedido» lo crea | Lo que JT12 dice de WhatsApp («Revisar en la app»); decide, sólo para estos pedidos, la excepción que dejaba la regla 6 del ADR 0034 |
| JT71 | Con Soporte instalado, el agente del asistente trae el caso «Un problema o una mejora de la app» → «Pedir al soporte», que se apaga y no se quita, y «Pedir al soporte» es una acción más de «Qué hacer». Sin agente guardado, el asistente lo hace igual | — |
| JT72 | Como el alta de un ABM: si la IA entiende todos los datos (el tipo, el título y qué pasó o qué necesita), propone el pedido; si le falta uno, pregunta sólo ese | — |
| JT73 | La IA mira la foto y la adjunta como captura. Una foto sola también alcanza | — |
| JT74 | Al crearlo, el asistente contesta con el número del ticket si llega en la espera, como el alta de la app, o sin él. Después no manda nada más (JT17) | — |

### Lo averiguado al decidir

- **Los webhooks de Jira Cloud.** Un sitio admite 100 de administración activos
  ([contado por un ingeniero de Atlassian](https://community.developer.atlassian.com/t/what-happens-if-i-already-have-more-than-100-webhooks/69115)).
  Los registra sólo quien tiene «Administrar Jira» o, por la API, una app OAuth 2.0 o Connect (5 por app y usuario, que
  vencen a los 30 días), no un token como el de la cuenta del soporte. Corren sin un usuario, así que mandan también las
  notas internas, y reintentan cinco veces sin asegurar la entrega
  ([webhooks de Jira Cloud](https://developer.atlassian.com/cloud/jira/platform/webhooks/)). El tráfico con token quedó
  fuera de los límites por puntos de marzo de 2026 ([límites](https://developer.atlassian.com/cloud/jira/platform/rate-limiting)).
- **Los adjuntos.** El sitio acepta 1 GiB por archivo (`uploadLimit` de `GET /rest/api/3/attachment/meta`, leído el
  2026-12-02), pero por la API, arriba de unos 120 MB, el alta de un adjunto puede responder 413 aunque el archivo quedó,
  o 504 ([JRACLOUD-67715](https://jira.atlassian.com/browse/JRACLOUD-67715),
  [JRACLOUD-68099](https://jira.atlassian.com/browse/JRACLOUD-68099)).
- **El Storage de las instalaciones** no acepta claves compartidas (`--allow-shared-key-access false` en
  `provision-azure.sh`): el permiso del video es un SAS de delegación de usuario, que firma la identidad de la Api.
- **El celular** no graba la pantalla desde el navegador: `getDisplayMedia` no existe en Chrome de Android ni en Safari
  del iPhone. El teléfono sí, con su propio grabador.

**Enmienda (2026-12-07, [ADR 0040](0040-modulos-habilitados-por-instalacion.md)):** `Modules:Helpdesk:Enabled = false` lo apaga entero, sin componerlo; la dirección de Jira sigue prendiendo o apagando el módulo compuesto.
