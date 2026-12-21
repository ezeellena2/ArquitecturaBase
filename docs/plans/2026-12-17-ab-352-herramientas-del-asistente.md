# AB-352 · Preguntas de negocio desde Inicio y WhatsApp

## Entrega del 17/12/2026

El motor de IA usa la conexión verificada de [Bases externas](../features/bases-externas.md#consultas-personales) y el túnel de la instalación. No requiere configurar una herramienta por tabla. Se retiró el servidor de Gestión y la provisión de DAB ([ADR 0053](../decisions/0053-sql-mcp-en-la-replica-de-la-api.md)). AB-357 se cerró el 2026-12-21 sin restringir la salida de red.

- [x] Validar una consulta de lectura con ScriptDom y comprobar el lector contra SQL Server descartable.
- [x] Habilitar corrección de la consulta y nuevas lecturas dentro del turno sobre una misma conexión verificada. Paginar el descubrimiento y entregar el texto personal sin la revisión de borradores generales.
- [x] Verificar en ambos canales la redacción directa del proveedor a partir del resultado acotado, sin frases programadas. Conservar las preguntas previas sin reenviar filas ni respuestas.
- [x] Restringir WhatsApp a la cuenta vinculada y volver a verificar permiso y conexión antes de la entrega. Ocultar el resultado en la bandeja.
- [x] Comparar con un conteo SQL directo en un host de integración con el proveedor OpenRouter y la base real en ambos contextos. Verificar repregunta sin filas, bandeja, permisos revocados, formularios y catálogos con pruebas controladas.
- [x] Validar en producción con OpenAI, la cuenta vinculada y permisos separados. El rol Admin recibió «Consultar datos de la empresa» y User conservó formularios y catálogos sin acceso a la base.
- [x] Desplegar el paquete de Dev `50163200619` en la corrida `50176614418`. El conteo directo coincidió con la respuesta de Inicio, una repregunta sin nombrar la tabla y el mensaje recibido por WhatsApp. La bandeja ocultó el resultado.

Prueba de redacción directa del 17/12/2026. Dev `50193845947` y publicación `50203439157`. Inicio y WhatsApp coincidieron con SQL en el conteo de filas, artículos distintos, filtro de depósito y saldo positivo. Al ampliar el alcance sin repetir el filtro, ambos perdieron el último criterio. Se aclaró la instrucción de seguimiento en ambos idiomas. La prueba de WhatsApp también alcanzó el cupo diario del agente, ajustado en la instalación.

Verificación del 17/12/2026. Compilación limpia, 9.466 pruebas unitarias, 296 de arquitectura y 236 integraciones seleccionadas. La suite de Dev completó los 17 trabajos. La comprobación real cubrió un conteo de registros. La precisión de otros indicadores depende de la estructura y de la interpretación de la pregunta.

## Funciones independientes de las consultas SQL

Conservar el [MCP de ArquitecturaBase](../features/mcp.md), el cliente por URL y la autorización con la cuenta de la aplicación. Pendientes independientes de la entrega de consultas:

- Validar la autorización y la lectura permitida desde Claude. Diseñar una guía de instalación por empresa, con la marca de la instalación, el ingreso y la URL completa de `/mcp/arquitecturabase`. Distinguir el enlace de la guía de la URL del servidor. Tras el ingreso mostrar sólo las herramientas permitidas.
- Mantener separados los permisos de administración, consumo por usuario y publicación. Para las conexiones personales y empresariales, probar revocación, identidad de cuenta y credenciales sin exponer secretos.
- Las lecturas entre fuentes, las acciones confirmadas y el editor de herramientas quedan fuera de esta entrega. La consulta de negocio termina su turno y no reenvía el resultado a otra herramienta.

## Trabajo pendiente del cliente MCP genérico

## 3 · Cliente común, catálogo e Inicio

### Recorrido de la persona

1. En **Conexiones MCP**, Administración pega una dirección HTTPS y elige **Cada persona usa su cuenta** o
   **Usar una cuenta de la empresa**. El nombre se puede completar con el del servidor. Puede ofrecer ambas modalidades
   para la misma dirección con autorizaciones y políticas independientes.
2. **Conectar** comprueba el servidor. Si pide OAuth, muestra el sitio al que va a entrar y abre su autorización.
   Si es público, continúa. Cuando hace falta una clave manual, **Opciones avanzadas** ofrece Bearer, encabezado
   personalizado o los datos de registro que el proveedor exige. Mostrar el motivo preciso si no se puede continuar.
3. Administración revisa el catálogo, permite consultas por permiso y canal, y prueba la conexión. Puede aprobar varias
   lecturas juntas. Ve por separado conectividad, cuenta vinculada, última comprobación y cantidad de herramientas utilizables.
4. En **Mi cuenta › Mis conexiones**, cada persona elige **Vincular**, autoriza en el proveedor y ve qué cuenta usa,
   cuándo debe reconectar y cómo desconectarla. Puede pegar una URL nueva si tiene permiso de alta. Para un destino
   todavía no autorizado, solicita aprobación sin enviar credenciales ni datos al sitio. El alta empresarial requiere
   administración y una cuenta destinada a uso compartido.
5. En Inicio pregunta «¿Qué tengo pendiente para hoy?». En su WhatsApp vinculado puede hacer la misma pregunta sin
   volver a iniciar sesión. Si falta el vínculo, recibe una indicación para abrir Mis conexiones en la app autenticada.
   Ninguna clave, código de autorización o enlace con sesión viaja en el chat.
6. «Buscá los pendientes y mostrame el detalle del más antiguo» ejercita dos lecturas sobre la misma cuenta.
   «Asigname ese pendiente» prepara una acción distinta, con resumen y confirmación antes de cambiar algo.

### Conectar por URL y mantener la sesión

- [ ] En `IT/Mcp/McpTransportPolicyTests.cs` ensayar servidor público, 401 con y sin metadatos, 403 por alcance,
  sitios con subruta, respuesta HTML, versión incompatible, SSE, timeout y redirección privada. Distinguir fallas
  de red, autenticación, catálogo y compatibilidad sin mostrar respuestas remotas crudas.
- [ ] Ampliar `Infrastructure/Transport/StreamableHttpMcpClient.cs` y `McpAddressPolicy.cs` de la misma carpeta.
  Conservar negociación de las revisiones 2025 existentes, cubrir 2025-06-18 y probar el transporte 2026-07-28
  con metadatos por solicitud y detección de revisiones anteriores. Negociar con operaciones de descubrimiento
  sin efectos. Nunca repetir una acción para averiguar la versión. Acotar DNS, conexión, tiempo, bytes y páginas.
- [ ] Implementar el descubrimiento OAuth en `Infrastructure/Transport/McpOAuthClient.cs` detrás de un puerto
  de Application. Leer el desafío del recurso y los metadatos estándar, contemplar la ruta del recurso y del emisor,
  validar emisor, recurso y destinos. Aplicar HTTPS y protección de red a **cada** URL, resolución y salto,
  incluidos metadatos, registro, token y revocación. Bloquear destinos privados y reenvío de credenciales entre sitios.
- [ ] Usar registro previo si está configurado, documento de identidad del cliente si el servidor lo admite y registro
  dinámico cuando esté anunciado y permitido. Si exige un alta manual, mostrar la dirección de retorno exacta y
  qué dato falta. No prometer conexión automática a un servidor que exige registro previo.
- [ ] En el nuevo `Application/Services/McpAuthorizationService.cs` iniciar autorización con código y PKCE S256.
  Atar el estado aleatorio de un uso y vencimiento corto a sesión, instalación, conexión, modalidad, usuario, emisor,
  recurso y retorno exacto. Validar todo al volver, pedir los alcances mínimos y canjear en backend. Probar cancelación,
  sesión cambiada, retorno adulterado, código repetido y confusión entre dos emisores. Ocultar parámetros en trazas,
  limpiar la URL de retorno y no exponer tokens en DTO, navegador, modelo o logs.
- [ ] Renovar a demanda, coordinando por vínculo entre réplicas con rotación atómica. Si se pierde una renovación
  de resultado incierto, pedir reconexión sin reutilizar el secreto anterior. Al desvincular, bloquear localmente
  aunque falle la revocación remota, informar el resultado y descartar secretos. Sin sondeos periódicos.
- [ ] En `Front/components/McpConnectionDialog.tsx`, `Front/pages/McpConnectionPage.tsx` y la nueva
  `Front/pages/MyMcpConnectionsPage.tsx`, completar el recorrido de este paso. Probar dos ventanas, volver desde
  el proveedor, vínculo vencido, falta de permiso y desconexión. El diagnóstico de un 401 debe ofrecer **Conectar**
  cuando el servidor publique OAuth.

### Herramientas de IA

- [ ] En la vista común mostrar nombre, origen, permiso, efecto, revisión e interruptores independientes **Inicio**, **WhatsApp** y **Publicar en MCP propio**. Para herramientas remotas desactivar la tercera opción. Mostrar el motivo de bloqueo. Una aprobación en un canal nunca abre otro. Reutilizar `IAssistantCapabilitySource` para herramientas locales y remotas, sin registrar dos veces un mismo origen ni permitir ciclos.
- [ ] Diferenciar ejecución local, externa de lectura, propuesta y acción. En el registro identificar cada herramienta por instalación, origen, conexión, cuenta, nombre estable y versión según corresponda. Mantener el presupuesto compartido con terminales y herramientas internas. Probar el mismo catálogo en dos órdenes y con módulos opcionales apagados.

- [x] **Parámetros compuestos (17/12/2026).** El cliente acepta objetos declarados, listas tipadas, límites numéricos y de cantidad y negocia también `2025-06-18`. Revisa los campos internos antes de invocar. El [alcance actual](../features/mcp.md) sigue siendo de lectura en Inicio con las tres autenticaciones existentes. OAuth, identidad por usuario y WhatsApp continúan pendientes.

- [ ] En `Domain/McpToolSchema.cs`, `Application/Services/McpDiscoveryPolicy.cs` y `McpToolReviewService.cs` probar
  un catálogo de 28 herramientas con dos nombres iguales en servidores distintos, una exclusiva de B, paginación,
  altas, bajas y cambios. Descubrir con la credencial del titular. Para una conexión personal sin catálogo inicial,
  el primer vínculo permite revisar solo metadatos de herramientas para la aprobación local, sin compartir resultados
  ni credenciales. Explicar esta visibilidad al vincular. Un permiso adicional de B nunca amplía lo que A puede usar.
- [ ] Conservar revisión de descripción y sello del esquema. Incluir tipo de efecto y canales.
  Marcar lo incompatible con motivo y mantener el resto disponible. Altas y cambios relevantes
  quedan sin ejecutar hasta aprobación. Revisar al vincular, a pedido y al usar. Sin descargar el catálogo en reposo.
- [ ] En `Front/components/McpTools.tsx` y `McpToolDialog.tsx` permitir buscar, filtrar y aprobar lecturas por lote con
  permiso y canales explícitos. Las indicaciones de escritura o efecto dudoso requieren confirmación previa. Una etiqueta remota
  por sí sola no demuestra que una herramienta sea segura. Preferir cuentas con alcance de solo lectura.
- [ ] Separar la cantidad habilitada del presupuesto por turno. Migrar el tope actual de cuatro a la cantidad ofrecida
  simultáneamente, respetando las 16 definiciones más el cupo independiente de consulta personal y los límites del proveedor. En
  `IA/AiAssistantCapabilityCatalogPolicy.cs` y `Application/Channels/McpAssistantCapabilitySource.cs` filtrar permisos
  primero. Permitir al modelo buscar en el catálogo aprobado por nombre y descripción y cargar otra selección
  acotada antes de leer. Sellar el conjunto autorizado por revisión y las selecciones concretas antes de usarlas.
  Los alias identifican conexión, modalidad y herramienta sin exponer el secreto. No truncar siempre a las primeras cuatro.
- [ ] Probar desde Inicio que la herramienta 28 es alcanzable por su propósito, que una oculta es inaccesible incluso
  por nombre y que quitar permiso entre oferta y ejecución bloquea la llamada. En `IA/AiAssistantExecutionService.cs`
  verificar el sello contra la sesión real. Tratar resultados como datos externos, limitar contenido y mostrar el origen.
  Verificar que la misma pregunta con A y B devuelva resultados distintos y que la empresa no sustituya a ninguno.

- [ ] Repetir las pruebas de aislamiento desde el cliente genérico con revisión cambiada, adjunto, entradas no confiables y permiso revocado.
- [ ] Repetir el ejemplo en Inicio con perfil de conversación simulado. Probar una segunda pregunta que requiere evidencia nueva, una lectura parcial y un modelo sin herramientas. Desplegar primero lectores de versiones selladas con oferta apagada y comprobar turnos antiguos antes de activar la nueva versión (I4).

**Salida.** El resultado de Inicio coincide con la consulta de referencia en SQL y, cuando exista la herramienta propia, con el editor. No se duplican consultas en un turno ni se pierde el historial anterior.

## 4 · Combinar sin transferir datos entre fuentes

- [ ] Antes de habilitar cruces, enmendar el ADR 0042 y M11. En `IT/Mcp/McpHomeShutdownTests.cs` reproducir un solo pedido de resumen local y externo con fuentes distintas. Probar también dos MCP de proveedores distintos con el mismo nombre de herramienta. Verificar una llamada por fuente y que el servidor remoto reciba solo el período pedido. Cubrir orden invertido y proveedor de una sola llamada por respuesta.
- [ ] En `IA/AiAssistantCapabilityCatalogPolicy.cs`, `IA/AiAssistantChannelPolicy.cs` y `IA/AiAssistantExecutionService.cs` crear un plan de lectura inmutable antes de entregar resultados al modelo. Sellar instalación, titular, canal, permisos, revisiones, herramientas y parámetros derivados del pedido actual. Seleccionar sin adjuntos, historial privado ni precargas sensibles. En proveedores secuenciales preparar las selecciones antes de ejecutar la primera. No basta con retirar la condición de conflicto.
- [ ] Separar cada cadena de lectura. Revalidar al invocar y antes de entregar. Una observación puede alimentar solo una continuación tipada aprobada dentro de su misma cadena. El resultado de otra fuente nunca completa argumentos de una llamada, instrucciones de sistema, URL ni acciones. La síntesis final recibe solo las proyecciones autorizadas, sin herramientas disponibles. Probar inyección desde texto, metadatos y filas, cambios de titular y datos de otra instalación.
- [ ] En `IA/AiAssistantContextPolicy.cs` conservar solo la referencia necesaria para una repregunta, con origen, revisión, titular y vencimiento. Revalidar y consultar de nuevo. No reinyectar texto externo completo. Si cambió el alcance, descartar la referencia y pedir precisión. Probar A2 y A3 con soporte de los dos idiomas y casos negativos.

### Continuaciones dentro de una fuente

- [ ] En `IA/AiAssistantExecutionService.cs` y `IA/AiAssistantContextPolicy.cs` reproducir búsqueda y detalle rechazados
  por la regla actual. Leer la nueva versión del sello antes de empezar a escribirla en un despliegue posterior.
  Un turno antiguo conserva sus restricciones. El primer acceso fija conexión, cuenta, canal y revisión para esa cadena.
- [ ] Habilitar continuación solo entre lecturas aprobadas para esa fuente. Definir en Configuración qué resultados
  estructurados pueden alimentar qué argumentos tipados, por ejemplo identificador de detalle o cursor. El servidor
  valida procedencia y límites. Texto libre remoto no habilita llamadas, destinos, permisos ni acciones. Si falta
  una continuación verificable, pedir precisión. Bloquear el traslado de resultados a otra cuenta, servidor, archivo o escritura. Las ramas independientes aprobadas de la comparación pueden ejecutarse en el mismo turno.
- [ ] Limitar pasos, páginas, bytes, tiempo y costo por turno. Detectar argumentos repetidos y cursor circular.
  Reservar margen para redactar la respuesta. Probar dos proveedores con políticas de paralelismo distintas,
  instrucciones maliciosas en una respuesta, timeout, resultado parcial y cambio de esquema. Informar qué se pudo
  comprobar sin presentar un parcial como total.

## 5 · Consultas armadas y consulta libre de respaldo (CA), 2026-12-21

> La [sección 6](#6--un-solo-asistente-que-conoce-el-negocio-ua-2026-12-21) absorbe esta: la consulta armada y la consulta de
> ejemplo pasan a ser una sola pieza, y sus etapas se ordenan ahí. Las opciones CA1 a CA5 siguen valiendo.

**Dirección aceptada el 21/12/2026.** Ticket AB-435. La fuente de lo que pasó es el comentario del 21/12 en AB-419.
- Lo principal son las consultas armadas: herramientas tipadas.
- La consulta libre queda de respaldo.
- MCP sirve para publicar.
- Code Mode queda para más adelante.

CA1 a CA5 siguen con la opción recomendada salvo que el titular elija otra. Además, «Por qué respondió esto» muestra la
consulta armada usada y sus datos, para que el operador vea el recorrido de cada respuesta.

### Por qué

El 21/12, en la instalación de un cliente con WhatsApp, la consulta libre contestó bien un conteo. En cambio, una
pregunta de estructura («¿en qué tabla se registran las facturas de venta?») cortó en el 4.º paso por el tope de 128 KiB
(AB-433). El turno arrastra todo lo anterior: el razonamiento cifrado, las llamadas y lo que devuelve el ERP
(`store:false`). Con cinco pasos, 128 KiB y 90 s, explorar un ERP de cientos de tablas no entra, y cada pregunta vuelve a
explorar desde cero.

La referencia del titular es el bot de WhatsApp de otro producto (video del 21/12):
- el modelo sólo entiende el pedido, elige una de unas pocas consultas programadas (por ejemplo, stock por depósito o
  registros de un período) y completa sus datos;
- la respuesta sale con formato fijo;
- guarda un «lugar activo», el depósito o sitio sobre el que se pregunta, y no cruza varios en una consulta;
- «Ver menú» abre formularios para cargar datos.

Contesta rápido y sin fallas, pero no sabe nada fuera de esas consultas.

El [ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md) ya diseñó las «lecturas definidas» con un uso
asistente (puntos 6 y 7), pero desde el 17/12 rige sólo para catálogos y nunca se programó. CA lo retoma para el asistente y
deja la consulta libre como respaldo.

### Cómo se sentiría

- «¿Cuánto hay del artículo A-100 en el depósito Norte?»: el asistente elige la consulta armada «Stock de un artículo por
  depósito», completa artículo y depósito y contesta en unos segundos, siempre con el mismo formato.
- «¿Y en todos los depósitos?»: si la consulta admite el depósito vacío como «todos», contesta igual; si no, va a la
  consulta libre, que avisa «Estoy buscando…» y tarda más.
- Una pregunta que ninguna consulta armada cubre pasa a la consulta libre (CA2). Si la respuesta sirve, el administrador la
  guarda desde Inicio como consulta armada (CA1) y la próxima vez ya es rápida.

### Piezas

- **Consulta armada** (`ExternalDatabaseRead` del ADR 0047, *Query Object*). Lleva:
  - la conexión y el SELECT de lectura, validado con ScriptDom como la consulta libre;
  - un nombre y «cuándo usarla», de 10 a 300 caracteres, que es lo único que ve el modelo;
  - sus datos tipados: texto, número, fecha o una elección de una lista;
  - las columnas que devuelve, su tope de filas, su permiso y su revisión con 409.

  Los datos son valores atados a parámetros del SELECT, nunca texto que se pega (punto 7 del ADR 0047).
- **Una sola herramienta para todas** (*Registry* con despacho por Id, CA3). El catálogo de las consultas que la persona
  puede usar llega como lectura precargada (nombre, cuándo usarla y sus datos) y el modelo llama a
  `externaldb.read@1(consulta, datos)`. El servidor busca la consulta, valida los datos contra su esquema, revalida
  permiso, conexión y revisión, y ejecuta. Así no rige el tope de cuatro ofertas externas por turno ni el de dieciséis
  definiciones (`AiAssistantCapabilityCatalogPolicy`).
- **Consulta libre de respaldo**, la de AB-352:
  - con su propio perfil de topes (CA5) y el aviso de espera en WhatsApp después de unos segundos;
  - al acercarse al tope, no falla: pide al modelo que conteste con lo que encontró, o compacta lo viejo;
  - lee primero el diccionario de la base (CA4) en lugar de explorar todo.
- **Diccionario de la base:** por conexión, las tablas y columnas que importan, con una línea de para qué sirve cada una.
  Arranca con las que usan las consultas armadas.

### Para decidir (la recomendada primero)

- **CA1 · Cómo se arma una consulta.**
  - **A:** desde una pregunta que salió bien en Inicio, con «Guardar como consulta armada». El administrador elige qué
    valores pasan a ser datos que completa el asistente, y le pone nombre y «cuándo usarla». Reusa el SELECT que ya
    funcionó, admite cruces entre tablas, como los que pide un ERP, y nadie escribe SQL. Es una enmienda del ADR 0047.
  - **B:** eligiendo de listas una tabla o vista, columnas y filtros, como dice el ADR 0047. Sin cruces: hace falta una
    vista en el ERP.
  - **C:** escribiendo el SELECT con parámetros. Es lo más flexible, pero alguien tiene que saber SQL y enmienda el ADR 0019.
- **CA2 · Una pregunta que ninguna consulta cubre.**
  - **A:** consulta libre con aviso de espera.
  - **B:** contesta qué consultas sabe hacer, como el producto de referencia.
  - **C:** consulta libre sólo en Inicio, y en WhatsApp B.
- **CA3 · Cómo llegan las consultas al modelo.**
  - **A:** una herramienta con el catálogo precargado, sin tope de cantidad.
  - **B:** una herramienta por consulta, como el punto 6 del ADR 0047: hasta cuatro por turno, compartidas con MCP.
- **CA4 · El diccionario.**
  - **A:** se arma solo con las tablas y columnas de las consultas guardadas, y el administrador suma notas.
  - **B:** lo escribe el administrador, tabla por tabla.
  - **C:** sin diccionario, sólo con más topes.
- **CA5 · Los topes de la consulta libre.**
  - **A:** un perfil propio para las consultas a la base, medido con AB-433 y sin tocar los demás turnos.
  - **B:** subir los topes de todos los turnos.

Quedan para después, si hacen falta: el dato por defecto de cada persona (como el «lugar activo») y un menú con lo frecuente,
que puede usar los formularios de WhatsApp que ya existen.

### Etapas

Cada etapa va con su ticket en AB-5, encadenado con «Blocks».
- **CA-E0:**
  - publicar AB-432, AB-433 y AB-434 y medir una semana con el registro por paso;
  - los tableros: la lista y el diálogo de consultas en Bases externas, y «Guardar como consulta» en Inicio, con las
    opciones de CA1;
  - el ADR 0047 enmendado en Propuesta.
- **CA-E1:** la consulta armada. La entidad, su migración, la pantalla en Bases externas y «Guardar como consulta» en Inicio.
- **CA-E2:** la herramienta en el motor, en Inicio y en WhatsApp. Se registra un despliegue antes de ofrecerse (I4).
- **CA-E3:** la consulta libre de respaldo, con el perfil de topes, el aviso de espera y la respuesta con lo encontrado en
  lugar de la falla.
- **CA-E4:** el diccionario de la base.

### Salida

En la instalación del piloto, por WhatsApp y con datos reales:
- «¿qué artículos de <rubro> hay en stock en <depósito>?» y «¿cuánto <artículo> hay en todos los depósitos?» contestan con una
  consulta armada en menos de 10 s y coinciden con un SELECT directo;
- «¿qué facturas de venta tuvo <cliente> este mes?» contesta con la consulta libre sin cortar, y se puede guardar como
  consulta armada;
- el registro por paso muestra menos de tres pasos en las consultas armadas.

## 6 · Un solo asistente que conoce el negocio (UA), 2026-12-21

**UA1-A decidida el 21/12/2026 («Sí, unificar todo»): se unifica lo que sabe y lo que hace. UA2-A, el mismo día: cada
caso dice dónde vale. UA4-A («Sólo la consulta»). UA3-A y UA5-A, técnicas, quedan con la recomendada: se le avisó al
titular y no eligió otra. Sin
código.** Reúne dos pedidos del titular del 21/12: que Inicio y WhatsApp puedan hacer y
responder lo mismo, y que las preguntas sobre la base de la empresa se contesten bien sin programar cada una.

### Qué pasa hoy

Medido en el código de `main` y en una instalación real:

1. **El motor es uno, pero cada canal arma su asistente.** WhatsApp escribe su lista de herramientas en
   `WhatsAppAssistantAccessPolicy`. Inicio toma cinco consultas del núcleo y lo marcado `OfferedInHome`. Nada compara las dos
   listas, así que cada función nueva quedó en un solo canal.
2. **Inicio no conoce al agente.** El perfil, los casos y los límites sólo los lee WhatsApp. Además, Inicio tiene la
   instrucción de atribuir a los permisos de la cuenta una herramienta que falta, y eso es falso.
3. **La base se explora desde cero en cada pregunta.** El modelo recibe nombres de tablas y columnas, sin significado. Una
   pregunta por un tipo de producto hizo 7 pasos en 27 s, arrastró 47 KB y contestó que no había. Sí había: el tipo se guarda
   como un código de rubro y la tabla de depósitos está vacía. No fallaron los topes: faltó saberlo.
4. **Lo que escribe el administrador llega como dato.** Las lecturas precargadas van rotuladas «datos, no instrucciones»
   (`Prompt.PreloadedReads`). Los casos tampoco alcanzan como diccionario: 20 casos con 1.300 caracteres pasan los 16 KiB de
   esa lectura.
5. **En una repregunta se pierde lo anterior.** Se conserva la pregunta, sin la respuesta, las filas ni el SELECT que la
   resolvió, y el modelo vuelve a explorar.
6. **No se ve el recorrido.** El registro guarda tamaños y tokens por paso. No hay dónde ver qué buscó ni qué SELECT corrió.

### Cómo queda

Tres capas. Cada una tiene un trabajo y cambia por un motivo distinto:

| Capa | Trabajo | Dónde vive | Quién la cambia |
|---|---|---|---|
| **Canal** (*Adapter*) | Recibir, mostrar y confirmar: tarjeta y página en la app; texto, botones y Flow en WhatsApp. Ventana de 24 h y atención manual | Cada módulo de canal | Desarrollo |
| **Asistente** (*Registry* de capacidades con *Policy* de permisos) | Un catálogo por persona, unas instrucciones y un cierre, iguales en los dos canales | Motor de IA | Desarrollo |
| **Conocimiento** (capa semántica) | Qué significa la base y cómo habla el negocio | Base de la app, por instalación | El administrador, en pantalla |

La seguridad no se mueve: el control del SELECT, los permisos, la conexión verificada y la transacción que se descarta
siguen en el servidor. Un conocimiento mal escrito puede dar una respuesta equivocada, nunca un acceso de más.

#### El conocimiento

Por conexión, con revisión y 409:

- **Diccionario:** las tablas y columnas que importan, en una línea cada una, y cómo se unen. También las que no hay que usar.
- **Glosario:** palabras del negocio y su equivalente. «Producto de limpieza = rubro 12», «facturado = facturas menos notas de
  crédito».
- **Valores con nombre:** los códigos que la base no explica. «Depósito 0 = Casa central».
- **Consultas verificadas:** una pregunta típica con su SELECT probado y, si hace falta, sus datos tipados. Es la consulta
  armada de CA. Si la pregunta coincide, se ejecuta tal cual con sus datos. Si no, le sirve de ejemplo al modelo para armar
  la suya, que pasa por el mismo control.

El conocimiento entra con un rótulo propio, «indicaciones del negocio», por debajo de la política fija y por encima de los
datos. Lo que devuelve la base sigue siendo un dato no confiable.

#### El recorrido de una pregunta

1. El canal entrega el mensaje, la persona y la hora.
2. El asistente arma el catálogo según los permisos de esa persona, sin mirar el canal.
3. Recibe el índice del conocimiento: nombres y «cuándo usarlo».
4. Pide el detalle de lo que sirve y ejecuta una consulta verificada, o arma un SELECT con esas indicaciones.
5. Si no hay filas, revisa los filtros contra el glosario antes de decir que no hay, y dice qué buscó.
6. El canal muestra la respuesta. El recorrido queda guardado, cifrado, para quien puede consultar esa base.

### Para decidir (la recomendada primero)

- **UA1 · Qué se unifica. Decidida: A.**
  - **A:** lo que sabe y lo que hace. Un solo catálogo y las mismas instrucciones. El canal sólo muestra y confirma. Es lo
    pedido y evita que vuelvan a separarse; hay que mover la carga conversando y el agente fuera del módulo WhatsApp.
  - **B:** sólo lo que sabe. Es más corto, pero Inicio sigue sin cargar formularios.
- **UA2 · A quién rigen los casos y los límites. Decidida: A,** con «los dos» marcado al crear un caso.
  - **A:** el perfil y el conocimiento valen en los dos canales. Los casos tienen «dónde vale»: los dos, Inicio o WhatsApp.
    Derivar, los botones y los topes de respuestas diarias quedan en WhatsApp.
  - **B:** todo igual en los dos, sin distinguir. Es más simple, pero lleva a Inicio reglas pensadas para clientes.
- **UA3 · Cómo llega el conocimiento al modelo. Queda: A.**
  - **A:** el índice siempre y el detalle a pedido. Entra aunque crezca y gasta poco; suma un paso.
  - **B:** todo en cada pregunta. Es lo más directo mientras sea chico; con decenas de consultas encarece todos los turnos.
  - **C:** búsqueda por significado con vectores. Conviene con cientos de piezas; hoy suma un servicio sin necesidad.
- **UA4 · Qué se recuerda en una repregunta sobre la base. Decidida: A.**
  - **A:** el último SELECT y sus filtros, cifrados y sólo para la misma persona. No las filas. Alcanza para «¿y en el otro
    depósito?».
  - **B:** también las filas. Contesta sin volver a consultar, pero reenvía datos comerciales al proveedor y pueden estar viejos.
  - **C:** como hoy.
- **UA5 · Cómo entran más herramientas que las dieciséis de hoy** (`MaximumDefinitions`, un tope propio). **Queda: A.**
  - **A:** las tres piezas comunes del [ADR 0034](../decisions/0034-acciones-del-asistente.md), que ya está aceptado: las
    herramientas dejan de crecer con las pantallas.
  - **B:** un primer paso elige el área y el segundo recibe sólo esas herramientas.
  - **C:** subir el tope. Es inmediato, pero encarece cada pedido y empeora la elección.

### Etapas

Cada una se puede usar sola y se mide antes de seguir. Una pantalla nueva pasa primero por su tablero, y un valor nuevo del
sello se escribe un despliegue después del que ya lo lee (I4).

- **UA-E0 · Probar sin programar.** Tres casos en WhatsApp con el mapa de la base y veinte preguntas reales con su respuesta
  correcta. Da la línea de base: cuántas contesta bien, en cuántos pasos y en qué fallan. **Si con el mapa no mejora, se
  revisa esta propuesta antes de programar.**
- **UA-E1 · Conocimiento.** Diccionario, glosario y valores con nombre, con su pantalla en Bases externas. Lo usan los dos
  canales desde el primer día. Incluye revisar los filtros antes de contestar que no hay.
- **UA-E2 · Ver y recordar.** El recorrido de la respuesta y UA4.
- **UA-E3 · Consultas verificadas.** «Guardar como consulta» desde una respuesta buena (CA1-A), la ejecución directa y los
  topes propios (CA5-A).
- **UA-E4 · Un solo catálogo.** Mismas instrucciones, perfil y casos en los dos canales. Una prueba de arquitectura exige que
  toda capacidad declare sus canales y que faltar en uno tenga motivo.
- **UA-E5 · Hacer lo mismo.** En Inicio: cargar un formulario, un comprobante o una planilla y pedir soporte. En WhatsApp:
  usuarios, roles, ayuda y conexiones MCP, con los permisos de la cuenta vinculada.

La corrección de la instrucción que culpa a la cuenta no espera a UA-E4: es un arreglo chico y aparte.

### Cómo se sabe si anda

- **Las veinte preguntas de UA-E0** se guardan en la instalación, con el SELECT que da la respuesta correcta, y se corren
  después de cada cambio del conocimiento, del modelo o del motor. En el repositorio van sólo casos ficticios.
- **Una sola calificación** corre los mismos pedidos en los dos canales y exige la misma acción.
- **Meta de UA-E1 a UA-E3**, a confirmar con la línea de base: 18 de 20 bien, ninguna cifra inventada y menos de cuatro pasos.

### Qué no se hace

- Una herramienta o una pantalla por pregunta, ni consultas de un cliente en el código.
- Un agente en la plataforma de un proveedor: no llega al túnel, a los permisos ni a los formularios.
- Aflojar el control del SELECT para que conteste más.
- UTCP o ejecución de código del modelo: hoy no resuelven ninguna de las seis causas.

### Límites de esta propuesta

- Que la tabla vacía causara la respuesta sin filas es una deducción: el SELECT de ese turno no se pudo leer.
- El modo en que otras herramientas arman sus agentes se comparó de memoria. Falta contrastarlo con un flujo real exportado.
- Los tiempos de cada etapa se estiman con el resultado de UA-E0. El ADR con estas decisiones se escribe antes de programar
  UA-E1.
