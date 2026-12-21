# Revisión integral: MW1–MW7, Redis RD1–RD8, EC-1–EC-10 y módulos por empresa

- **Fecha:** 2026-12-12
- **Revisor:** Claude Code (Opus 5.5). Revisión independiente, de sólo lectura y con pruebas locales. Sin cambios de código,
  commits, push, despliegues ni cambios en Jira.
- **Versión revisada:** backend `2e481fa1c` (main, un commit adelante de `origin/main`) y front `35b9a741` (main, igual a
  `origin/main`). Entre `56251bf53` y `2e481fa1c` sólo cambian cuatro documentos (ADR 0046, ADR 0021, el índice de ADR y
  un plan), así que el código revisado es el de `56251bf53`, el mismo que pasó el CI y se promovió el 11/12. Después,
  otra sesión rebasó `main` sobre `origin/main` y lo publicó: `2e481fa1c` es hoy `3a65982c1`, con el mismo cambio.
- **Trabajo local preservado:** los dos checkouts tienen cambios sin commitear de otra sesión (reapertura de chats y
  plantillas de WhatsApp, envío de formularios y conexión de IA con `AiProviderEndpoint`). No se tocaron. Todo lo
  verificado sale de una copia exacta del commit (`git archive 2e481fa1c` en `.artifacts/revision-claude-1212/back`) o
  de `git show HEAD:`.
- **Cómo se trabajó:** ocho lecturas adversariales independientes, una por frente; cada hallazgo alto se volvió a leer en
  el código antes de aceptarlo. Build, unitarios, arquitectura, integraciones focales y una sonda de consultas corrieron
  por el carril sobre la copia limpia. Dev se leyó con `az` sin cambiar nada: configuración, métricas y conteos de logs.
- **Seguimiento:** 2026-12-13, en la sección siguiente: qué quedó arreglado y publicado, y lo nuevo de CI y Dev.

## Seguimiento al 13/12: lo arreglado y lo publicado

**Dev y los dos clientes corren el mismo paquete.** Es `dev-49150375477-2`, con back `4717803da` y front `20cbe465`.
Dev lo recibió el 13/12 a las 21:18 UTC; los clientes, a las 22:30 UTC, con «Publicar un paquete probado» (`49165405575`
y `49165409301`, aprobadas por el titular), y con él la migración `AddBusinessFormCatalogResponseCounts`.
- **CI:** la corrida `49150375477` pasó sus 17 trabajos al segundo intento. En el primero falló una prueba de
  Formularios 2/2 que dependía del orden de dos Guid v7 creados en el mismo milisegundo; la arregló `99ccc6d47`
  (AB-337). La corrida anterior, `49145373540`, pasó las pruebas pero no armó el paquete: el front cambió a mitad de
  camino.
- **Revisiones:** dev en `gh49150375477-a2`, con 0,5 vCPU y 1 GiB. En los clientes, la publicación creó
  `gh49165405575-a1` y `gh49165409301-a1`, y el provisionador del paso 11, `--0000005` y `--0000004`.
- **Comprobación del 13/12:** las tres responden `/health` y la web con 200. El arranque no muestra errores ni
  excepciones de la Api, sólo los avisos conocidos (`libgssapi`, EF 10102 y 10103, el puerto de HTTPS) y
  `hangfire-registration` en Degraded al arrancar, como dice el paso 12. En el cliente con WhatsApp, la
  publicación confirmó que su número entrega en su propia instalación.

Lo que dice «subido» entró a `origin/main` el 13/12, hasta `4717803da`, y corre en dev y en los dos clientes.

