# ADR 0032: sin Redis la app sigue, y los permisos se leen de la base

## Estado

**Aceptada**, 2026-11-14, por decisión del usuario sobre la
[revisión de arquitectura del núcleo](../reviews/2026-11-14-arquitectura-nucleo.md#decisiones-del-2026-11-14) (N9, que
resuelve también N33 y O12). Rige desde el 2026-11-16, con la tarea 15 de los
arreglos del núcleo ([regla](../architecture/backend.md#caché-compartido-en-redis)). Enmienda el
[ADR 0009](0009-redis-como-unico-cache-de-datos.md) en lo que dice de los permisos y de la caída de Redis, y el
[ADR 0010](0010-catalogo-de-permisos-extensible.md) en lo que dice de invalidar después del seed. El resto de los dos sigue
vigente: Redis directo sigue siendo el único caché de datos compartidos.

## Contexto

El ADR 0009 hizo de Redis una dependencia obligatoria: su caída fallaba `/health` y toda operación que lo usara. Como los
permisos y el modo de registro pasaban por Redis, un corte de más de unos 30 segundos dejaba sin responder toda ruta con
permiso, `/api/me` y el ingreso; `/health` sacaba la copia del tráfico, así que tampoco cargaban la app, la pantalla de
ingreso ni los webhooks de Meta, que no lo necesitan; y una copia que se reiniciaba durante el corte no arrancaba, porque el
seed invalidaba en Redis al terminar.

La caché de permisos, además, no ahorraba consultas: cada pregunta leía en la base los roles de la persona y la versión de
cada rol antes de ir a Redis (1 + R consultas y R viajes, y hay políticas que preguntan tres veces). Adentro de un límite,
leer la versión abría otra conexión mientras la transacción retenía la suya.

## Decisión

1. **Los permisos se leen de la base, sin caché:** una sola consulta indexada por persona, con el contexto del pedido, que
   se memoriza en ese scope. Adentro de un límite corre en su conexión y su transacción. Se retiran
   `IPermissionCacheInvalidator`, la clave `permissions:role:<id>:<revisión>` y su lease.
2. **Sin Redis la app sigue:** su chequeo deja `/health` en Degraded, que responde 200, y la copia sigue en el tráfico; los
   ajustes (modo de registro, presentación y marca) se leen de la base, sin cachear, si Redis no responde. El seed termina
   aunque no pueda descartar los ajustes en Redis. «No responde» es no tener conexión, un comando vencido, un error del servidor o
   un comando que el cliente cancela al soltar un socket colgado: toda cancelación que no pidió quien llama.

## Consecuencias

- **Un cambio de roles o de permisos vale desde el pedido siguiente,** en todas las copias, sin descartar nada. Tampoco hay
  que avanzar el `ConcurrencyStamp` para que se vea: un cambio de claims fuera de Identity también vale.
- **Una consulta por persona y por pedido,** aunque la política pregunte varias veces: `SELECT DISTINCT` de los claims de
  permiso de los roles de la cuenta, que entra por la clave primaria de `AspNetUserRoles` y el índice de `RoleId` de los
  claims. Antes eran 1 + R consultas por pregunta.
- **Lo memorizado vale lo que dura el scope:** un cambio de roles en la mitad de un pedido no cambia lo que ese pedido ya
  preguntó. Un worker que pregunta por muchas personas memoriza una entrada por persona; abre un scope por operación, como
  ya hace.
- **Con Redis caído o colgado** anda todo lo que no lo necesita para su efecto: el arranque, el ingreso por correo y con
  Google, los permisos, la configuración, la app y los webhooks. **WhatsApp en modo Solo (RD4, D1, 2026-12-09):**
  acceso y salida coordinan los turnos por destinatario en memoria si Redis no responde. El proceso conserva los turnos
  y su espera incluso cuando vuelve Redis. Las réplicas sólo comparten coordinación por Redis.
- **Padrón de terceros de ARCA (RD5).** Si Redis falla, se usa la consulta SOAP directa. Si el fallo ocurre al guardar una
  respuesta ya obtenida, se devuelve esa misma respuesta. El adaptador registra hasta un Warning por minuto. El presupuesto
  de espera por otro llenado conserva el resultado `Arca.Connection.Unavailable`.
- **Tickets WSAA de ARCA (RD6).** Un ticket que sirve o un bloqueo vigente se resuelve desde Redis o con una lectura
  sin seguimiento de PostgreSQL cuando Redis falla. Guardar, bloquear o liberar confirma primero en PostgreSQL. Si la
  invalidación posterior falla por indisponibilidad, el caso conserva el resultado confirmado y registra hasta un Warning
  por minuto.
- **Descarte de ajustes después del commit (RD6, D2a, 2026-12-09).** Un cambio confirmado de ajustes o de una imagen de
  marca devuelve su éxito habitual (204 o 200). El descarte de `settings:snapshot:v1` continúa aunque se cancele el pedido.
  Si falla por indisponibilidad de Redis, registra un Warning y la entrada previa vence con su TTL de 300 segundos.
- **Configuración y catálogos de los módulos (RD7, 2026-12-09).** Una lectura que usa Redis vuelve a su fuente cuando
  Redis falla. Las escrituras de ajustes conservan el resultado confirmado en PostgreSQL y los proveedores sólo publican
  respuestas exitosas. Las [reglas de caché](../guides/agregar-cache.md) detallan el respaldo y las pruebas.
- **Convivencia entre revisiones.** La revisión anterior usa las claves de 60 segundos y la nueva, la instantánea de
  300 segundos. Cada una descarta su formato. Un cambio confirmado en una revisión puede tardar en aparecer en la otra
  hasta que venza la entrada de esa revisión. Una fábrica que ya leyó el estado anterior puede publicarlo durante lo que
  quede de su lease (15 segundos por defecto). Los aciertos conservan el vencimiento y una fábrica que consulta después
  del commit lee el estado confirmado.
- **La lectura de los ajustes sin Redis** pega a la base en cada pedido mientras dura el corte. El log lleva un Warning por
  proceso y por minuto, con la excepción; las demás lecturas van a Debug, sin ella.
- **El front** muestra un texto propio para un 5xx sin referencia (el 502 o el 504 del ingress, o una respuesta que no es
  ProblemDetails), en lugar de pedir que se informe el código «?».

## Alternativas descartadas

- **Lo mínimo, sólo el chequeo en Degraded y el texto del front:** deja sin ingreso ni permisos hasta que vuelva Redis.
- **Memorizar los permisos por scope y conservar la caché de Redis:** evita las preguntas repetidas, pero no saca la segunda
  conexión adentro de un límite ni la dependencia de Redis.
- **Un caché local por proceso como respaldo:** el ADR 0009 retiró los niveles locales, y una revocación tardaría en verse en
  cada copia.