| Paso (sección 7) | Hallazgo | Estado | Commits | Prueba que lo protege |
|---|---|---|---|---|
| 1 | A1 | Arreglado y publicado | `c1be331ac` y la cola secuencial `whatsapp-flow-replies` (en `26d9804e4`) | `WhatsAppFlowReplyRoundTests`: una falla pide su reintento y la respuesta se captura al vencer. `WhatsAppFlowRepliesPendingTests`: la pendiente se procesa al arrancar, sin webhook nuevo. El doble de `WhatsAppFakes.cs` respeta el backoff |
| 2 | M8 | Arreglado y subido; chequeo local `pre-push` implementado | `687a85bd0` (el plan), `00aee4a5a` (el dato de prueba de `HelpdeskOptionsValidatorTests`, el 13/12) y `harnesses/git-hooks/pre-push` | `ClientTermsPrePushHookTests`: el hook `harnesses/git-hooks/pre-push` lee la lista local fuera del repo, falla cerrado si falta o está vacía, bloquea coincidencias sin imprimir el término y deja pasar commits limpios |
| 3 | A3, M7 | Arreglado y aplicado el 14/12 en dev y en los dos clientes; los residuos, debajo de la tabla | M7: `c3b1e07be` (AB-369). A3: `7885c8231` y la guía de Soporte en `3573b50d2` (AB-370). La guarda de nombres del provisionador, `66500c841` (AB-372). Documentación: `755fa8427` y el sitio en `489b69480` | `publish-azure.test.mjs`: la revisión sólo se crea por `@sha256:`, y una etiqueta sobrescrita o una imagen ajena no llegan a una revisión. `registry-access-script.test.sh`: dev con AcrPush y los clientes con AcrPull, sin AcrPush. `redis-deployment-script.test.sh`: Redis por huella. `installation-credentials-script.test.sh`: el script frena si otra instalación ya tiene el secreto de Meta, Jira o SMTP, y al apagar WhatsApp retira sus secretos. Cada una falla sin el control que cuida. En Azure, el 14/12: la Api y Redis por `@sha256:` en las tres, ningún secreto repetido entre instalaciones, `/health` Healthy y un mensaje real de ida y vuelta en dev y en el cliente con WhatsApp |
| 4 | A2, M14 | Arreglado y publicado | Back: avisos acotados (`whatsapp.chat`, `whatsapp.read-state`, `whatsapp.thread`) en `26d9804e4`, bandeja con `hasNext` y sin conteos en `d4eb3d455` y M14 en `49bcfd333`. Front: `bbaf194f`, el paginado de `b4645ad7`, las 29 cohortes de `16200b24` y `23b8fb21` | `WhatsAppChatTests`: la primera página de 10.000 contactos sale por índice y en dos SQL, sin contarlos. `LiveNoticeHubTests`: la pestaña reanuda con `Last-Event-ID` y los permisos de todos se leen de una vez. En el front, `WhatsAppChatLiveNotices.test.tsx`, `liveNotices.test.ts` y `useChatThread.test.tsx` |
| 5 | M4 | Arreglado y publicado | `6081e9e55` | `MessageHandlerFailureTests`: recorre por reflexión todos los `*Handler` y exige que ni la cola de errores ni el log guarden el texto de terceros |
| 6 | A4 | Arreglado y publicado | `46550b69b` y `8d9609bb6` (AB-327); front `9172a6e7` | `FormDashboardQueryTests` con `ExplainPlanAssert`: el tablero y la búsqueda de texto leen sólo las filas de su formulario mientras otro crece a 20.000. En el front, `FormDashboard.test.tsx` |
| 7 | A5, EC-7 | Arreglado y publicado | `c4f69086c` y `99ccc6d47` (AB-337) | `FormCatalogDeletionIntegrationTests` con `ExplainPlanAssert`: los usos no leen más filas del índice que las del catálogo fuera de respuestas con 10 y 100 respuestas por formulario, y las cuentas siguen al índice cuando cada formulario pierde una respuesta, sin depender de cuál nombran primero. `FormCatalogEndpointsTests.SaveScope`: el guardado carga sólo opciones por id. `FormCatalogItemDeletionIntegrationTests`: el borrado de una opción termina con el lock de definiciones tomado. `CatalogFullLoadBoundaryTests`, también por llamadores indirectos |
| 8 | M9, M10 | Arreglado y publicado; la red no se restringe (AB-357, cerrado el 21/12) | `c4870705e` y `17c958922` (AB-320) | `ExternalDatabaseLoginRedirectTests`, con un servidor TDS falso: SqlClient 6.1.8 sigue el enrutamiento siempre, así que lo contiene la salida de red de Azure. `ExternalDatabaseSqlServerTests`, contra SQL Server 2022 real y ahora en el CI: el chequeo recorre todo el servidor con una lista cerrada de permisos de lectura, y sin `VIEW ANY DATABASE` la prueba queda «sin verificar». El certificado fijo del túnel subió el 13/12 (AB-353). El 21/12, con la base externa de un cliente ya conectada, el titular decidió no restringir la salida de red: AB-357 se cerró y el riesgo aceptado está en la enmienda del ADR 0041 |
| 9 | M11 | Arreglado y subido | `e7ddcf4a1` y la consecuencia escrita en `f46c786d4` (AB-339) | `AiAssistantExecutionServiceTests`, en rojo primero: después de un resultado MCP el turno no ofrece ni acepta otra herramienta externa. Con Anthropic y OpenAI eso es una sola llamada MCP por turno ([ADR 0042](../decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md#enmiendas)) |
| 10 | M12 | Arreglado y subido; el titular confirmó el 13/12 que el dueño renueve la lease de llenado | `8f88d6126`, `26b95e7ec` y `4689844c8` (AB-340) | Con Jira lento y dos hosts, cinco lecturas llaman a lo sumo dos veces, sin el aviso de Redis (en HEAD, seis). Integración de las nueve clases, 55/55. `ArcaInvoicingCacheTests`, en rojo primero: los cachés de WSFEv1 no vuelven a leer cuando vence la espera |
| 11 | M3, M13 | Arreglado y aplicado: Redis reaplicado el 13/12 en dev y en los dos clientes | `117af310d` (AB-316) | En las tres, `INFO` da 256 MB y `allkeys-lru`, `CONFIG` responde «unknown command» y la Api conecta; `/health` da Healthy. `redis-deployment-script.test.sh` corre en «resto», pasó en `49172332292` y falla si se quita el control del ingress |
| 12 | M2 | Arreglado y subido | `3d93438e7` y `e1ad562d9` (AB-318) | Con una fila vieja real en `hangfire.lock` el registro espera su vencimiento y reintenta hasta completar. `/health` muestra `hangfire-registration` en Degraded desde el arranque hasta registrar todos los recurrentes, sólo donde corre el servidor |
| 13 | M1, MW7 | Código arreglado y publicado. Medido en Azure 18 h, del 13/12 22:43 al 14/12 16:45 UTC: el titular cortó la medición antes de las 24 h para publicar. El log en reposo quedó en cero, pero la CPU no llega a la tarifa quieta (ver M1; sigue en AB-373). H3 (AB-300): el titular decidió mantener `TypeLoadMode.Dynamic` en Wolverine | `1a9b758ca` (AB-300, AB-328) | La prueba de reposo dispara cada job como si llegara su hora y exige cero líneas en `Information`; el sync de Jira sin actividad reciente corre una vez por hora. Pasó en las 10 ejecuciones de «resto» desde el arreglo |
| 14 | M5, M6 | Arreglado y subido | M5: `c91f233a5`, `e29b4b51c` y la regla escrita en `c0622d1b3` (AB-342). M6: `5cb86ccd2` (AB-343) | `UserGuardTests` y `RolePermissionsModuleLifecycleTests`: quien administra cuentas recibe 403 al dar un rol con sólo `whatsapp.read` con WhatsApp apagado. `WhatsAppConnectionEndpointsTests`: un webhook de otra instalación ya no sale «Conectado». Las dos, en rojo primero |
| 15 | Diferimiento de módulos apagados | Arreglado y subido | `779625d7a` y `1fa05bda3` (AB-345) | Sobre una base aislada, el aviso de un módulo apagado queda estacionado sin pasadas ni logs y su handler corre una sola vez al prenderlo. `DisabledModuleMessageReleaseTests`: una falla pasajera al soltarlos se reintenta con `/health` en Degraded, salen todos aunque tengan la misma hora, y el que una revisión vieja vuelve a estacionar se suelta otra vez |
| 16 | R1 a R8 | R1 y R2 subidas (AB-344). La deuda de R1 (AB-346 a AB-348) y R3 a R8 (AB-349) entraron a `origin/main` el 14/12, hasta `cd8f59166`, con la suite entera en verde (corrida `49267600968`); dev las tiene desde el 14/12 (publicación `49297121729`) | R1 y R2: back `3863c3d47`, `0ae0f3ee9`, `b26999ae7` y `dcc5a304e`, front `20cbe465`. R3 a R8: back `af5a536b7` y front `a5e55ca9` | `QueryIndexPlanTests` (R1): las rutas GET sin parámetros, sobre una base propia y con `enable_seqscan` apagado, ya sin deuda: índices para aprobaciones, diseños y catálogos (AB-346, migración `AddFormApprovalAndListIndexes`), «Mis pedidos» como unión de dos lecturas por índice (AB-347) y las corridas del robot de ARCA, dos a lo sumo, entre las tablas que se leen enteras (AB-348). `ConstantQueryCountTests` (R2): cuentas y roles con 2 y 25 filas; en el front, `recordRequests`. R3: `BoundedReaderQueryTests` y `RowReadBudgetTests` (deuda AB-358 y AB-359). R4: `NoExternalCallsOnScreenReadTests` (AB-361). R5: `pickerPagination.test.ts` (AB-362 y AB-363). R6: `AsyncPersistenceAndStreamingTests`, sin deuda. R7: `queryDiscipline.test.ts` (AB-333 y AB-364). R8: `ResourceLockKeyTests` (AB-360) y `CachedSingletonAndConditionalGetTests`. Cada una falló con su regresión puesta a mano en una copia: el sync de Jira previo a M1, el lock global al borrar opciones, los usos con el historial, un `ToDictionary` sincrónico, el tablero sin `refetchOnWindowFocus: false` y el `FolderFormsDialog` previo |
| 17 | Proceso | Hecho | `35496e50f` (AB-341) | Jira al día con el código; la guía de validación pide un commit por ticket |

**Paso 3, lo que queda abierto (14/12):**
- **Soporte:** todos los clientes crean sus pedidos en el mismo proyecto de Jira, así que el token de cada cuenta de
  servicio lee los pedidos de los demás. Lo decidió el titular el 14/12; un proyecto por cliente lo cerraría.
- **Registry:** la identidad de GitHub de dev conserva Contributor sobre el grupo del registry y puede borrar imágenes.
  No cambia lo que corre un cliente, porque la huella no se reescribe, pero un borrado dejaría sin imagen la próxima
  publicación o una réplica nueva.
- **Correo:**
  - Uno de los clientes todavía manda con la Gmail del titular, con una contraseña de aplicación que ya no comparte con
    otra instalación, hasta que diga su casilla.
  - Esa contraseña vieja no se revocó porque el multitenant la usa en local.
  - El envío real de un correo por la casilla nueva del otro cliente no se probó: sí la conexión desde Azure y el
    usuario y la contraseña.
- **Meta:** el multitenant tiene sus propias credenciales de WhatsApp. Todo indica que son de otra app, pero no se
  confirmó con Meta.

**Nuevo en CI y Dev (corroborado):**
- **Una tanda colgada (AB-334).** La corrida `49049838335`, del push de `28e70bdb5` (sólo documentos), quedó en la tanda «resto»
  de integración hasta su tope de 55 min y terminó cancelada. El log no nombra el test. Esa tanda suele tardar unos 20 min.
  - **Causa probable:** dos pruebas esperaban sin plazo el registro de Hangfire, que reintenta una falla pasajera con el
    reloj falso compartido, que nadie avanza.
  - **Arreglo:** esos hosts usan el reloj del sistema (`9a47c02df` y `75cca4f4e`), y el CI corta un proceso sin tests
    terminados a los 10 min y nombra los que siguen corriendo (`19cce2a96`).
  - **Comprobado:** la corrida `49122468317`, la primera con estos arreglos, pasó; «resto» tardó 20 min.
- **Un test intermitente (AB-335).** `AiAssistantOperationContinuationTests` falló en el primer intento de `49031503935`: dos
  tests, en su primer envío. Pasó al repetir la corrida. Comparte colección con `AiAssistantTurnModuleSwitchTests`
  (AB-314), que apaga y prende el módulo de IA.
  - **Causa:** el PostgreSQL de la colección se quedó sin conexiones (53300). Las bases propias de los escenarios que
    prenden el trabajo de fondo de todos los módulos dejaban decenas de conexiones en el pool.
  - **Arreglo:** esas bases ahora se borran al terminar (`9a47c02df`).
  - **Comprobado:** la misma corrida pasó al primer intento.
- **Dev se queda sin memoria (AB-336).**
  - **Qué pasó:** el 12/12 la Api de dev llegó a sus 0,25 vCPU en tres ratos (19:07–19:23, 20:44–21:02 y 22:16–22:21
    UTC). Hubo `FormPublicationsPending` y `WhatsAppFlowsPending` cancelados, timeouts de Npgsql y un chequeo de la base
    de 76 s. Cada rato terminó con un reinicio por el liveness probe.
  - **No es un bucle de las vueltas:** entre 20:44 y 21:02 hubo sólo tres vueltas de cada cola, y `TimeSpan.Zero` sale
    sólo con otra operación vencida o con una vuelta que el timeout de Wolverine corta antes.
  - **La causa más probable es la memoria:** dev tiene 512 MiB y vive en el techo. A los 47 min de vida usaba
    511,3 MiB y `memory.failcnt` marcaba 130.706; su working set máximo por hora quedó entre 587 y 613 MiB desde el
    12/12.
  - **Sigue pasando:** el 13/12 volvió a reiniciarse dos veces.
  - **Con 1 GiB:** desde las 13:58 UTC del 13/12, dev tiene 0,5 vCPU y 1 GiB, como los clientes (`2c7f33ae2`). En las
    dos horas y media siguientes no se reinició y su working set máximo por hora quedó entre 585 y 616 MiB.
  - **Falta:** confirmarlo con contadores del GC.
- **M1 sigue.** Después de publicar, la media por hora de las dos instalaciones de clientes subió con la vida del
  proceso, de 0,014–0,015 a 0,018–0,020 vCPU en ocho horas; dev quedó entre 0,016 y 0,020. Las tres siguen por encima
  del umbral de 0,01 vCPU de la tarifa quieta. La memoria también crece con la vida del proceso: en las instalaciones de
  clientes (1 GiB), de 599 a 752 MiB y de 550 a 621 MiB en doce horas. La medición de 18 h del paso 13 está en M1.

**Prueba en dev del 13/12** (en el Chrome del titular, sin cargar datos):
- **IA (AB-323):**
  - El selector tiene los seis proveedores. Muestra «Dirección del servicio» para el servicio compatible y «Región»
    para Model Studio.
  - Guardar `http://10.0.0.5/v1` responde 400 y marca el campo, y «Probar» se apaga con un cambio sin guardar.
  - La prueba de conexión falló una vez de dos en el tercer paso (ver los hallazgos nuevos).
  - El asistente de Inicio contestó «¿Cómo cambio el idioma?» con fuente verificada.
- **Agente de WhatsApp (AB-329):** «Probar» queda apagado con «Guardá el perfil del agente para probarlo.». Dev no
  tiene perfil, así que la respuesta con la información del negocio queda sin probar.
- **A4:**
  - El tablero no se vuelve a pedir al volver el foco pasados 30 s, y sí al cambiar el período.
  - La búsqueda de texto queda sin probar: dev no tiene un formulario con preguntas de texto y respuestas.
- **A2:**
  - `GET /api/whatsapp/chats` devuelve `items`, `page`, `pageSize` y `hasNext`, sin conteos. Con una sola
    conversación no aparece el paginado.
  - Los avisos en vivo con mensajes reales quedan para después del paso D de AB-322. Un mensaje al número de prueba
    reabriría la ventana de 24 h que D necesita cerrada.
- **M14:**
  - Con la bandeja abierta media hora, el stream de avisos se cerró al vencer el token (a las 09:59 y a las 10:14).
  - La pestaña renovó el token y se reconectó en el mismo segundo, sin volver a pedir ninguna pantalla. En esa media
    hora sólo hubo renovaciones de token y streams.
- **Instalaciones de clientes:**
  - Con la sesión del titular abren Inicio, Formularios y la bandeja de WhatsApp, con su marca.
  - En la que estuvo quieta toda la noche, las primeras consultas tardaron unos 2 s cada una.

**Hallazgos nuevos de la prueba:**
- **La prueba de conexión de IA da falsos negativos (AB-330).** `AiConnectionProbePolicy` no obliga a usar una herramienta en
  el segundo pedido. Si el modelo contesta con texto en vez de llamar a `probe_answer`, el tercer paso falla con
  «puede que no admita herramientas». Con `gpt-5.6-sol` pasó una vez de dos.
- **El asistente de Inicio muestra markdown sin formato (AB-331)** («\*\*Idioma\*\*»). Las instrucciones (`Prompt.SystemV2`)
  no piden texto plano y el front muestra el texto tal cual.
- **El mensaje de dirección inválida mezcla proveedores (AB-332).** Al servicio compatible también le dice «Elegí una región de
  la lista o ingresá una URL HTTPS pública…».
- **Al volver el foco se releen pestañas ocultas (AB-333).** Con el tablero abierto, el foco volvió a pedir la planilla
  (`records/search`) y la lista de aprobaciones de las pestañas ocultas, además de los contadores (ver EC-3).

## 1. Resumen

**Lo que quedó bien.** La base de mensajería (MW1) y el correo y el acceso por WhatsApp (MW3) cumplen lo que prometen y
tienen tests que detectan la regresión. De los once hallazgos de la verificación de MW4–MW7, ocho quedaron cerrados con
su test y tres en parte. Redis no guarda permisos, tokens ni datos que dependan del usuario, cifra el padrón y usa HMAC
con clave secreta, y cada instalación tiene el suyo. EC-1, EC-2 y EC-10 tienen presupuestos que fallan si vuelve el
problema. Las etapas 3 y 4 tienen un transporte y unos sellos sólidos. El mismo código pasó el CI completo (13.621 tests
de .NET con PostgreSQL y Redis reales, 6.862 de Vitest y 1.576 escenas) y se promovió a dev y a las dos instalaciones de
clientes el 11/12. En la copia limpia de `2e481fa1c` pasaron el build sin advertencias, 1.641 + 7.251 unitarios, 276 de 277 pruebas de arquitectura (la restante falla por el entorno de la copia y pasó al repetirla con un índice de Git propio) y 386 de 387 integraciones focales (la restante es un test sensible al plan que pasó aislado dos veces).

**Lo que hay que corregir primero.**
1. **A1 (MW2a):** una respuesta de Flow que falla una vez queda sin reprogramar ni barrido al arrancar; se procesa
   recién cuando llega otra respuesta de Flow, o se rechaza por vencida. Es una regresión respecto del worker anterior.
2. **A2 (LV1 y EC-9):** cada cambio de WhatsApp, incluida la lectura de un operador y cada estado de entrega, hace que
   todas las bandejas abiertas vuelvan a pedir la lista, y cada pedido cuenta todos los contactos con un agregado que el
   front no usa. Medido con 10.000 contactos: cada pedido de la bandeja hace 4 SQL y sus dos conteos recorren todos los contactos (3,4 ms; el filtro de no leídos, 12,4 ms con 2.526 páginas), todo lineal en contactos y multiplicado por operador y por aviso.
3. **A3 (arquitectura por empresa):** las instalaciones comparten el token y el App Secret de Meta, la cuenta de Jira y
   el SMTP; quien obtenga los secretos de una (dev publica sin aprobación) puede actuar sobre los números y los pedidos de
   las demás. Contradice «lo único compartido es el registry».
4. **A4 y A5 (EC-4 y EC-6):** el tablero y la búsqueda de texto de la planilla recorren las respuestas y valores de todos los formularios (531 ms de SQL por tablero con 10.000 respuestas, y ya con 2.000 propias inspecciona las 12.000 de la tabla); los usos de un catálogo crecen con todo su historial (122 ms con 22.000 respuestas) en el detalle y en cada catálogo del listado; y el borrado de opciones recorre JSONB de toda la base con el lock global tomado.
5. **Dev:** el Redis de dev sigue con la configuración del 27/11 (`noeviction`, sin comandos deshabilitados); el registro de jobs de Hangfire quedó incompleto tras un reinicio del 11/12 (AB-318 no alcanzó); y en reposo, con cero pedidos, la CPU de la Api crece con la vida del proceso y no baja de 0,01 vCPU, mientras el sync de Jira corre cada 2 min con logs `Information`: la tarifa de reposo de MW7 no se alcanza.

**Optimizaciones que se sostienen con volumen.** Las sentencias por pedido se mantienen constantes con el volumen en todo lo medido (planilla 15, tablero 14, usuarios 3, bandeja 4, hilo 6); la exportación repite exactamente los 20 y 60 SQL de EC-5; las páginas de opciones devuelven ≤ 20 filas; el guardado de roles cumple 8 SQL y 0 SAVEPOINT; `/api/me` usa 2 SQL y la presentación sale de Redis. Lo que no se sostiene con volumen está en A2, A4 y A5.

**Lo que no se puede cerrar leyendo código:** el túnel real y una instancia SQL que redirija (AB-320), un servidor MCP y
un modelo reales, qué WABAs alcanza el token de Meta, la causa de la curva de CPU en reposo y la memoria de la exportación
con respuestas anchas.


## 2. Hallazgos por gravedad

Cada hallazgo dice si se confirmó en ejecución (local o Dev), si se desprende del código (releído por Claude o por el
revisor del frente) o si requiere otra verificación, con la prueba que lo cerraría.

### Alta

**A1 · MW2a (AB-295) · Una respuesta de Flow que falla queda sin aviso hasta que llegue otra respuesta**
- **Dónde:** `src/ArquitecturaBase.Application/Modules/WhatsApp/Services/WhatsAppFlowReplyService.cs:30-61`,
  `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/Persistence/Readers/WhatsAppFlowSessionReader.cs:10-24`.
- **Condición:** `ProcessOneAsync` falla por algo pasajero (medios, base, protector). `RegisterFailureAsync` fija
  `FlowReplyFirstFailureAtUtc = now`. La relectura `ListPendingFlowRepliesAsync(1)` aplica `RetryDueAt(now)`, que la
  excluye por 30 s, así que `left.Count == 0` y la vuelta devuelve `null`: el handler no se reprograma.
- **Por qué no hay otro despertador:** `WhatsAppFlowRepliesPending` sólo lo publica el guardado del webhook
  (`WhatsAppWebhookPersistence.cs`), y no existe un `*Startup` para respuestas de Flow (sí para entrada, salida, IA,
  correo, acceso, publicación y retiro de Flows).
- **Impacto:** la respuesta de la persona queda sin capturar ni confirmar hasta que entre otra respuesta de Flow de
  cualquier contacto; pasado el plazo de `GivesUp`, se rechaza. Es una regresión frente al worker anterior, que miraba
  cada 30 s, y contradice el plan MW2a («a los 30 s si una quedó pendiente después de fallar»).
- **Test que no lo ve:** `WhatsAppFlowReplyServiceTests.Rounds.cs:30` pasa porque el doble de
  `TestDoubles/WhatsAppFakes.cs:179-183` ignora el backoff.
- **Estado:** confirmado en código (releído por Claude).

**A2 · LV1 (AB-305) y EC-9 · Cada cambio de WhatsApp hace releer la bandeja a todos los operadores, y cada lectura cuenta
todos los contactos**
- **Dónde:** `src/ArquitecturaBase.Infrastructure/Modules/WhatsApp/LiveNotices/WhatsAppChatLiveNoticeInterceptor.cs:73-110`
  publica `whatsapp.chat` a todos los que tienen `whatsapp.read` por siete entidades, entre ellas `WhatsAppReadState`
  (la lectura de un solo operador) y cada estado de entrega. En el front, `WhatsAppChatPage.tsx:67` invalida la lista por
  cualquier aviso, sin mirar el `id`; `shared/api/liveNotices.ts:107-128` entrega cada aviso en el acto, sin agrupar, y
  `useChatThread.ts:98` vuelve a invalidar la lista al marcar leído.
- **Y cada `GET /api/whatsapp/chats` cuenta todo:** `WhatsAppChatQueryService.cs:25-26` llama a `CountChatsAsync`
  (`WhatsAppChatReader.cs:37-44`), un agregado sobre todos los contactos cruzado con el estado de lectura, además del
  `COUNT` del total (`:27`). El front sólo usa `unreadCount` de cada fila (`WhatsAppChatPage.tsx:127`); `allCount`,
  `unreadCount` y `needsPersonCount` del total no se muestran. El comentario del lector («remain available to existing
  clients») contradice EC-D5 y la regla de no proteger clientes que no existen.
- **Impacto:** con M operadores con la bandeja abierta, un mensaje entrante y su lectura producen del orden de M × (avisos
  del turno) pedidos de lista, cada uno con dos conteos sobre toda la tabla de contactos. Un turno del asistente suma de 5
  a 10 avisos. La medición de la sección 3 da el costo de cada pedido a 2.000 y 10.000 contactos.
- **Tests:** `WhatsAppLiveNoticesTests.cs:30` deja asentada la difusión; no hay presupuesto de pedidos ante una ráfaga ni
  de SQL en `GET /chats` (`WhatsAppChatTests.cs:26` toma sólo el comando con `ORDER BY`).
- **Estado:** confirmado en código (releído por Claude); costo por pedido medido en ejecución.

**A3 · Arquitectura por empresa · Las instalaciones comparten credenciales externas**
- **Dónde:** `docs/deploy/produccion-por-cliente.md:6` («Lo único compartido es el registry») frente a la tabla del
  mismo documento: el número de cada cliente usa «el token, el App Secret y la palabra de verificación … de la app», y
  Soporte usa «la misma cuenta del soporte y el mismo proyecto para todos los clientes»; el webhook de la app de Meta
  queda en dev. `docs/deploy/provision-azure.sh:499-505` acepta el token sin controlar su alcance. El plan
  (`docs/plans/2026-11-27-produccion-por-cliente.md:22`) dice «no comparten … claves».
- **Impacto:** quien obtenga los secretos de una instalación (incluida dev, que publica en cada push sin aprobación) puede
  enviar desde el número de otro cliente, leer sus plantillas y cambiar su `override_callback_uri`, es decir, desviar sus
  mensajes entrantes. Con el App Secret común puede firmar webhooks válidos para cualquier instalación: el filtro por
  `phone_number_id` no es un secreto. El token de Jira alcanza los pedidos de todos los clientes; la etiqueta
  `cliente-<x>` filtra la consulta, no la credencial. Al apagar WhatsApp, el script no retira el token ya cargado.
- **Estado:** confirmado en la documentación y el script (releído). Qué WABAs alcanza el token se verifica en Meta.

**A4 · EC-4 · El tablero y la búsqueda de texto de la planilla recorren las respuestas de todos los formularios**
- **Medido (sonda, PostgreSQL real):** con un formulario de 2.000 respuestas y otro ajeno de 10.000, tres sentencias del
  tablero (totales `41D8449C9A`, cubetas `C7CC8E6B2E` y personas `34C9E18F38`) hacen `Seq Scan` de **todas** las
  respuestas (12.000) y valores (60.000); con 10.000 propias, de 22.000 y 110.000. El tablero cuesta 171 ms de SQL con
  2.000 respuestas y 531 ms con 10.000 (HTTP p50 649 ms, p95 744 ms), y el front lo vuelve a pedir en cada foco pasados
  30 s (`useFormDashboard.ts:25-33`, `gcTime: 0`). La búsqueda de texto de la planilla hace `Seq Scan` de los valores de
  todos los formularios (60.000 → 110.000 filas).
- **Dónde:** el filtro de texto en `src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Readers/FormResponseQuery.cs:40-45`
  correlaciona por `RecordId` sin `DefinitionId`; las sentencias `matching` del tablero (`FormDashboardReader`) no
  encuentran un índice que las acote cuando el formulario es una fracción grande o mediana de la tabla.
- **Lo que no se confirma:** «respondida» y «sin responder» filtran por `FieldId`, que es propio de cada formulario, y en
  la medición inspeccionan sólo las filas del formulario (4.000 → 20.000).
- **Tests:** `FormDashboardQueryTests` prueba planes con 40 respuestas (y 72 + 4.000 en catálogos); el criterio de EC-4
  («0 Seq Scan en dashboard/search, records/search con filtro y records/counts») no se cumple con 2.000 + 10.000.
- **Estado:** confirmado en ejecución.

**A5 · EC-6 · Los usos de un catálogo crecen con todo su historial de respuestas, y el borrado de opciones recorre JSONB de
toda la base con el lock global**
- **Usos en lecturas frecuentes, medido:** `FormCatalogReader.Uses.cs:13-26` materializa todas las referencias del catálogo
  (`TargetKind <> 0`), también las que deja cada respuesta (tipos 9 a 12). Con 12.000 respuestas que usan el catálogo, la
  sentencia tarda 48 ms; con 22.000, 122 ms (12.012 → 22.018 filas inspeccionadas). La pagan `GET /api/forms/catalogs/{id}`
  y `GET /api/forms/catalogs` (por cada catálogo de la página), que el front repite al volver el foco y al abrir el
  selector de fuente (`CatalogExtraFieldInput.tsx:37-38`, `staleTime 0`, `gcTime 0`). Sin respuestas también crecen con
  las referencias entre catálogos (15 → 41 ms con 1.000 → 5.000 opciones con dos fuentes).
- **Borrado de opciones bajo el lock global:** con `DeleteItemIds`, `FormCatalogService.cs:178` toma
  `LockDefinitionsAsync` y `:222` corre `ListItemUsesAsync` (`FormCatalogReader.ItemUses.cs:11-45`), que por cada opción
  evalúa `jsonb_path_exists` sobre todo `BusinessFormPersonData` y `$.**` sobre borrador, versión, reglas y sugerencias de
  todos los formularios, y busca en `BusinessFormRecordReferences` por `(CatalogId, ItemId)` con sólo
  `IX_BusinessFormRecordReferences_CatalogId`. Mientras tanto se frena la autoría y la publicación de todos los
  formularios.
- **Estado:** usos confirmados en ejecución; el borrado, confirmado en código (releído), requiere una siembra con personas
  y formularios para medirlo.

### Media

**M1 · MW7 (AB-300), Dev · El reposo no llega a la tarifa quieta y la CPU en reposo crece con la vida del proceso**
- **Evidencia en Dev** (`ca-arquitecturabase-dev`, revisión `gh48774249584-a2`, la de `56251bf53`, métricas por hora del
  11/12 14:00 al 12/12 14:00 UTC): **0 pedidos** en 24 h, una réplica fija (`minReplicas 1`), red estable de ~880 B/s
  de entrada y salida, y CPU media que sube de 0,009 vCPU (17:00) a 0,021 vCPU (11:00 del 12/12). Baja a 0,0097 vCPU
  después del arranque de las 13:21 UTC del 12/12. La memoria de trabajo queda en ~600 MiB con un límite de 0,5 GiB.
- **Logs en reposo** (Log Analytics, sólo conteos): ~104 líneas por hora (~34 KB/h). El 73 % son
  `HelpdeskSyncService` y `HelpdeskSyncSteps` en `Information`: el job `helpdesk-jira-sync` corrió 718 veces en 24 h
  (cada 2 min) y cada vez consultó Jira («0 changed tickets»). `FormDraftRetentionService` corrió 96 veces (cada 15 min),
  también en `Information`. No queda ningún `Logging__LogLevel__*` en la Api de dev, así que el parche de log ya no está
  allí.
- **Impacto:** Container Apps cobra la tarifa de reposo sólo si la réplica usa menos de 0,01 vCPU y recibe menos de
  1.000 B/s ([facturación de Container Apps](https://learn.microsoft.com/en-us/azure/container-apps/billing)); con la CPU
  por encima de 0,01 vCPU casi todo el día y la entrada en ~880 B/s, la réplica no califica, que era el objetivo de MW7. La curva que crece y se reinicia con el proceso sugiere algo que se acumula
  en memoria o una tarea periódica cuyo costo crece; hace falta perfilar (`dotnet-counters`, `dotnet-gcdump`). La prueba
  de reposo (`WolverineHealthTests`, 65 s) no puede ver crons de 2 y 15 min.
- **Estado al 12/12:** confirmado en Dev (métricas y logs). La causa de la curva requiere perfilar.
- **Medición de 18 h en Azure (paso 13, AB-300).** Fue del 13/12 22:43 al 14/12 16:45 UTC. El titular la cortó antes
  de las 24 h para publicar el paquete nuevo. Las dos instalaciones de clientes corrieron `1a9b758ca` sin reinicios,
  con una réplica de 0,5 vCPU y 1 GiB. Dev se publicó varias veces en la ventana y queda como referencia.
  - **Log:** en reposo, cero líneas por hora en las dos. El cliente sin WhatsApp escribió 2 líneas en 18 h, avisos de EF
    al compilar una consulta; el otro, sólo lo que dejaron los pedidos de la gente desde las 10 UTC. Antes del paso 13
    eran ~104 líneas por hora (~78 KB/h) en cada una.
  - **CPU:** ningún minuto bajó de 0,01 vCPU. En el cliente sin uso, la media por hora subió sin saltos de 0,0138 a
    0,0210 vCPU (+0,4 milésimos por hora); en el otro, de 0,0138 a 0,025–0,027, con uso desde las 10 UTC. La entrada
    quedó en ~880 B/s y los pedidos en 0 o 1 por hora: lo único que impide la tarifa quieta es la CPU.
  - **Costo:** Cost Management factura los clientes enteros a tarifa activa: 43.200 vCPU·s por día (USD 1,04) más la
    memoria (USD 0,26), sin un segundo en la tarifa quieta. Dev tuvo entre el 16 y el 22 % de sus vCPU·s en reposo el
    12 y el 13/12, en las primeras horas de cada proceso. En reposo la vCPU cuesta 1/8: un día entero quieto ahorraría
    hasta USD 0,9 por instalación.
  - **Memoria:** en las horas quietas, de 554 a 585 MiB y de 605 a 617 MiB (691 con uso). Antes del paso 13 crecía de
    599 a 752 MiB y de 550 a 621 MiB en doce horas.
  - **Dónde va la CPU** (fotos de `/proc` por hilo cada 3 h, de sólo lectura, con el sí del titular). A las 4,5 h de
    vida el proceso gasta 13,5–14 ms/s: 3,6 son del hilo `.NET Timer` y 9–10 de hilos del pool que nacen y mueren. GC,
    Hangfire, Kestrel y sockets suman menos de 0,6. A las 18 h gasta 19,9 y 24,1 ms/s: el hilo de timers subió a 5,6 y
    6,9 ms/s, y los del pool, a 13–16. El GC corrió medio segundo en 16,7 h.
  - **El piso:** una copia local de la misma imagen, en Production y con probes como los de Azure, despacha ~50
    trabajos por segundo en el pool con 17–18 timers. Unos 40 son los latidos de cuatro `PartitionedRateLimiter`: los
    dos de `GlobalRequestLimiter`, el global de Formularios y el de las políticas del middleware. Cada uno despierta cada
    100 ms aunque no entre ningún pedido.
  - **La curva:** la copia local quedó plana 17 h en 14–15 ms/s, con el GC en ~45 MB y los timers en 17–18. El
    crecimiento aparece sólo en Azure. La copia no tiene el almacenamiento de archivos, Soporte, ARCA ni datos reales,
    y corre con cgroup v2. Falta contar timers y trabajos del pool dentro de Azure.
  - **H3 (decidido en AB-300):** el titular decidió mantener `TypeLoadMode.Dynamic` en Wolverine. Con `minReplicas: 1`,
    el arranque cuesta 8 a 12 vCPU·s por encima del piso en los primeros cinco minutos (menos de USD 0,001) y ~3 s una
    sola vez en el primer mensaje tras despliegue o reinicio (7,3 s contra 4,2 s antes de Wolverine en MW2), sin acoplar la
    compilación, `dotnet ef` ni las pruebas a la generación estática (`Static` pediría los cambios de H3 en pruebas de
    arquitectura, guías y `.editorconfig` para ganar esos ~3 s por publicación). Fuera del primer uso de cada mensaje, la
    generación de código no gasta CPU, y el heap de Roslyn sólo ocupa memoria, que se cobra por lo asignado. Sólo se
    reabriría si alguna instalación pasara a escalar a cero.
- **Estado al 15/12:** el log en reposo quedó arreglado y lo protege la prueba de reposo (AB-328, estable en 10
  ejecuciones de CI). En dev se probó `DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0` durante 18 h en
  `ca-arquitecturabase-dev--jobsdialog-261214-a1` (14/12 18:10 al 15/12 12:15 UTC): la media horaria quedó entre 0,0102 y
  0,0183 vCPU, por lo que `SpinLimit=0` solo no baja de la tarifa quieta de 0,01 vCPU. Sigue en AB-373: sacar los latidos
  de los limitadores y encontrar qué crece en Azure.

**M2 · MW6 (AB-318), Dev · El registro de jobs recurrentes quedó incompleto después de un reinicio**
- **Evidencia en Dev:** tras el arranque del 11/12 15:21:17 UTC (misma revisión), `HangfireRecurringJobRegistrar`
  falló 4 veces con `PostgreSqlDistributedLockException` (15:21:38, 15:21:58, 15:22:29, 15:23:14) y a las 15:24:29 dejó
  el `Error` «registration remains incomplete after 5 attempts». El arranque del 12/12 13:22 no repitió el problema.
- **Lectura:** el reintento de AB-318 (5, 15, 30 y 60 s) termina antes de que venza un lock abandonado por el proceso
  anterior (`DistributedLockTimeout` de 5 min, `JobsRegistration.cs:43`), justo el caso más probable de un reinicio
  forzado. La única señal es esa línea `Error`: `/health` no lo refleja y no hay otro intento sin reiniciar. Un job nuevo
  o el de un módulo recién prendido puede quedar sin programar.
- **Estado:** confirmado en Dev. Prueba propuesta: dejar una fila de lock vieja en `hangfire.lock` y arrancar.

**M3 · RD8 (AB-313), Dev · El Redis de dev sigue con la configuración anterior al plan**
- **Evidencia en Dev:** `ca-redis-dev` está en `ca-redis-dev--0000001`, creada y modificada por última vez el 27/11, con
  `--maxmemory 256mb --maxmemory-policy noeviction --save '' --appendonly no` y **sin** `--rename-command`. El ingress es
  TCP interno en 6379 (bien) y la contraseña va por `secretRef`. El plan lo deja como pendiente («Queda aplicar y validar
  en dev»), así que no es un bug, pero ninguna decisión de D1/D4 sobre memoria y comandos corre todavía en Dev.
- **Riesgo al aplicarlo, descartado:** el cliente de la Api no declara `CommandMap` para los comandos renombrados
  (`CachingRegistration.cs:58-65`). Se descartó en ejecución: con `redis:8.6` y los argumentos exactos del provisionador (`CONFIG`, `FLUSHALL`, `FLUSHDB`, `DEBUG`, `REPLICAOF`, `SLAVEOF` y `MODULE` deshabilitados), el cliente con las opciones de la Api conecta en 0,5 s y SET, GET, SET NX y EVAL funcionan; el autoconfigurado usa `INFO` y no falla. No hace falta `CommandMap`.
- **Estado:** confirmado en Dev.
- **Arreglado en dev el 13/12:** se reaplicó el provisionador. `ca-redis-dev--0000002` corre con 256 MB, `allkeys-lru` y
  los siete comandos deshabilitados: `INFO` da `maxmemory_human:256.00M` y `maxmemory_policy:allkeys-lru`, `CONFIG GET`
  responde «unknown command» y `evicted_keys` es 0. La revisión nueva de la Api (`--0000008`) conecta a Redis en 141 ms
  y `/health` da Healthy. El script se cortó por la red local después de que Azure aplicó la configuración de la Api; lo
  que seguía (la identidad y el environment de GitHub) ya estaba y no cambiaba nada.
- **Aplicado en los clientes el 13/12:** con el sí del titular, después de publicarles el paquete. El script corrió
  entero en los dos, sin errores. Redis quedó en `--0000002` con la misma evidencia que dev, y la Api, con una revisión
  nueva que conecta en 141 y 180 ms. De la configuración de la Api sólo se sumaron las banderas de los cinco módulos,
  con el valor que ya tenían por defecto; los secretos, los respaldos de la base (14 días) y el revisor del environment
  de GitHub siguieron iguales.

**M4 · H10 en MW2, MW5 y EC-8 · Hay handlers de Wolverine que dejan salir excepciones de terceros con su texto**
- **Dónde:** `HelpdeskSyncRoundService.cs:8-14` (handler de `helpdesk-sync`, agregado en EC-8 después del arreglo de V3),
  `AiAssistantTurnService.cs:17-25` y `AiAssistantTurnRunner.cs:47-52` (`throw;`), `AiAssistantDispatchService.ExpireAsync`
  (`:251-267`), `WhatsAppInboundRoundService.cs:44-62`, `WhatsAppOutgoingRoundService.cs:21-22` con
  `WhatsAppOutgoingProcessor.cs:44-45` y `WhatsAppFlowReplyService.cs:33,48,60`. `OperationLog.RunAsync` no sanea.
- **Impacto:** al agotar reintentos, `wolverine_dead_letters.exception_message` y el log de error guardan el mensaje y la
  pila. Contradice el ADR 0039 §3 y `Infrastructure/Messaging/AGENTS.md`. V3 se arregló servicio por servicio, sin la
  guarda global, y el hueco volvió con el primer handler nuevo.
- **Estado:** confirmado en código. Falta la prueba por reflexión sobre todos los handlers que proponía V3.

**M5 · Etapa 1 · La delegación ignora los permisos ocultos de un módulo apagado**
- **Dónde:** `PermissionDelegationGuard.cs:52-69` compara los permisos efectivos del catálogo activo (`PermissionsOf`
  sobre `catalog.Effective`).
- **Condición:** con el módulo apagado, un rol que sólo tiene permisos de ese módulo cuenta como rol sin permisos, y
  cualquiera que administre cuentas lo puede asignar, también a sí mismo.
- **Impacto:** al prender el módulo, esos permisos vuelven a valer (ADR 0040) sin que los haya dado alguien que los tenía.
  Con ARCA es emitir comprobantes con el certificado de la empresa.
- **Estado:** confirmado en código, sin test. Requiere ejecución para demostrar la escalada.

**M6 · Etapa 2 · La zona «Conexión» dice «Conectado» aunque el webhook entregue en otra instalación**
- **Dónde:** `WhatsAppConnectionClient.cs:100-125` toma la URL efectiva y sólo exige que exista y que la app esté
  suscripta; no la compara con el origen propio. `WhatsAppConnectionEndpointsTests.cs:86-121` acepta
  `https://example.test/phone-webhook`.
- **Impacto:** un número sin override cae al webhook de la app, que está en dev (ver A3): la pantalla dice «Conectado» y
  los mensajes se pierden en dev. Es justo la falla que la zona tenía que mostrar.
- **Estado:** confirmado en código.

**M7 · Arquitectura por empresa · Todas las instalaciones pueden escribir el registry, y se despliega por etiqueta**
- **Dónde:** `provision-azure.sh:118-119, 185-187, 646-652` (AcrPush para cada identidad de cliente, Contributor de dev
  sobre ese grupo) y `.github/workflows/publish-azure.yml:141-150, 195-200` (push y revisión por etiqueta).
- **Impacto:** cualquier identidad, o el pipeline de dev sin aprobación, puede sobrescribir una etiqueta que usa otro
  cliente, también la de su Redis. Rompe «exactamente lo probado».
- **Estado:** confirmado en código. Arreglo: desplegar con `@sha256:` y dejar a los clientes con AcrPull.

**M8 · Producto genérico · Hay nombres de clientes reales en el repo**
- **Dónde:** `docs/plans/2026-10-04-panel-conversaciones-inicio.md:32` (línea agregada en `2e481fa1c`) nombra una
  instalación cliente; `tests/ArquitecturaBase.Application.UnitTests/Modules/Helpdesk/HelpdeskOptionsValidatorTests.cs:65-80,133`
  usa la etiqueta de otro cliente como dato de prueba.
- **Impacto:** viola la regla de producto genérico en un repositorio público.
- **Estado:** confirmado en código. (Este informe no repite los nombres.) Antes de corregirlo dentro del commit, otra
  sesión rebasó `main` y lo publicó el 12/12 a las 13:53 (`2e481fa1c` pasó a ser `3a65982c1`). El nombre se quitó del
  plan en `687a85bd0`, sin publicar todavía; el historial público lo conserva. El del test sigue en el árbol.

**M9 · Etapa 3 (AB-320) · La Api valida el destino SQL antes de conectar, pero no después del login**
- **Dónde:** `src/ArquitecturaBase.Infrastructure/Modules/ExternalDatabases/Sql/SqlClientExternalDatabaseConnector.cs:67-72`
  abre la conexión con la IP ya autorizada, y `BuildConnectionOptions` (`:119-135`) fija
  `ApplicationIntent = ReadOnly`, la pista que activa el enrutamiento de sólo lectura de Always On. SqlClient 6.1.8 sigue
  un `ENVCHANGE` de enrutamiento (también el *redirect* de Azure SQL) y nadie comprueba a qué servidor quedó conectado.
- **Impacto:** un servidor detrás de un túnel permitido puede llevar a la Api a un destino fuera de la política (red
  interna del entorno u otros puertos de loopback); el código de error y la latencia de la prueba sirven para escanear
  puertos. En `TrustTunnelServerCertificate` el segundo servidor no se autentica.
- **Estado:** confirmado en código (releído); requiere ejecución con un servidor TDS falso que responda con un
  `ENVCHANGE` de tipo 20.

**M10 · Etapa 3 · La garantía de sólo lectura tiene huecos y su único test no corre en ningún lado**
- **Dónde:** `SqlClientExternalDatabaseConnector.cs:16-51, 138-147` no enumera permisos sobre clases ROLE ni APPLICATION
  ROLE (`GRANT ALTER ON ROLE::…` permite `ALTER ROLE … ADD MEMBER`), mira sólo la base de `InitialCatalog`, no ve
  servidores vinculados ni Service Broker, y un `Succeeded` no vence. `ExternalDatabaseSqlServerTests.cs:23-24` se omite
  salvo con `TEST_EXTERNAL_DATABASE_SQL_SERVER=true`, que ningún workflow define (en el CI de `56251bf53` fue el único
  test omitido).
- **Impacto hoy:** ninguno, porque la etapa no lee datos de negocio (ADR 0041 §6); se vuelve real con el primer
  consumidor. En esta revisión corrió localmente dentro de las focales, con la variable prendida, y pasó.
- **Estado:** confirmado en código.

**M11 · Etapa 4 · En un mismo turno, la salida de un servidor MCP puede dirigir llamadas a otra herramienta externa**
- **Dónde:** `AiAssistantExecutionService.cs:188-198`: `Conflicts` sólo separa ámbitos distintos (`External` contra
  `Internal`), así que dos llamadas externas, aun de servidores distintos, conviven en un turno.
  `McpAssistantCapabilitySource.cs:90-113` mantiene una sesión por conexión.
- **Impacto:** un resultado con instrucciones del servidor A puede hacer que el modelo mande datos de A, o la pregunta,
  como argumentos a una herramienta de B, o invoque una herramienta de B que escriba (`readOnlyHint` es sólo una pista).
  Las lecturas internas sensibles y las propuestas sí quedan aisladas (ámbito `Internal`).
- **Estado:** confirmado en código (releído). La resistencia de un modelo real requiere ejecución: el arnés MCP sólo
  tiene modo `-Mock`.

**M12 · RD7 (AB-312) · Una espera vencida de relleno se trata como caída de Redis y repite la llamada al proveedor**
- **Dónde:** `RedisCache.IsUnavailable` acepta toda `TimeoutException` (`RedisCache.cs:36`), y `FillWaitTimeoutException`
  hereda de ella; una cancelación que no pidió quien llama también se vuelve «Redis no responde» (`:220-223`).
  `JiraClassificationOptionsCache.cs:36-48`, `ArcaCatalogFeedCache.cs:28-40` y `ArcaPointsOfSaleCache.cs:28-41` caen al
  proveedor directo; sólo `ArcaRegistryCache.cs:39-41` distingue la espera vencida.
- **Impacto:** con Jira o WSFEv1 lentos (más de 15 s), cada espera de 30 s termina en otra llamada al proveedor, y una
  fábrica cortada ya había llamado. El aviso dice «Redis did not respond» con Redis sano. Son lecturas: carga y demora,
  no datos.
- **Estado:** confirmado en código (releído). Requiere ejecución para contar llamadas: Jira falso con 20 s de demora y 5
  lecturas concurrentes desde dos hosts.

**M13 · RD8 (AB-313, AB-316) · Ninguna corrida ejecuta la simulación del provisionador**
- **Dónde:** el control de ingress (`provision-azure.sh:240-247`) sólo lo prueba
  `tests/ArquitecturaBase.ArchitectureTests/redis-deployment-script.test.sh:59-74`, que no invoca ningún workflow ni test
  .NET; `RedisDeploymentScriptTests.cs` revisa texto.
- **Estado:** confirmado en código. Si alguien quita el control, nada falla.
- **Arreglado el 13/12 (`117af310d`):** `deploy.yml` corre la simulación una vez por corrida, en la tanda «resto». Con
  el control del ingress quitado, falla con «Incompatible ingress accepted with a current template». La primera corrida
  que la trae, `49172332292`, la pasó.

**M14 · LV1 (AB-305) · Reconexiones y refrescos que multiplican el trabajo**
- Al llegar al tope de streams, el front reintenta cada 5 s fijos, sin jitter (`liveNotices.ts:424`), y cada rechazo lee
  usuario y permisos antes de comprobar el tope (`LiveNoticeService.cs:29-40`).
- Cada 15 min el stream se cierra al vencer el token (sin frame final) y la pestaña, al reconectar, invalida todas las
  consultas activas (`liveNotices.ts:132`), contra el «0 HTTP en reposo» del ADR 0043.
- Editar un rol espera, dentro del pedido del administrador, la relectura de permisos de cada usuario conectado, en serie
  (`LiveNoticeHub.cs:154-182`, llamado desde `LiveNoticeOutbox.ReleaseAsync:89`), y después todas las pestañas releen
  `/api/me`.
- **Estado:** confirmado en código (el último, releído). La latencia con muchos conectados requiere ejecución.

**M15 · MW2 (H7) · Un aviso por fila, no por contacto, multiplica las esperas de la partición compartida**
- **Dónde:** un aviso por mensaje entrante (`WhatsAppWebhookPersistence.cs:77-80`) y por envío agregado
  (`WhatsAppConversationRepository.cs:97-102`); cada aviso espera en memoria 2 s (entrada) o hasta 6 s (salida) y se
  vuelve a encolar.
- **Impacto:** los demás contactos de la misma partición esperan detrás: una respuesta de 5 envíos del asistente puede
  demorar de 24 a 30 s el primer envío de otro contacto, en lugar de ~6 s. H7 aceptó «una señal por contacto».
- **Estado:** requiere ejecución (dos contactos en la misma partición).

**Consultas y carga (EC):**

- **EC-7 · `PUT /api/forms/catalogs/{id}` carga el catálogo entero y las opciones de cada fuente**
  (`FormCatalogService.cs:190, 195-206`, `FormCatalogFieldRecorder.cs:20, 85-92`), aunque no cambie ningún campo: hasta
  10.000 + 2 × 10.000 filas por guardado. Contradice el punto 3 del ADR 0044. `CatalogFullLoadBoundaryTests` no lo ve:
  habilita al dueño `PrepareAsync` sin mirar quién lo llama, no cubre `IFormCatalogRepository.ListItemsAsync` y no cubre
  agregados SQL. Confirmado en código.
- **EC-6 · `45c077955` revirtió el criterio 3:** `RemoveDependentsAsync` vuelve a cargar hasta 10.000 opciones con
  seguimiento y las borra de a una, con dos triggers por fila (`FormCatalogRepository.cs:60-68`); el plan marca EC-6 como
  verificado. Confirmado en código.
- **EC-6 · El backfill del primer arranque no tiene cota:** `FormCatalogReferenceSql.cs:69-89` toma `LOCK TABLE … IN SHARE
  MODE` sobre 12 tablas y recorre `$.**`, dentro de la transacción del seeder (`DatabaseSeeder.cs:37-46`), sin
  `CommandTimeout` propio; si se pasa del plazo la Api no arranca, vuelve a empezar y bloquea escrituras de la imagen
  vieja. Requiere ejecución con un volumen de producción.
- **EC-5 · La memoria de la exportación no tiene tope con respuestas anchas:** cada lote trae 1.000 `ValuesJson` con sus
  referencias (`FormExportService.cs:20, 99-103`, `FormResponseReader.Export.cs:12-21`); con bloques de hasta 100
  renglones un lote puede ser toda la exportación, y `MaximumRows` se evalúa después de cargarlo. La medición de 7,66 MiB
  usó dos ítems por respuesta. Requiere ejecución.
- **EC-7 · El detalle de un catálogo es O(opciones) en cada apertura y foco, medido:** `FindDetailSummaryAsync`
  (`FormCatalogReader.DetailSummary.cs:38-160`) costó 54 ms de SQL con 1.000 opciones y 178 ms con 5.000, sin JIT (como
  Azure). Con el JIT del contenedor de pruebas la misma sentencia compila 63 funciones y tarda 3,3 s con cualquiera de los
  dos volúmenes. El front lo pide en cada apertura, en cada foco y por cada fila del selector de fuente.
- **EC-2 · `GET /api/roles` es O(roles × cuentas) y no tiene consumidor:** cuenta las cuentas de cada rol con un
  recorrido de `AspNetUsers` por rol: 9,6 ms y 58.609 filas inspeccionadas con 1.000 cuentas, 43 ms y 197.617 con 5.000
  (39 roles). Los roles paginados, que sí usa el front, recorren las cuentas dos veces por página (1,2 → 7,4 ms).
- **EC-7 · La métrica de filas se cumple agrupando:** `FormEntryCatalogBudgetTests.cs:100-109` suma `Actual Rows` del nodo
  raíz; `636c47bb9` bajó de 62 a 24 filas agregando 40 etiquetas en dos filas con `jsonb_agg … GROUP BY` sin leer menos,
  y en `GET catalog` reporta 3 filas mientras recorre 5.000 ítems. Confirmado con el test y su log. La sonda lo repite: la búsqueda y la última página de opciones devuelven ≤ 20 filas mientras PostgreSQL recorre las 15.005 opciones de los tres catálogos (10 ms con 5.000 por catálogo).
- **EC-4 · Siguen vivos los conteos muertos:** `POST …/records/filter-counts/search` (`FormResponsesController.cs:38-42` →
  `Facets.cs:31-64`, un conteo correlacionado por opción) y `GET /api/forms/definitions/facets`. El front de HEAD no los
  llama; los mantienen unas ocho clases de integración. Contradice EC-D5.
- **EC-4 · Cobertura de planes parcial:** el tablero hace EXPLAIN ANALYZE sólo de la sentencia más larga y exige
  `Actual Rows > 0` (`FormDashboardQueryTests.cs:78-96`); totales, cubetas, fechas, personas y estados no tienen chequeo
  de `Seq Scan`; `records/search` no tiene tope de comandos (por página: conteo, página, `AnyAsync` y un conteo de lo
  pendiente).
- **EC-4 · Opciones de un filtro de catálogo O(respuestas del formulario):** cada tecla y cada «Mostrar más» agrupa por
  `ItemId` todas las referencias de la pregunta (`Facets.cs:109-115`), y `BusinessFormRecordReferences` sólo tiene
  `(RecordId, FieldId, Row, ItemId)`. Probado con 72 respuestas; medido: 4,5 ms con 2.000 respuestas y 28 ms con 10.000.
- **EC-4 (front) · El tablero se recalcula en cada foco** pasados 30 s (`useFormDashboard.ts:25-33`, `gcTime: 0`): seis o
  más sentencias pesadas por foco.
- **EC-3 · La prueba de concurrencia no fija lo que promete:** `FormRecordConcurrencyTests.cs:70` sostiene
  `forms:definition:{A}`, nunca el global; si la captura volviera a tomar también `forms:definitions`, el test pasaría.
  `AdvisoryLockKeysTests.cs:52-85` sólo mira llamadas directas. El índice cubriente del resumen se prueba con SQL escrito a
  mano y `enable_seqscan = off` (`FormOverviewHttpTests.cs:236-258`), no con la consulta de EF.
- **EC-1 (front) · La resincronización del SSE invalida todas las consultas activas de golpe**, también las de
  `staleTime: Infinity`, sin jitter (`liveNotices.ts:56-75, 98-105, 130-133`).
- **EC-8 / EC-9 · Hilo de WhatsApp y envíos pendientes:** el tope de seis SQL del hilo se prueba sólo con un contacto sin
  cuenta y un texto (`WhatsAppChatTests.cs:64`); con cuenta vinculada, modo Manual, audio, documentos y Flows se suman
  lecturas. La consulta de pendientes del hilo (`WhatsAppChatReader.cs:120-122`: `ContactId AND State <> 'Accepted' ORDER BY
  RequestedAtUtc DESC, Id DESC LIMIT 50`) no tiene un índice que la acote. Medido: con 200 y 2.000 envíos aceptados de un contacto, la consulta hace `Seq Scan` de toda la tabla de envíos (200 → 2.200 filas, incluidas las de otros contactos).

### Baja

- **MW1 (AB-294):** si el COMMIT se confirmó pero la respuesta se perdió, o falla la liberación, los sobres esperan al
  próximo arranque (`UnitOfWork.cs:81-105`, `MessageOutbox.cs:75-88`). Límite documentado; reproducirlo requiere cortar
  la conexión justo después del COMMIT.
- **MW2d:** bucle latente de 0 ms en la salida: `WhatsAppOutgoingRoundService.cs:21` descarta si hubo avance y el lector
  mira sólo la cabeza del chat. **MW2b:** un paso que siempre falla se reintenta cada 30 s para siempre, con un `Error` por
  vuelta (~2.880 por día y contacto), sin llegar a la cola de errores ni a `/health`.
- **MW3 / RD4:** el test ajustado en `11b2071d7` sigue afirmando la garantía (si se quita la devolución a pendiente, falla),
  pero usa un coordinador que bloquea, distinto del real, que devuelve `null`; no cubre la ventana con Redis colgado.
- **MW5 (resto de V7):** `HelpdeskRequestReader.cs:116-123` sigue reservando antes del minuto los pedidos con
  clasificación `Requested`; un corte entre `RequestAsync` y `SubmitAsync` cierra sin clasificar al minuto. No duplica
  efectos.
- **MW6:** `HangfireStateFilters.cs:35-49` reemplaza `FailedState` por un tipo propio; un `[AutomaticRetry]` de clase o
  método dejaría de reintentar sin aviso (sin test del camino de reintentos). Opciones ligadas que nadie lee
  (`IdentityRetentionOptions.RunInBackground`, `ArcaCertificateNoticeOptions.RunInBackground`,
  `WhatsAppMessageRetentionOptions.ApplyMessageRetentionInBackground`, `AiAssistantOptions.MaintenanceIntervalMinutes`,
  `ArcaVoucherWorkerOptions.PollInterval`).
- **MW6 / ADR 0040:** al apagar un módulo se borran sus jobs, también sus retenciones; mientras siga apagado, sus datos
  personales no se purgan. Lo decide el titular.
- **MW7:** `BackgroundPollingTests` sigue en verde ante un `DelayedFor` constante, crons frecuentes,
  `Task.WaitAsync(TimeSpan)`, `SemaphoreSlim.WaitAsync(TimeSpan)`, `CancelAfter` y esperas de Polly.
- **MW4:** una acción que se resuelve dentro de la reserva no cuenta como avance y su dependiente espera 30 s
  (`FormActionProcessor.cs:44-51`): latencia, no bucle.
- **Proceso (V1):** `HelpdeskRemovalGuideTests` ahora mira también los archivos sin versionar: un archivo nuevo de otra
  sesión en el checkout compartido pone en rojo `ArchitectureTests`.
- **Redis:** pérdida silenciosa del turno con `allkeys-lru` o un reinicio sin persistencia (corta el POST en curso y lo
  deja incierto; ventana chica); ARCA más lento que la lease de relleno (dos SOAP con concurrencia sobre la misma CUIT por
  encima de 15 s); sólo `Value` es `[JsonRequired]`, así que cambiar la forma sin subir `:vN` no falla; si el DEL de
  ajustes falla, el modo de registro queda viejo hasta 300 s (aceptado en D2a); `wait_for_app` mira la app y no la
  revisión nueva; `redis-connection` se crea sólo si falta; la rotación de la clave de turnos se detecta sólo por nombre
  del secreto (`publish-azure.mjs:100-104`).
- **Etapa 1:** `DisabledModuleIntegrationTests.cs:80-81` busca `.Modules.{module}.` y no ve los tipos de la raíz del
  espacio de nombres (`HelpdeskJiraSyncJob`, `HelpdeskClosedRequestRetentionJob`, `WhatsAppWebhookOffNotice`…), así que
  la aserción sobre los jobs de Soporte no prueba nada (releído: `IsFromModule` busca el espacio de nombres con un punto al
  final); sólo se prueba la combinación con WhatsApp apagado.
- **Etapa 2:** la captura del número limitado no se exporta y el front la acepta sin una respuesta real; si la lista de
  apps viene paginada, `issues.webhook` queda en null pero `issueCode` dice `WebhookMissing`; cada comprobación hace hasta
  5 llamadas a Meta (8 s por tramo) con un límite por operador, no por instalación.
- **Etapa 3:** `AllowedHosts` puede apuntar a direcciones internas por DNS; la contraseña queda atada al destino sólo por
  la aplicación (el dato asociado del cifrado no incluye el destino); la rotación de claves no re-cifra y una clave
  retirada se informa como `AuthenticationFailed`; la imagen de `cloudflared` se fija por etiqueta y el renderizador de
  sidecars no tiene test.
- **Etapa 4:** nombres de parámetros y opciones `enum` del servidor llegan al modelo (mitigado por la aprobación y el
  sello); el rechazo por DNS al conectar no tiene test de comportamiento (`McpTransportPolicyTests.cs:35-43` sólo mira que
  exista el callback); la revalidación del permiso al invocar sólo la prueba el arnés manual; el tope de herramientas es
  `Mcp:MaxEnabledTools` de la configuración de la app, no un valor de Administración › Configuración como pedía el plan.
- **Empresa:** la cookie de sesión no lleva `__Host-` y es `SameSite=Lax`; con subdominios hermanos queda la fijación de
  sesión (la API usa bearer y cada instalación tiene su anillo de Data Protection).
- **Arnés de pruebas:** el PostgreSQL de Testcontainers (`postgres:18.3`) corre con `jit = on` y el de Azure con
  `jit = off`: una sentencia compleja puede tardar segundos sólo en compilar (el detalle de catálogo, 3,1 s de JIT), y los
  tiempos de las pruebas no representan producción. **Arreglado el 21/12 (AB-430, `1a5d14cef`):** el PostgreSQL de las
  pruebas corre con `jit = off`, como Azure.
- **Tests sensibles al plan:** `AiAssistantRetentionPlanTests.The_purge_and_the_measurement_never_read_the_history_sequentially`
  exige un índice por nombre; con los datos de otras clases de su colección PostgreSQL eligió otro (sin `Seq Scan`) y
  falló, y aislado pasa. Conviene afirmar «sin `Seq Scan` en tablas grandes» sin exigir el nombre, o darle una base propia.
- **Dev:** la Api arrancó dos veces sin revisión nueva (11/12 15:21 y 12/12 13:21 UTC) y `RestartCount` queda en 0; la
  causa (reubicación de la réplica u otra) no se ve desde las métricas.
- **Módulo apagado con trabajo pendiente (ADR 0040):** la supervivencia de un aviso durable y su ejecución al volver a
  prender el módulo están probadas para WhatsApp
  (`WhatsAppAccessPendingTests.A_due_message_survives_a_disabled_module_and_runs_when_enabled_again`). Lo que falta es
  medir el costo en reposo del `IMissingHandler` (`DisabledModuleMessageDeferral.cs:8-17` reprograma cada sobre cada
  30 s, sin límite, con el log «No known handler» de Wolverine) y cubrir los demás módulos.

**Consultas y carga (EC):**

- **EC-1:** el test de cuotas copia el LINQ en vez de llamar al repositorio y siembra fuera de la ventana; «sin Seq Scan»
  lo cumple también otro índice. El detector de SQL síncrono no ve `ToDictionary`, `ToHashSet`, `foreach` ni `Find`
  (hoy no hay usos). El índice parcial de `LoginAudits` no tiene prueba de plan.
- **EC-2:** la búsqueda de usuarios (`ILIKE '%x%'` con OR, sin trigram, más el COUNT) no está medida por encima de 5.000
  cuentas. `GET /api/roles` (con `UserCount`) no tiene consumidor en el front. `UserEditDialog` espera releer `/api/me`
  aunque no sea la propia cuenta.
- **EC-3:** índice parcial de corridas abiertas duplicado con el completo; `ListDueIdsAsync` ordena por `COALESCE`;
  comentarios y TTL desfasados (60 s en el ADR 0044, 5 min en `FormSettingsReader`); `IFormApprovalRepository.LockAsync`
  sin llamadores. En el front, `FormOverviewShell` deja montados los contadores toda la sesión: cada foco repite
  `approvals/count` y `documents/counts`. El `retry` global reintenta un `ZodError`: tres GET iguales.
- **EC-6:** cada respuesta genera de 4 a 5 filas por catálogo en una tabla con 6 índices y triggers diferidos por fila
  (`FOR KEY SHARE`); nadie midió la latencia de captura ni de importación. El test de presupuesto cuenta sólo comandos que
  mencionan «BusinessFormCatalog» y no prohíbe `SchemaJson`.
- **EC-5:** sin snapshot entre lotes (una corrección intermedia sale con el estado nuevo); un proceso muerto deja el
  temporal en `/tmp`.
- **EC-7:** `GET …/person-data/missing` se repite en cada foco y `ListAttributeUsagesAsync` recorre todas las definiciones,
  sin presupuesto ni volumen en tests. `FindDetailSummaryAsync` es O(ítems × culturas) en cada apertura del detalle.
- **EC-8:** Soporte todavía consulta cada 2 s mientras hay un pedido «sending» (transitorio de LV2, en la lista blanca);
  abrir `/soporte` hace `POST /refresh`, que toma `FOR UPDATE` sobre la fila única de `HelpdeskSyncs` aun dentro del minuto;
  el aviso `helpdesk.sync` sale en cada ronda aunque no cambie nada; el video revalida 4 a 6 SQL por rango y la cookie
  de 10 min no se renueva.
- **EC-9:** las miniaturas usan `gcTime: Infinity` dentro del alcance; el hilo se refresca también al volver el foco y
  marcar leído toma `FOR UPDATE` del contacto.
- **EC-10:** el corredor consulta cada 500 ms si se canceló un turno (dos SQL livianos por segundo y turno activo); la
  tercera lectura simultánea del consumo de Meta falla al instante por el semáforo de dos lugares.


## 3. Consultas: costo por acción y por sentencia

### 3.1. Medición con PostgreSQL y Redis reales

**Cómo se midió.** Una sonda de prueba agregada sólo a la copia (`Review/ReviewQueryProbeTests.cs`, no va al repo)
recorre los pedidos HTTP reales con `ApiFactory` (TestServer, PostgreSQL y Redis de Testcontainers) a dos volúmenes con
la misma semilla y los mismos permisos (el administrador del seed). Por cada acción:

- **Caché fría:** se vacía Redis (`FLUSHDB`) antes del primer pedido. **Caliente:** nueve pedidos más (dos en la
  exportación); se informan mediana y p95 del tiempo HTTP de esos nueve.
- **SQL:** `SqlCommandCounterInterceptor` (con los parámetros Npgsql clonados, un cambio sólo de la copia) captura cada
  comando; se agrupan por texto normalizado para ver repetidas dentro de un mismo pedido.
- **Plan:** cada `SELECT` distinto se corre aparte con `EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)` y sus parámetros
  exactos, una vez de calentamiento y cinco medidas (mediana y p95 de `Execution Time`). «Filas» son las que devuelve la
  sentencia; «inspeccionadas» suma lo que leyeron los nodos de recorrido más lo que descartaron sus filtros; «buffers» son
  páginas compartidas (aciertos más lecturas). Los planes completos quedan en `.artifacts/revision-claude-1212/probe/plans/`.
- **Alcance:** «HTTP» incluye la materialización y la serialización en .NET dentro del mismo proceso; «SQL caliente» es la
  suma de las duraciones que informa EF (red local y ejecución). Antes de medir se corre `ANALYZE`. La PC estaba cargada con
  otras sesiones: los tiempos absolutos sirven para comparar volúmenes, no como latencia de producción.

**Semillas.** A: un catálogo de 30 opciones; un formulario «ruido» con 10.000 respuestas y dos formularios medidos con
2.000 y 10.000 respuestas (cinco preguntas: dos números, una opción, una fecha y una de catálogo), todas sobre el mismo
catálogo, así que el catálogo acumula 12.000 y 22.000 respuestas. B: un catálogo con 1.000 y 5.000 opciones y dos
catálogos fuente del mismo tamaño, publicado en un formulario. C: 1.000 y 5.000 cuentas (la mitad con el rol User, una de
cada cinco inactiva). D: 2.000 y 10.000 contactos de WhatsApp y un contacto con 200 y 2.000 envíos.

Valores en milisegundos salvo indicación. «SQL» es la cantidad de sentencias por pedido (frío / caliente). «Dominante» es
la sentencia con mayor tiempo de ejecución en `EXPLAIN ANALYZE`: mediana, filas devueltas, filas inspeccionadas y páginas.
La tabla completa (87 recorridos, con p95 y todas las sentencias) está en `.artifacts/revision-claude-1212/tabla-sonda.md`.

| Recorrido | Volumen | HTTP caliente p50 / p95 | SQL | SQL caliente | Dominante: p50 · filas · inspeccionadas · páginas | Respuesta | Presupuesto vigente | Veredicto |
|---|---|---|---|---|---|---|---|---|
| Planilla, página 1 | 2.000 → 10.000 resp. | 63 / 107 → 57 / 90 | 15 / 15 | 39 → 42 | conteo: 1,2 · 1 · 2.000 · 158 → 4,5 · 1 · 10.000 · 779 | 21,7 KB | ninguno de sentencias | Constante; sólo el conteo crece con el formulario |
| Planilla, orden por un número | 2.000 → 10.000 | 63 / 73 → 124 / 137 | 15 / 15 | 48 → 106 | 13,0 · 20 · 4.020 · 8.178 → 57,1 · 20 · 20.020 · 40.819 | 21,6 KB | ninguno | Crece con el formulario (ordena todo para dar 20) |
| Planilla, filtro por opción | 2.000 → 10.000 | 54 / 61 → 81 / 100 | 15 / 15 | 42 → 67 | 4,7 · 20 · 1.354 · 2.180 → 20,9 · 20 · 6.688 · 10.827 | 21,7 KB | sin Seq Scan (`FormRecordValueIndexTests`) | Acotado al formulario |
| Planilla, «sin responder» | 2.000 → 10.000 | 48 / 53 → 69 / 77 | 10 / 10 | 37 → 60 | 6,1 · 0 · 4.000 · 8.918 → 29,1 · 0 · 20.000 · 36.765 | 1,1 KB | ninguno | Acotado al formulario por `FieldId`, pesado en páginas |
| Planilla, búsqueda de texto | 2.000 → 10.000 | 52 / 57 → 65 / 77 | 10 / 10 | 41 → 55 | 6,3 · 1 · **60.000** · 939 → 12,7 · 1 · **110.000** · 1.721 | 1,1 KB | ninguno | **Seq Scan de los valores de todos los formularios** (A4) |
| Tablero por día | 2.000 → 10.000 | 217 / 255 → 649 / 744 | 14 / 14 | **171 → 531** | 94,9 · 36 · 30.000 · 23.141 → 390,5 · 36 · 150.000 · 116.460 | 120 KB | 6 sentencias `matching` (cumple); sin Seq Scan sólo con 72 + 4.000 | **Seq Scan de las respuestas y valores de todos los formularios** (12.000 y 60.000 → 22.000 y 110.000) |
| Opciones de un filtro de catálogo | 2.000 → 10.000 | 36 / 42 → 72 / 80 | 8 / 8 | 28 → 62 | 4,5 · 20 · 4.770 · 547 → 28,0 · 20 · 20.870 · 1.500 | 1,5 KB | sin Seq Scan (72 resp.) | O(respuestas del formulario) por tecla |
| `filter-counts` (sin consumidor) | 2.000 → 10.000 | 33 / 38 → 64 / 82 | 8 / 8 | 26 → 56 | 6,9 · 3 · 4.000 · 6.477 → 39,9 · 3 · 19.999 · 32.357 | 0,3 KB | ninguno | Conteo muerto y caro (EC-D5) |
| Detalle de una respuesta | 2.000 → 10.000 | 45 / 83 → 40 / 50 | 9 / 8 | 28 → 27 | < 0,5 | 3,6 KB | ≤ 6 en otro escenario | 8 con pregunta de catálogo y origen de WhatsApp: el tope no cubre esta forma |
| Excel (todas las columnas) | 2.000 → 10.000 | 294 / 455 → 1.248 / 1.288 | 20 → 60 | 58 → 225 | 4,0 → 9,3 (lote de 1.000) | 113 KB → 550 KB | ≤ 20 SQL con 2.000 | Igual a EC-5 (20 y 60 SQL) |
| Detalle de un catálogo usado por respuestas | 12.000 → 22.000 resp. | 60 / 71 → 118 / 121 | 4 / 4 | 53 → 113 | usos: 48,2 · 2 · 12.012 · 210 → 122,5 · 2 · 22.018 · 382 | 0,9 KB | ≤ 4 SQL de catálogos | **Crece con el historial de respuestas** (A5) |
| Lista de catálogos (con ese catálogo) | 12.000 → 22.000 resp. | 64 / 76 → 126 / 144 | 6 / 6 | 58 → 119 | usos: 45,9 → 119,1 | 0,6 KB | ≤ 4 SQL de catálogos | Ídem, por cada catálogo de la página |
| Detalle de un catálogo con dos fuentes | 1.000 → 5.000 opciones | sin JIT: 66 → 184; con JIT: 3.345 → 3.129 | 6 / 6 | sin JIT: 54 → 178 | resumen: con JIT 3.426 · 2 · 9.015 (JIT 3.063 ms) → 3.439 · 2 · 50.010 | 1,9 KB | ninguno | O(opciones) en cada apertura y foco; en el contenedor de pruebas el JIT lo lleva a 3 s |
| Lista de catálogos (opciones y fuentes) | 1.000 → 5.000 | 68 / 81 → 90 / 120 | 6 / 6 | 46 → 85 | usos: 15,1 · 7 · 2.038 → 41,4 · 7 · 10.037 | 2,1 KB | ≤ 4 SQL de catálogos | Usos crecen con las referencias entre catálogos |
| Opciones de una pregunta (pág. 1, final, búsqueda) | 5.000 opciones | 27 / 31 / 41 | 8 / 8 / 7 | 18 / 23 / 35 | búsqueda: 9,8 · 1 · 15.005 · 314 | 2 KB | ≤ 50 filas devueltas | Cumple en filas; PostgreSQL recorre las 15.005 opciones de los tres catálogos |
| Guardar datos de una persona | 1.000 → 5.000 | 38 / 41 → 41 / 62 | 14 / 14 | 26 → 29 | < 0,2 | 0,3 KB | ≤ 50 filas | Lee la cuenta dos veces y toma tres locks |
| Usuarios, página 1 | 1.000 → 5.000 cuentas | 7 / 23 → 11 / 26 | 3 / 3 | 5 → 7 | conteo: 0,2 · 1.001 → 1,3 · 5.001 | 5,9 KB | página sin Seq Scan | Bien |
| Usuarios, búsqueda | 1.000 → 5.000 | 13 / 16 → 30 / 36 | 3 / 3 | 10 → 26 | 2,7 · 1 · 1.001 → 11,5 · 1 · 5.001 | 0,4 KB | ninguno | ILIKE sin trigram: lineal en cuentas |
| `GET /api/roles` (sin consumidor) | 1.000 → 5.000 | 13 / 16 → 37 / 47 | 2 / 2 | 11 → 35 | 9,6 · 39 · 58.609 · 1.484 → 43,4 · 39 · **197.617** · 6.651 | 1 KB | ninguno | **O(roles × cuentas)**: un recorrido de cuentas por rol |
| Roles paginados | 1.000 → 5.000 | 10 / 14 → 15 / 18 | 3 / 3 | 7 → 12 | 1,2 · 39 · 3.043 → 7,4 · 39 · 12.543 | 1,1 KB | ninguno | Dos recorridos de cuentas por página |
| Guardar un rol con 35 permisos | — | 27 / 208 | 6 / 8 | 16 | < 0,6 | — | ≤ 8 SQL y 0 SAVEPOINT | **Cumple** (8 y 0) |
| Datos de personas, página 1 | 1.000 → 5.000 | 14 / 18 → 15 / 21 | 4 / 4 | 8 → 12 | 0,8 · 20 · 1.001 → 3,9 · 20 · 5.001 | 2 KB | ninguno | Lineal en cuentas |
| Bandeja de WhatsApp, página 1 | 2.000 → 10.000 contactos | 20 / 159 → 22 / 33 | 4 / 4 | 10 → 12 | conteos: 1,0 · 1 · 2.001 → 3,4 · 1 · 10.002 | 6,2 KB | sin Seq Scan en la página | Dos conteos sin uso recorren todos los contactos (A2) |
| Bandeja, no leídos | 2.000 → 10.000 | 22 / 39 → 31 / 34 | 4 / 4 | 13 → 23 | 2,4 · 0 · 2.001 · 463 → 12,4 · 0 · 10.002 · 2.526 | 0,2 KB | ninguno | Lineal en contactos, por cada aviso (A2) |
| Bandeja, búsqueda | 2.000 → 10.000 | 24 / 37 → 44 / 50 | 4 / 4 | 14 → 34 | 1,5 → 9,3 (Seq Scan de contactos) | 3,5 KB | ninguno | Lineal en contactos |
| Hilo de un contacto | 200 → 2.000 envíos | 29 / 41 → 31 / 34 | 9 / 6 | 17 → 17 | pendientes: 0,1 · 0 · 200 → 0,7 · 0 · 2.200 | 0,6 KB | ≤ 6 en caliente | Cumple el tope; los pendientes recorren **toda** la tabla de envíos |
| `/api/me` | — | 8 / 11 | 2 / 2 | 4 | < 0,2 | 1,1 KB | ≤ 3 | Cumple |
| Presentación | — | 3 / 7 | 1 / 0 | 0 | — | 0,5 KB | 0 SQL con Redis caliente | Cumple: Redis la sirve |
| Menú de formularios | — | 7 / 10 | 3 / 3 | 5 | < 0,2 | — | ninguno | Bien |

**Lectura.**

- **Cantidad de sentencias:** se mantiene constante con el volumen en todos los recorridos medidos (R2): planilla 15,
  tablero 14, catálogos 4 a 6, opciones 7 u 8, usuarios 3, bandeja 4, hilo 6, `/api/me` 2. La exportación crece por lote
  de 1.000, como está diseñada, y repite exactamente los 20 y 60 SQL que registró EC-5. Nada multiplica consultas por
  fila dentro de un pedido; la única repetición es el guardado de datos de una persona (la cuenta dos veces y tres locks).
- **Consultas caras con pocas llamadas:** el tablero (531 ms de SQL con 10.000 respuestas, 390 ms en una sola
  sentencia), el detalle de un catálogo (178 ms de SQL con 5.000 opciones sin JIT), los usos de un catálogo (122 ms con
  22.000 respuestas que lo referencian, en el detalle y en cada catálogo del listado), `GET /api/roles` (43 ms y casi
  200.000 filas inspeccionadas con 5.000 cuentas y 39 roles), el orden por un número de la planilla (57 ms) y el conteo
  muerto `filter-counts` (40 ms).
- **Costo que crece con datos de otros formularios o catálogos:** las sentencias de totales, cubetas y personas del
  tablero recorren las respuestas y valores de todos los formularios (con 2.000 propias y 10.000 ajenas, ya inspeccionan
  12.000 y 60.000 filas), la búsqueda de texto de la planilla recorre todos los valores (60.000 → 110.000), y la consulta
  de envíos pendientes del hilo recorre la tabla de envíos de todos los contactos. «Respondida» y «sin responder» quedan
  acotadas al formulario porque el `FieldId` es propio de cada formulario: esa parte de EC4-1 no se confirma.
- **Consultas repetidas por acción:** no aparecen dentro de un pedido; aparecen entre pedidos, del lado del front y de
  los avisos: la bandeja de WhatsApp se vuelve a pedir por cada aviso de cualquier contacto (4 SQL, dos conteos que
  recorren todos los contactos), el tablero y el detalle de catálogo se vuelven a pedir en cada foco, y el selector de
  fuente pide el detalle completo del catálogo por cada fila.
- **Caché fría y caliente:** la presentación pasa de 1 SQL a 0 con Redis caliente; el resto de los recorridos medidos no
  depende de Redis (mismas sentencias en frío y en caliente). El primer pedido de cada recorrido paga además el arranque
  del proceso (JIT de .NET y compilación de Wolverine): 400 a 900 ms.
- **JIT de PostgreSQL:** el contenedor de pruebas (`postgres:18.3`) tiene `jit = on`, y Dev (Azure Flexible Server) tiene
  `jit = off` (leído con `az`). Con estadísticas frescas, el resumen del detalle de catálogo pasa el umbral de costo y
  compila 63 funciones: 3.063 ms de JIT sobre 3.249 ms. En producción ese costo no aparece, pero los tiempos de las
  pruebas y de esta sonda con JIT no representan Azure; el arnés debería correr con `jit = off`. Así corre desde el
  21/12 (AB-430).
- **EC-5 y EC-7, contra lo registrado:** los 20 y 60 SQL de la exportación se repiten exactamente. Las filas devueltas por
  página de opciones siguen por debajo de 50 (20 opciones), pero PostgreSQL recorre las 15.005 opciones de los tres
  catálogos para la búsqueda y la última página: la métrica de filas devueltas no mide ese trabajo.
- **Separación del tiempo:** en los recorridos de lectura, el SQL explica entre el 60 y el 95 % del tiempo HTTP caliente
  (tablero: 531 de 649 ms; detalle de catálogo sin JIT: 178 de 184 ms); el resto es materialización y serialización en
  .NET. No hubo esperas de locks en las lecturas medidas (0 sentencias `pg_advisory` fuera de las escrituras) ni llamadas
  a proveedores (todo es local). Los tamaños de respuesta van de 0,1 a 120 KB, salvo el Excel (113 y 550 KB).

**Lo que no se midió y conviene medir:** Soporte («Mis pedidos» con 10.000 a 100.000 pedidos), consumo de IA (100.000 a
2 millones de turnos), el borrado de opciones de catálogo con personas y formularios (`ListItemUsesAsync`), el backfill de
referencias con un volumen real, la exportación con respuestas anchas (bloques de 100 renglones) y el tablero con 10
veces más respuestas ajenas que propias. Los revisores dejaron la siembra propuesta para cada caso.

### 3.2. Pedidos HTTP por pantalla y acción (front `35b9a741`, leído del código)

Configuración global de TanStack Query (`src/shared/api/queryClient.ts:24-27`): `staleTime` de 30 s, `refetchOnWindowFocus`
por defecto (sí) y `retry` hasta 2 veces sólo por error de red (también reintenta un `ZodError`). Una consulta con
`staleTime: 0` se vuelve a pedir en cada montaje y en cada foco.

| Pantalla | Al montar | Al volver el foco | Por aviso SSE | Por acción | Duplicados o sobras |
|---|---|---|---|---|---|
| Chat de WhatsApp | stream SSE (uno por pestaña), `GET /chats` (3 SQL), `GET /messages` (6 o más), `PUT /read` | lista e hilo (> 30 s) | `whatsapp.chat` de cualquier contacto → lista; del contacto abierto → también hilo y sugerencia | mensaje entrante con el operador al pie: 2-3 listas, 2 hilos, 1 `PUT` | el `PUT /read` vuelve a pedir la lista; la lista cuenta todos los contactos (A2) |
| Cualquier pantalla, cada 15 min | — | — | reconexión del stream → `invalidateQueries({ type: "active" })` | — | resincronización completa por vencimiento del token (M15) |
| Soporte | `POST /refresh` (con `FOR UPDATE`), lista, detalle; `statusOnly` a los 2 s si sincroniza | lista y detalle | `helpdesk.sync` → `statusOnly`; lista y detalle si subió la revisión | clic en una fila: 1 GET | lista y detalle cada 2 s mientras haya un pedido «sending»; aviso en cada ronda aunque no cambie nada |
| Documentos recibidos | lista y contadores | detalle (`staleTime 0`) | — | abrir un documento: 1 GET por apertura | — |
| Consumo | IA y WhatsApp | IA (> 30 s); WhatsApp no | — | — | — |
| Asistente de IA | conversación, turno y turnos | — | — | turno activo cada `pollingAfterSeconds` (2 s, transitorio de LV3) | al terminar se invalidan 3 consultas |
| Usuarios | página, opciones de filtro | página | `system.permissions` → `/api/me` | editar: detalle; guardar: espera releer `/api/me` aunque no sea la propia cuenta | `GET /api/roles` con `UserCount` sin consumidor |
| Formularios › respuestas y tablero | planilla o tablero (6+ sentencias) | tablero completo (`gcTime 0`) | — | filtro de catálogo: 1 POST por tecla (300 ms) y por «Mostrar más» | — |
| Caparazón | `/api/me`, presentación, menú de formularios, contadores | contadores de aprobaciones y documentos (quedan montados toda la sesión) | `system.permissions` → `/api/me` | — | — |
| Catálogos | listado (usos de 20 catálogos) | listado | — | abrir el selector de fuente: `GET /catalogs/{fuente}` completo por fila (`staleTime 0`, `gcTime 0`) | el detalle pesado se usa para leer `kind`, `isActive` y `revision` |
| Datos de personas | página, faltantes | faltantes (`staleTime 0`) | — | — | `/person-data/missing` recorre todas las definiciones |


## 4. Veredictos

«Correcto con pendientes» quiere decir que la garantía principal está y tiene un test que la detecta, pero quedan
hallazgos de la sección 2 por cerrar. «Ajustar» quiere decir que un criterio del corte no se cumple.

### Mensajería (MW1–MW7) y V1–V11

| Corte | Jira | Veredicto | Motivo |
|---|---|---|---|
| MW1 | AB-294 · Finalizada | Correcto con pendientes | Outbox en la unidad de trabajo, descarte al revertir, dos unidades en un scope, recuperación al arrancar y mensajes sólo con ids, con tests que detectan la regresión (`MessageOutboxTests`, `MessagingBoundaryTests`). Queda el límite documentado del commit confirmado sin liberar. |
| MW2a | AB-295 · Finalizada | **Ajustar** | A1: una falla deja la respuesta de Flow sin reprogramación ni barrido. |
| MW2b | AB-295 | Correcto con pendientes | Partición por contacto, lo repetido de Meta no vuelve a avisar, sin bucle de 0 ms. Quedan M4 (H10), M15 y el reintento eterno de un paso que siempre falla. |
| MW2c | AB-295 | Correcto con pendientes | Aviso y cierre programados en la misma unidad de trabajo; si no toma turno vuelve a los 30 s. Queda M4 (`throw;` y `ExpireAsync`). |
| MW2d | AB-295 | Correcto con pendientes | Orden por chat, lo incierto no se reenvía y un apagado antes de Meta vuelve a pendiente. Quedan M4, M15 y el bucle latente. |
| MW3 | AB-296 · Finalizada | Correcto | Descarta reintentos que caen en o después del vencimiento, comparte el turno por teléfono con el chat (H5), separa apagado antes y durante el efecto, y sanea excepciones. El test de `11b2071d7` sigue afirmando la garantía; usa un coordinador distinto del real. |
| MW4 | AB-297 · En curso | Correcto con pendientes | Las cinco colas sin bucle de 0 ms, relecturas sin huérfanas y `RereadThrowIds` consecutivo, con tests. Quedan M4 (guarda global) y la latencia de 30 s de un dependiente. |
| MW5 | AB-298 · Por hacer | Correcto con pendientes | Sin riesgo de un segundo CAE ni de doble clasificación. Quedan M4 (`HelpdeskSyncRoundService`) y el resto de V7. |
| MW6 | AB-299 · Por hacer | Correcto con pendientes | CSRF del panel y vencimiento de fallidos cerrados con tests. Quedan M2 (AB-318 no alcanzó en Dev), el filtro que reemplaza `FailedState`, opciones muertas y retenciones de módulos apagados. |
| MW7 | AB-300 · Por hacer | **Ajustar (cierre operativo)** | Guardas y salud con tests, pero M1: en Dev el reposo no llega a la tarifa quieta, la CPU en reposo crece con el proceso (sigue en AB-373) y el job de Jira corría cada 2 min con logs `Information` (arreglado en `1a9b758ca`). H3 decidido en AB-300: el titular mantuvo `TypeLoadMode.Dynamic` (sólo se reabriría si alguna instalación pasara a escalar a cero). |

| V | Arreglo | Test que lo protege | Trazado |
|---|---|---|---|
| V1 | `1750f2a3` | `ModuleBoundaryTests.cs:125`, `HelpdeskRemovalGuideTests.cs:26, 55` | Completo |
| V2 | `bdaaccc9` | `FormPublicationOperationTests.cs:119` y `Round_falls_back_to_thirty_seconds…` en las cinco rondas | Completo |
| V3 | `c97a03f6`, `53e99205` | `An_unexpected_exception_never_exposes_third_party_text…` en las 8 rondas de MW4 y MW5 | **Parcial** (M4: handlers de MW2 y EC-8 sin sanear) |
| V4 | `c460303a` | `FormDocumentProposalTests.cs:180`, `FormDocumentRereadsPendingTests.cs:226, 297`, `FormDocumentRereadRoundServiceTests.cs:100` | Completo |
| V5 | `17d5de3e` | `HangfireDashboardTests.cs:165` | Completo |
| V6 | `3170af88` (+`56251bf53`) | `HangfireJobsTests.cs:104, 145`, `HelpdeskHangfireRegistrationTests.cs:14` | Completo (riesgo latente con `[AutomaticRetry]` local) |
| V7 | `8ff29d6b` | `HelpdeskDispatchesPendingTests.cs:254`, `ArcaVouchersPendingTests.cs:147` | **Parcial** (reserva antes del minuto) |
| V8 | `69c1f55f`, `75dbb827` | `AiAssistantDispatchServiceTests.CompletionSignal.cs:183, 224`, `AssistantOperationCompletionSignalTests.cs:9` | Completo |
| V9 | `f3606a50`, `75dbb827` | `BackgroundPollingTests.cs:62, 150` con controles | Completo para los cuatro bypass; quedan otros (sección 2, Baja) |
| V10 | `1a2036b0`, `e37a0d48` y anteriores | `HangfireLogSurvivalTests` (`HangfireJobsTests.cs:315`), `JobsBoundaryTests`, `WolverineHealthTests.cs:121` | Completo |
| V11 | `e37a0d48` | `WolverineHealthTests.cs:28` | **Parcial** (opciones ligadas sin uso) |

### Redis (AB-304, RD1–RD8)

Desde `11b2071d7`, lo único de caché que cambió en `src` y `tests` es el script de simulación del provisionador; los 123
integraciones verdes de ese corte siguen valiendo para el código de caché. En esta revisión pasaron otra vez, dentro de las 386 focales, `RedisCacheTests`, `RedisCacheConcurrencyTests`, `RedisFailureTests`, `CachingRegistrationTests`, las cinco clases de Ajustes, `ArcaRegistryCacheTests`, `ArcaRegistryQuotaTests`, `JiraClassificationOptionsCacheTests`, `WhatsAppDispatchCoordinatorTests` y `WhatsAppAccessProcessorTests`.

| RD | Jira | Veredicto | Motivo |
|---|---|---|---|
| RD1 | AB-306 · Por hacer | Correcto | Límites antes de la localización y 0 SQL antes del 429 (`GlobalRequestLimitsTests.cs:51`, `LocalizationTests.cs:66`). |
| RD2 | AB-307 · Por hacer | Correcto con pendientes | Tope de 64 KiB, claves versionadas, rellenos coordinados con jitter (`RedisCacheTests`, `RedisCacheConcurrencyTests`, `CacheBoundaryTests`). Queda la convivencia de revisiones con campos nuevos sin subir `:vN` y la pérdida silenciosa del turno con `allkeys-lru`. |
| RD3 | AB-308 · Por hacer | Correcto | Padrón cifrado y HMAC con clave secreta (`ArcaRegistryCacheTests`, `CacheBoundaryTests`). |
| RD4 | AB-309 · Por hacer | Correcto con pendientes | Respaldo local, cola sin bloqueo, renovación tolerante y cooldown sólo tras llamar a Meta (`WhatsAppDispatchCoordinatorTests`, `WhatsAppAccessProcessorTests`). |
| RD5 | AB-310 · Por hacer | Correcto con pendientes | Acierto sin lock WSAA y respaldo sin Redis; la promesa de un solo SOAP vale por debajo de 15 s. |
| RD6 | AB-311 · Por hacer | Correcto | Invalidación incancelable, 304 sin SQL ni Blob y ticket cifrado (`SystemSettingsReaderTests`, `BrandImageEndpointsTests`, `ArcaAccessTicket*Tests`). |
| RD7 | AB-312 · Por hacer | **Ajustar** | M12: la espera vencida se trata como caída y repite la llamada al proveedor. |
| RD8 | AB-313 · Por hacer | **Ajustar** | M3 (no aplicado en Dev), M13 (simulación sin correr) y falta evidencia en Dev. El cliente funciona con los comandos renombrados (probado). |

Sin hallazgos en: permisos y tokens (no pasan por Redis), datos por usuario en claves (ningún valor cacheado depende del
usuario; las fábricas corren sin usuario) y aislamiento por instalación (un Redis por instalación y `Caching:KeyPrefix`
obligatorio fuera de Development).

### Escalabilidad (EC-1–EC-10)

| Ticket | Veredicto | Motivo |
|---|---|---|
| EC-1 | Correcto con pendientes | Colas async, `/api/me` ≤ 3 SQL, 304 sin SQL y límites antes de la localización, con tests que detectan la regresión. La sonda lo repite: `/api/me` con 2 SQL y la presentación con 0 SQL en caliente. Flojos: el test de cuotas y la estampida de la resincronización. |
| EC-2 | Correcto con pendientes | Índices parciales, opciones de filtro en una consulta y rol con ≤ 8 comandos y 0 SAVEPOINT, verificados. La sonda lo repite: guardar un rol con 35 permisos hizo 8 SQL y 0 SAVEPOINT, y las opciones de filtro no leen `AspNetUsers`; `GET /api/roles`, sin consumidor, es O(roles × cuentas). Falta medir la búsqueda por encima de 5.000 cuentas. |
| EC-3 | Correcto con pendientes | La partición de locks y su orden son coherentes; la prueba de concurrencia y la del índice cubriente no fijan lo que dicen. |
| EC-4 | **Ajustar** | A4, medido: el tablero y la búsqueda de texto recorren las respuestas de todos los formularios; siguen los conteos muertos y los planes cubiertos en parte. Planilla, filtros por opción, «respondida» y detalle quedan acotados al formulario. |
| EC-5 | Correcto con pendientes | SQL por lote, escritor en streaming y multipart, bien. La memoria sólo está demostrada con respuestas angostas. |
| EC-6 | **Ajustar** | A5 (usos que crecen con el historial, medido: 48 → 122 ms), criterio 3 revertido y backfill sin cota. El índice transaccional y su backfill idempotente sí están. |
| EC-7 | **Ajustar** | Cumple en páginas y combos, pero el `PUT` del catálogo carga todo, el detalle es O(N) y la métrica de filas se cumple agrupando. |
| EC-8 | Correcto con pendientes | Jira fuera del pedido, `syncRevision` y video 206. Quedan el sondeo de LV2, el aviso en cada ronda y el job de 2 min en reposo (M1). |
| EC-9 | **Ajustar** | A2 (conteos en cada `GET /chats`), presupuesto del hilo trivial y pendientes sin índice. |
| LV1 (AB-305) | **Ajustar** | A2 (difusión sin agrupar ni acotar) y M14. |
| EC-10 | Correcto | Candidatas en lote, índices y caché probados; queda el sondeo de cancelación cada 500 ms. |

### Módulos por empresa

| Etapa | Veredicto | Motivo |
|---|---|---|
| Arquitectura por empresa | **Ajustar** | Imagen, migraciones, datos, Redis y anillos están separados, pero Meta, Jira y el SMTP comparten credenciales (A3) y todos pueden escribir el registry (M7). Hay nombres de clientes en el repo (M8). |
| Etapa 1 · Módulos por instalación | Correcto con pendientes | Composición, rutas, OpenAPI, permisos efectivos, `IStartupValidator`, `IMissingHandler` y front (rutas, menú, perfil, usuarios, consumo, formularios) bien. Quedan M5 (delegación con permisos ocultos), el costo en reposo del diferimiento de mensajes y el test de módulos apagados que no ve los tipos de la raíz. |
| Etapa 2 · Diagnóstico de WhatsApp | Correcto con pendientes | Permisos, límite, 503 sin detalle, token fuera de respuestas y logs, sin redirecciones ni reintentos, y el front no multiplica llamadas. Queda M6 (el webhook de otra instalación se ve «Conectado»). |
| Etapa 3 · Bases externas | Correcto con pendientes | Hoy no lee datos de negocio y AB-315 quedó cerrado con tests. M9 (redirección), M10 (sólo lectura incompleta y test que no corre) y el túnel real deben cerrarse antes del primer consumidor. La prueba con SQL Server 2022 pasó en esta revisión, pero no corre en el CI. |
| Etapa 4 · MCP | Correcto con pendientes | Transporte, sellos, permisos y aislamiento frente a datos internos sólidos y con tests. Queda M11 (encadenamiento entre servidores) y la evidencia con un servidor y un modelo reales. |

### Tickets de la revisión del 10/12 (AB-314 a AB-321)

Los ocho siguen en «Tareas por hacer» en Jira; siete tienen arreglo en `56251bf53` («avances», 67 archivos mezclados con
documentos de marketing, PDFs, workflows y roles).

| Ticket | Veredicto | Evidencia |
|---|---|---|
| AB-314 · permisos de roles con módulo apagado | Arreglado con test (desde ahora) | `RoleService.cs:239-247`; `RolePermissionsModuleLifecycleTests.cs:27` (falla sin el arreglo). Los roles que ya perdieron permisos no se recuperan; revisar `AdministrativeChanges` de las instalaciones que corrieron `36b2bd53f…898416cc0` con un módulo apagado. Abre M5. |
| AB-315 · contraseña al cambiar el destino SQL | Arreglado con test | `ExternalDatabaseConnection.cs:38-41`; `ExternalDatabaseConnectionTests.cs:69` y `ExternalDatabaseEndpointsTests.cs:98`. |
| AB-316 · ingress de Redis al reaplicar | Parcial | `provision-azure.sh:240-247` rechaza un ingress desviado; la simulación existe pero no corre (M13) y Dev no se reaplicó (M3). |
| AB-317 · clave de turnos y corte de workers | Arreglado con test, con residuo | `publish-azure.mjs:96-138` y `publish-azure.test.mjs`, que corre en el workflow; una rotación por valor bajo el mismo nombre no exige corte. |
| AB-318 · registro de recurrentes ante fallas pasajeras | **Parcial** | `HangfireRecurringJobRegistrar.cs:55-95` y `HangfireRegistrationStartupTests`; en Dev falló igual (M2). |
| AB-319 · problemas simultáneos del diagnóstico | Arreglado con test | `issues` por fila y la captura `phone-and-webhook`; queda la contradicción con `issueCode` en la lista paginada. |
| AB-320 · redirección del login de SQL Server | Abierto | Sin cambios ni test (M9). |
| AB-321 · retiro de herramientas MCP al apagar | Arreglado con test | `McpHomeShutdownTests.cs:37`, con la misma base y dos hosts. |

## 5. Qué detectarían hoy las guardas R1–R10

La propuesta de reglas (`docs/reviews/2026-12-08-antigravity-reglas-de-rendimiento.md`, AB-305 en «Tareas por hacer»)
nombra una guardia automática por regla. En HEAD existen las de cuatro reglas; las otras seis dependen de presupuestos
puestos endpoint por endpoint.

| Regla | Guardia propuesta | En HEAD | Una regresión como las de este informe, ¿la ve? |
|---|---|---|---|
| R1 · Índices para lo que crece | `QueryIndexPlanTests` | No existe. Hay `ExplainPlanAssert` en ~10 clases puntuales | No: A4, el envío pendiente del hilo (EC-9) y las opciones de filtro de catálogo no tienen plan probado |
| R2 · Consultas constantes | `ConstantQueryCountTests` | No existe. Presupuestos sueltos (`/api/me` ≤ 3, detalle ≤ 6, rol ≤ 8, hilo ≤ 6) | Parcial: `GET /chats` y `records/search` no tienen tope |
| R3 · Sin JSON ni tablas enteras | `BoundedReaderQueryTests`, `RowReadBudgetTests` | `CatalogFullLoadBoundaryTests` (sólo llamadas directas) y `FormEntryCatalogBudgetTests` (filas devueltas) | No: el `PUT` del catálogo, `ListItemUsesAsync` y los usos que crecen con el historial pasan |
| R4 · Terceros a pedido | `NoExternalCallsOnScreenReadTests` | No existe | No: el job de Jira cada 2 min en reposo no lo vería ninguna prueba |
| R5 · Desplegables de a 20 | `pickerPagination.test.ts` | No existe | No |
| R6 · Persistencia async y streams | `AsyncPersistenceAndStreamingTests` | `SynchronousPersistenceCallTests` (no ve `ToDictionary`, `ToHashSet`, `foreach`, `Find`) | Parcial |
| R7 · Lo secundario aparte | `queryDiscipline.test.ts` | No existe | No: tablero y detalle de catálogo releídos en cada foco |
| R8 · Locks por recurso y Redis acotado | `ResourceLockKeyTests`, `CachedSingletonAndConditionalGetTests` | `AdvisoryLockKeysTests` (llamadas directas), `CacheBoundaryTests`, `RedisFailureTests` | Parcial: el lock global de `ListItemUsesAsync` está permitido; M12 no |
| R9 · Sin sondeos en pantallas | `noPollingQueries.test.ts`, `LiveNoticeBoundaryTests` | `noPollingQueries.test.ts` (con lista blanca LV2–LV4) y `LiveNoticesEndpointsTests` | Sí para relojes fijos; no para tormentas de invalidación (A2) |
| R10 · Cierre sobre lo commiteado | `HelpdeskRemovalGuideTests` con `git ls-files --others` | Existe | Sí, con el efecto lateral de pintar de rojo a otras sesiones |


## 6. Evidencia: versiones, comandos y conteos

### Versiones y estado de Git

| Repo | SHA | Estado |
|---|---|---|
| Backend | `2e481fa1ccec1f4d2a66b9ae394ded27b487697a` | main, un commit adelante de origin (`docs(ia)`), 95 entradas sin commitear de otra sesión (WhatsApp, IA, permisos) |
| Front | `35b9a741ce7c2e67106f6b977118976685b6fb87` | main = origin, 18 entradas sin commitear (WhatsApp) |

Cambios posteriores a los cortes del pedido que afectan la revisión: `898416cc0` (diagnóstico de envíos limitados de
Meta), `56251bf53` («avances»: arreglos de AB-314 a AB-319 y AB-321, workflows de publicación, provisionador, marketing) y
`2e481fa1c` (sólo documentos). En el front, `30b4fa6c` (editor de personas), `fa715ff6`, `11b98c52`, `f070f662` y
`35b9a741`.

Después de la revisión entraron a `main` commits de otras sesiones: AB-10 (`PermissionReader` excluye cuentas borradas e
inactivas) y AB-323 (proveedor y modelo de IA por instalación). Ninguno toca un archivo citado en los hallazgos. El 12/12
a las 13:53 otra sesión rebasó `main` sobre `origin/main` y lo publicó: quedaron `c004e408b` y `fb8196dce` (AB-10),
`3a65982c1` (antes `2e481fa1c`), `ed95c655d` (antes `ac75c71cc`) y `a00d98d55` (antes `6d115b110`); el duplicado local
de AB-10 (`dd11bc4f6`) se descartó. Esa publicación vuelve a desplegar dev; las lecturas de Dev de esta revisión son de
la imagen `dev-48774249584-1`.

### Evidencia previa, corroborada

- **`11b2071d7`** (copia `committed-security`, un clon limpio de ese commit): build con auditoría activa sin
  advertencias, Domain 1.634 + Application 7.251 = **8.885 unitarios**, **277 de arquitectura** y **123 integraciones** de
  Redis, WhatsApp y Ajustes, todos en verde (`.artifacts/mw-redis-revision/*-commiteado.log`). El archivo
  `resultados-commiteado.txt` que menciona el pedido no existe; la evidencia está en esos logs. El intento previo de
  restaurar con auditoría (`restore-auditoria-activa.log`) falló porque faltaba el SDK 10.0.405, hoy instalado.
- **`36b2bd53f`** (copia `committed-backend`): **48 integraciones de MW4–MW7** y 59 de módulos (58 + 1 omitida, la de SQL
  Server). La prueba con SQL Server real (1 test) corrió desde el checkout principal, no desde una copia limpia.
- **`636c47bb`**: 69 integraciones de catálogos, 1.605 + 7.232 unitarios, 276 de arquitectura y las filas de EC-7.

### CI (GitHub Actions) sobre el mismo código

- **«Verificar y desplegar Azure dev», corrida `48774249584` sobre `56251bf53`, en verde:** .NET con PostgreSQL y Redis
  reales en cinco grupos, **13.621 tests** (WhatsApp 435 + 685, Formularios 431 + 704, resto 11.366) con **1 omitido**
  (`ExternalDatabaseSqlServerTests`); front **6.862 tests de Vitest** en 6 tandas; **1.576 escenas de Playwright** (2
  flaky en la tanda 3); paquete verificado y publicado en dev (revisión `gh48774249584-a2`).
- **«Publicar un paquete probado»**, corridas `48787029843` y `48787061854` del 11/12: el mismo paquete se promovió a las
  dos instalaciones de clientes (`prod-<cliente>`). Esa es la evidencia de promoción del paquete de MW7.
- `2e481fa1c` no tuvo corrida propia: se publicó rebasado, como `3a65982c1`, dentro de `a00d98d55`.

### Dev (lectura con `az`, sin cambios)

- `ca-arquitecturabase-dev`: imagen `dev-48774249584-1`, modo Single, 0,25 vCPU y 0,5 GiB, `minReplicas 1`, probes
  `/alive` (30 s), `/health` (10 s, readiness) y `/alive` (arranque). Sin `Logging__LogLevel__*`. `Modules__ExternalDatabases__Enabled`
  y `Modules__Mcp__Enabled` en `true`.
- `ca-redis-dev`: ver M3.
- Métricas y logs: ver M1 y M2.

### Mis corridas (copia limpia de `2e481fa1c`, por el carril)

| Paso | Comando (copia limpia, por el carril) | Resultado |
|---|---|---|
| Build | `dotnet build ArquitecturaBase.slnx` (restaura con la auditoría de NuGet por defecto) | 0 advertencias, 0 errores, 1 min 37 s |
| Domain.UnitTests | `dotnet test --project tests/ArquitecturaBase.Domain.UnitTests/… --no-build` | **1.641 / 1.641** |
| Application.UnitTests | `dotnet test --project tests/ArquitecturaBase.Application.UnitTests/… --no-build` | **7.251 / 7.251** |
| ArchitectureTests | `dotnet test --project tests/ArquitecturaBase.ArchitectureTests/… --no-build` | **276 / 277** en la pasada completa. La falla (`HelpdeskRemovalGuideTests.The_final_search_includes_untracked_files_that_git_does_not_ignore`) es del entorno: la copia está dentro de `.artifacts`, que el repo principal ignora, y `git ls-files` no ve el archivo que crea el test. Con un índice propio en la copia (`git init` y `git add -A`, sin commit), la clase pasó **5 / 5** (`--filter-class …HelpdeskRemovalGuideTests`). El archivo del test es idéntico al de HEAD salvo los fines de línea. |
| Integraciones focales | 67 clases de MW, módulos, Redis y consultas, con `TEST_EXTERNAL_DATABASE_SQL_SERVER=true` (lista en `.artifacts/revision-claude-1212/focal-classes.txt`) | **386 / 387** en 9 min 45 s, **0 omitidas** (corrió también la prueba con SQL Server 2022). La falla, `AiAssistantRetentionPlanTests.The_purge_and_the_measurement_never_read_the_history_sequentially`, espera un índice con nombre en el plan y PostgreSQL eligió otro con los datos de las demás clases de la misma colección; aislada pasó **2 de 2**. Es un test sensible al plan, no una regresión. |
| Sonda de consultas | `Review/ReviewQueryProbeTests` (sólo en la copia) | Primera pasada: 4 de 5 escenarios (usuarios, WhatsApp, caparazón y los tiempos de catálogos). Segunda, con un lector por acción, el `EXPLAIN` en la base del escenario y el guardado de rol en su propio escenario: **3 de 3**. 87 recorridos medidos |
| Redis con comandos renombrados | `redis:8.6` con los argumentos de `provision-azure.sh` y StackExchange.Redis 2.13.17 con las opciones de `CachingRegistration` | Conecta en 0,5 s; SET, GET, SET NX y EVAL funcionan; `CONFIG` responde «unknown command» |

Una consecuencia para el proceso: en una copia hecha con `git archive` dentro de `.artifacts` (la receta de la memoria del
proyecto), `The_final_search_finds_only_files_the_guide_tells_to_edit` pasa sin revisar nada, porque Git no le devuelve
archivos, y la otra prueba de la clase falla. Esas dos pruebas sólo valen en un checkout o en un clon.


## 7. Orden de corrección y la prueba que protege cada arreglo

El orden pone primero lo que pierde datos o cruza instalaciones, después lo que crece con el volumen o con los operadores
y por último lo operativo y de proceso. Cada arreglo lleva la prueba que tiene que fallar sin él. El estado de cada paso
al 13/12 está en «Seguimiento al 13/12», al principio del informe.

1. **Respuestas de Flow sin reprogramar (A1, MW2a).** Que la vuelta devuelva el plazo hasta la próxima respuesta que venza
   (también las que están en espera) y sumar `WhatsAppFlowRepliesStartup`. **Prueba:** integración con el lector real:
   guardar una respuesta, hacer fallar el protector una vez, verificar que `ProcessPendingAsync` devuelve `RetryDelay`,
   avanzar 30 s y comprobar que se captura; y un arranque con una respuesta pendiente que se procesa sin webhook nuevo.
   Arreglar el doble de `WhatsAppFakes.cs:179-183` para que respete el backoff.
2. **Nombres de clientes (M8).** El del plan ya salió del árbol (`687a85bd0`); falta el dato de prueba de
   `HelpdeskOptionsValidatorTests`. **Prueba:** un chequeo previo al push con una lista local fuera del repositorio (la
   lista no puede vivir en el repo público). Lo de hoy muestra por qué: entre que se detectó y se corrigió, otra
   sesión publicó el commit.
3. **Credenciales por instalación (A3) y registry (M7).** Decisión del titular: token de System User por WABA de cada
   cliente (o una app por cliente), App Secret y verify token propios, cuenta de Jira y SMTP por instalación, y dev con
   sus propias credenciales de prueba; despliegue por digest y clientes con AcrPull. **Prueba:** un test del script que
   falle si dos instalaciones reciben el mismo secreto de Meta o de Jira, y que la revisión creada use `@sha256:`.
4. **Avisos de WhatsApp y conteos de la bandeja (A2, M14).** Agrupar avisos por `(tipo, id)` en 250 a 500 ms con
   `cancelRefetch: false`; mandar la lectura sólo a quien leyó; que los estados de entrega refresquen sólo el hilo; quitar
   `CountChatsAsync` y el `COUNT` del total (o cambiarlo por `hasNext`), con su contrato y cohortes del front. **Pruebas:**
   en el front, un contador MSW de `GET /chats` ante una ráfaga de 10 avisos (≤ 1 pedido por ventana); en el back, un
   presupuesto de SQL de `GET /chats` sin agregados sobre `WhatsAppContacts` y un `ExplainPlanAssert` con 10.000
   contactos.
5. **Saneamiento global de excepciones en Wolverine (M4).** Una política o middleware único que relance sólo el tipo,
   en lugar de servicio por servicio. **Prueba:** la que proponía V3: recorrer por reflexión todos los `*Handler`, hacer
   lanzar `"secreto@ejemplo.com"` y verificar `wolverine_dead_letters.exception_message`.
6. **Tablero y búsqueda de texto (A4).** Que las sentencias `matching` del tablero entren por un índice que empiece por
   `DefinitionId` (y la fecha), y que la búsqueda de texto lleve `DefinitionId` en el `EXISTS` de valores (con un índice
   para `longText` o trigram si hace falta); que el tablero no se vuelva a pedir en cada foco. **Prueba:** `ExplainPlanAssert`
   con 2.000 respuestas propias y 20.000 de otro formulario, exigiendo que las filas inspeccionadas no crezcan con el otro
   formulario, para las seis sentencias del tablero y para la búsqueda de texto.
7. **Catálogos (A5 y EC-7).** Usos por conteos mantenidos o índice `(CatalogId, TargetKind)` sin materializar las
   referencias de respuestas; `ListItemUsesAsync` por índice `(CatalogId, ItemId)` y sin el lock global; el `PUT` del
   catálogo sin cargar el catálogo ni las fuentes cuando los campos no cambian; borrar dependientes en SQL.
   **Pruebas:** presupuesto que cuente filas inspeccionadas por PostgreSQL (no sólo las devueltas) a dos volúmenes;
   `CatalogFullLoadBoundaryTests` ampliado a llamadores indirectos y a `IFormCatalogRepository.ListItemsAsync`.
8. **Redirección de SQL Server y sólo lectura (M9, M10, AB-320).** Quitar `ApplicationIntent=ReadOnly`, fijar el
   certificado del túnel, ampliar el chequeo (roles, otras bases, servidores vinculados) y hacerlo vencer; restringir la
   salida de red de la Api. **Pruebas:** servidor TDS falso que responde con `ENVCHANGE` de enrutamiento (esperar
   `Unavailable` y cero conexiones al destino desviado); `ExternalDatabaseSqlServerTests` en el CI con la matriz de
   permisos ampliada.
9. **MCP entre servidores (M11).** Un ámbito externo por conexión o una sola invocación externa por turno. **Prueba:**
   unitario en `AiAssistantExecutionServiceTests` con dos conexiones: una llamada a B después de leer de A queda
   rechazada.
10. **Caché y proveedores (M12).** Distinguir la espera vencida de una caída en todos los cachés (como
    `ArcaRegistryCache`) y no repetir la llamada de una fábrica cortada. **Prueba:** Jira falso con 20 s de demora y cinco
    lecturas concurrentes desde dos hosts: dos llamadas o menos y sin el aviso de Redis.
11. **Redis en Dev (M3, M13).** El cliente ya funciona con los comandos renombrados (probado en esta revisión), así que no hace falta tocar `CachingRegistration`. Reaplicar el provisionador en Dev y dejar la evidencia (`INFO memory`,
    `CONFIG` desconocido, `evicted_keys`, revisión nueva sana, `/health` Healthy). **Prueba:** conectar
    `redis-deployment-script.test.sh` al workflow.
12. **Registro de Hangfire (M2).** Reintentar más allá del vencimiento del lock (o liberar el lock viejo), reflejar el
    registro incompleto en `/health` y reintentar sin reiniciar. **Prueba:** una fila vieja en `hangfire.lock` y un
    arranque que termina con todos los recurrentes.
13. **Reposo en Azure (M1, MW7).** Perfilar la curva de CPU (`dotnet-counters`, `dotnet-gcdump`) y corregir lo que se
    acumule; correr el sync de Jira sólo con tickets abiertos y actividad reciente, y bajar a `Debug` el log de las
    vueltas ociosas de los jobs; decidir H3 con el costo de arranque medido. **Prueba:** extender la prueba de reposo a
    los crons (simulando el reloj de Hangfire) y registrar la medición de 24 h en el plan.
14. **Delegación y diagnóstico (M5, M6).** Que la delegación compare también los permisos guardados de módulos apagados;
    comparar la URL efectiva del webhook con el origen propio. **Pruebas:** rol con sólo `whatsapp.read` asignado con
    WhatsApp apagado → 403; conexión con override de otro origen → «Conectado» falso.
15. **Diferimiento de módulos apagados.** **Prueba:** sobre una base aislada, publicar un aviso de un módulo distinto de
    WhatsApp, apagarlo, esperar 70 s, verificar el sobre `Scheduled`, contar las reescrituras y las líneas de log, y
    prender: el handler corre una sola vez.
16. **Guardas transversales R1–R10.** Implementar las que faltan (sección 5), empezando por `QueryIndexPlanTests` y
    `ConstantQueryCountTests` sobre los endpoints de la tabla de la sección 3, y el contador MSW por ruta en el front.
17. **Proceso.** Poner al día Jira (AB-295 a AB-300, AB-304, AB-306 a AB-313 y AB-314 a AB-321 no reflejan el código) y
    separar por ticket los commits como «avances».

