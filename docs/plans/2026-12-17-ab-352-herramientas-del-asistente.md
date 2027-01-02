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

**Dirección aceptada el 21/12/2026.** Se sigue en AB-352: AB-435 se cerró el 26/12/2026, porque la sección 6 la absorbe. El
25/12/2026 el titular dijo que no quiere preguntas fijas, así que la etapa UA-E3 se habla con él antes de programarla. La fuente de lo que pasó es el comentario del 21/12 en AB-419.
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

**Decisión del titular del 31/12/2026.** Cualquier empresa debe poder enseñarle al asistente cómo trabaja cada
área desde la configuración de su instalación. Las definiciones, los códigos y los criterios de cálculo propios
de la empresa se guardan como datos. No se escriben en el código ni en instrucciones fijas del modelo.

Al trasladar un área, identificar qué puede consultar o hacer cada persona y qué significan los datos. Reutilizar
las definiciones del módulo, sus formularios y los menús que se configuren. El asistente busca el detalle que
necesita con las herramientas autorizadas de esa instalación, según el [ADR 0059](../decisions/0059-limites-entre-canal-asistente-y-conocimiento.md).
Agregar una regla de negocio al conocimiento o una opción al menú no concede permisos.

**Prueba propuesta para UA-E1.** Con el mismo código y dos instalaciones ficticias, definir el mismo término de
dos maneras. Verificar con preguntas nuevas que cada una aplica su criterio. Cambiar sólo una definición y
comprobar que la otra instalación conserva su resultado. Si falta un criterio indispensable, pedir precisión.
Sin permiso, no consultar ni mostrar los datos.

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

**Desde el 2026-12-22 se propone [ordenar antes el motor](#primero-ordenar-el-motor-ua6-propuesta-del-2026-12-22).** Estas etapas van
después y no cambian.

Cada una se puede usar sola y se mide antes de seguir. Una pantalla nueva pasa primero por su tablero, y un valor nuevo del
sello se escribe un despliegue después del que ya lo lee (I4).

- **UA-E0 · Probar sin programar.** Tres casos en WhatsApp con el mapa de la base, sin una lista de preguntas fijas: el asistente tiene que
  entender la base y contestar cualquier cosa, y el titular no escribe ni aprueba preguntas (2026-12-26). Da la línea de base: cuántas contesta
  bien, en cuántos pasos y en qué fallan. Cómo se mide se define al empezar la etapa. **Si con el mapa no mejora, se
  revisa esta propuesta antes de programar.**
- **UA-E1 · Conocimiento.** Diccionario, glosario y valores con nombre, con su pantalla en Bases externas. Lo usan los dos
  canales desde el primer día. Incluye revisar los filtros antes de contestar que no hay.
- **UA-E2 · Ver y recordar.** El recorrido de la respuesta y UA4.
- **UA-E3 · Consultas verificadas. Se le consulta al titular antes de programarla** (2026-12-25). «Guardar como consulta» desde una respuesta buena (CA1-A), la ejecución directa y los
  topes propios (CA5-A).
- **UA-E4 · Un solo catálogo.** Mismas instrucciones, perfil y casos en los dos canales. Una prueba de arquitectura exige que
  toda capacidad declare sus canales y que faltar en uno tenga motivo.
- **UA-E5 · Hacer lo mismo.** En Inicio: cargar un formulario, un comprobante o una planilla y pedir soporte. En WhatsApp:
  usuarios, roles, ayuda y conexiones MCP, con los permisos de la cuenta vinculada.

**Lo que se juntó acá el 2026-12-26,** por decisión del titular. No cambia las etapas:

- **AB-392, pedir soporte desde Inicio,** ya es parte de UA-E5 y necesita las piezas de UA5-A. La persona revisa el pedido y lo
  confirma, y un reintento no lo manda dos veces ([Soporte](../features/soporte.md#lo-que-no-entra)).
- **AB-41, preparar el alta de una persona,** es el primer ejemplo de esas piezas: el asistente carga los datos y la pantalla de
  siempre confirma ([acciones del asistente](2026-11-19-procesos-cargados-a-mano.md#acciones-del-asistente)).
- **AB-152, varios ítems en un mensaje,** sigue con su ticket y entra después del paso 3 de [el orden](#el-orden), porque toca lo
  que ese paso ordena ([C1](2026-11-19-procesos-cargados-a-mano.md#c1-varios-ítems-de-un-solo-mensaje)).

La corrección de la instrucción que culpa a la cuenta no espera a UA-E4: es un arreglo chico y aparte.

### Cómo se sabe si anda

- **Sin preguntas fijas** (el titular, 2026-12-26). La medición de UA-E0 se repite después de cada cambio del conocimiento, del modelo o del
  motor. En el repositorio van sólo casos ficticios.
- **Una sola calificación** corre los mismos pedidos en los dos canales y exige la misma acción.
- **Meta de UA-E1 a UA-E3**, a confirmar con la línea de base: nueve de cada diez bien, ninguna cifra inventada y menos de cuatro pasos.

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

### Primero, ordenar el motor (UA6), propuesta del 2026-12-22

**Propuesta, sin confirmar y sin código.** El titular frenó los
[circuitos](2026-10-21-casos-del-asistente.md#circuitos-armados-por-el-negocio-ci-2026-12-22) para ordenar antes el motor del asistente
y de WhatsApp. UA, el orden de Casos (CO), los circuitos (CI) y el menú «Cargar datos» (IW2-B) tocan las mismas piezas y no tenían un
orden entre sí.

#### Qué se midió

Sobre una copia de `588cc1773` (Domain, Application e Infrastructure, sin migraciones: 2.495 archivos), con la regla CA1502 de .NET.
Su límite por omisión es 25 caminos por función. Lo pasan 112 funciones de 98 archivos:

| Módulo | Más de 25 | Más de 50 |
|---|---|---|
| Formularios | 51 | 10 |
| WhatsApp | 39 | 11 |
| Inteligencia artificial | 17 | 4 |
| Núcleo, MCP y Bases externas | 5 | 1 |
| ARCA y Soporte | 0 | 0 |

- **Está concentrado.** Cruzado con los cambios desde el 22/10, los siete primeros archivos son del asistente y de WhatsApp:
  `WhatsAppAssistantDispatchService` (143), `WhatsAppFlowCompiler` (171), `AiAssistantExecutionService` (120),
  `AiAssistantSubmissionPolicy` (90), `WhatsAppChatReader` (85), `WhatsAppAssistantReader` (59) y `AiAssistantContextPolicy` (74).
- **Formularios tiene más funciones pasadas,** también en las pantallas. Con el mismo límite en `oxlint`, el front tiene 151 fuera de sus
  pruebas: 96 de Formularios, 12 de WhatsApp y 7 de IA. Las dos varas no cuentan igual, así que no se comparan entre sí.
- **Una función decide todo.** `PrepareCoreAsync` y `CompleteCoreAsync` resuelven en el mismo método más de diez situaciones: el toque
  de un botón, una opción elegida, la carga conversando, un documento, una planilla, el cupo del día, la respuesta del agente, el
  formulario, la falla del motor, la sugerencia tras una captura y un mensaje nuevo que reemplaza al anterior. Cada función nueva sumó
  otra rama.
- **Dos listas a mano.** Las de Inicio y WhatsApp, ya descritas en «Qué pasa hoy». La de WhatsApp tiene, además, ocho variantes según el
  turno.
- **El asistente vive dentro de WhatsApp.** Son unas 12.300 de sus 38.100 líneas: el turno, el agente y la carga conversando.
- **Ataduras que las pruebas no ven.** WhatsApp nombra a mano 17 capacidades de Formularios en siete archivos. El despacho ya usa las
  ocho dependencias permitidas y llega a la novena, la carga conversando, por una propiedad de otra pieza (`proposals.LoadTurns`).

**Lo que está bien y no se rehace:** ningún módulo referencia a otro, casi no hay código copiado, y la salida durable, los permisos, los
cupos, el cifrado y los estados inciertos ya se revisaron el [18/12](../reviews/2026-12-18-arquitectura-conjunta-backend-frontend.md).
WhatsApp e IA tienen unas 3.450 pruebas.

#### El orden

| Paso | Qué | Termina cuando |
|---|---|---|
| 0 | **Frenar.** Nada nuevo en el asistente, sólo errores. El menú «Cargar datos» de los íconos espera | Hecho: lo de los íconos está en `main` desde el 22/12 (`6779d7f0`) |
| 1 | **Cerrar lo que quedó a medias.** CO4-B y derivar sólo si lo piden. Sin eso, publicar `10ec82cf` deja sin respuesta lo que no encaja en un caso | Una calificación real, con el visto bueno del titular |
| 2 | **Fotografiar.** Una prueba por cada situación de hoy y la guarda que impide que empeore | Toda rama de lo que se va a partir la ejecuta alguna prueba |
| 3 | **Ordenar sin cambiar lo que hace,** en los cortes de abajo | La misma medición, antes y después, y las mismas respuestas |
| 4 | **Un solo asistente que conoce el negocio:** UA-E1 a UA-E5, como están decididas. Ahí sale de WhatsApp | Lo que dice cada etapa |
| 5 | **Casos y circuitos:** CO1-E, CO2-C y CI | Lo que dice su plan |

- **UA-E0 va antes de la parte 3 del [paso 3](#pasos-2-y-3-las-tareas-aprobadas-2026-12-26),** no antes de todo el paso (el titular,
  2026-12-26). Si el mapa no mejora las respuestas, UA se revisa, y con ella M3.
- **«Cargar datos» es la primera función después del paso 3.** Tiene que entrar como una pieza más y una línea en el orden, sin otra rama
  en el despacho. Si no se puede, el orden no quedó bien.
  **Cómo lo quiere el titular (2026-12-28):** debajo de la respuesta del asistente, un botón «Ver menú» que abre el menú armado por la empresa,
  con sus formularios. Mientras no haya nada armado, el botón sale igual y el menú se ve vacío. La referencia es el menú de FieldData: una pantalla
  dentro de WhatsApp, con un ícono y un renglón por opción. Lleva tablero antes de programarse, y va después de los pasos 1, 2 y 3.
- **Cada tipo de pregunta se define una vez** (el titular, 2026-12-24). La app, el formulario de WhatsApp y la carga conversando parten de
  esa definición; cada uno agrega sólo cómo la muestra o la pide. Hoy cada canal decide aparte qué tipos admite
  (`FormConversationPolicy.Exclusion` y `WhatsAppFlowCompiler`), y por eso una lista que depende de otra anda en el formulario y no
  conversando. Hasta terminar el paso 3 no se suma ningún tipo a la carga conversando. Después entran, en este orden, las listas
  dependientes y el [pase del chat al formulario](formularios/README.md#otros-pendientes). Se comprueba con una prueba: un tipo nuevo sin
  definir en los tres lugares, o sin su exclusión explicada, falla.

#### Paso 1, las tareas aprobadas (2026-12-23)

**El titular aprobó este reparto el 2026-12-23** y lo coordina el skill `coordinar-un-plan`. Vale sobre el resto del plan si algo no
coincide. El detalle técnico de CO4-B está en [Casos del asistente](2026-10-21-casos-del-asistente.md#3-co4-b--responder-sin-caso). Se
crean 0 tablas, 0 tareas de fondo, 0 variables de entorno y 0 pantallas; como código nuevo, dos archivos y sus pruebas:
`WhatsAppAssistantCannotHelpPolicy` y, por el tope de caminos de la 1B, `WhatsAppAssistantUnsentReplyPolicy`.

**Dos publicaciones seguidas** (el titular, 2026-12-24), por
[I4](../features/inteligencia-artificial.md#motor-único-y-propuestas-por-canal--etapa-5). La primera sólo aprende a leer lo nuevo y no
cambia ninguna respuesta: lleva la tarea 1A y los textos de la 4. La segunda lleva el resto (1B, 2 y 3). Ningún commit
de la 1B en adelante se sube antes de que la primera esté publicada en todas las instalaciones.

**Con la primera publicación salen los arreglos de otra sesión** (el titular, 2026-12-24): `fd07f4f31` en el back y `5e66bf45` en el front
(AB-383, AB-384 y AB-406) van juntos, y también los que esa sesión guardó en el front encima de la tarea 4: `12839430` (AB-386, que
necesita salir con su mitad del back, `341375151`), `13fa82f6` (AB-406) y `638663f2` (AB-383 y AB-408).

**La tarea 4 sale en la primera publicación** (el titular, 2026-12-25). Se había dejado para la segunda, pero ya está en `main` de GitHub
con todo lo demás. Hasta la segunda, esos textos se adelantan a lo que hace el asistente: dicen que contesta sin caso, y todavía deriva.

**El paquete de la primera** es el de la corrida `51801131256`, en verde: back `0043cf484` y front `a7793eb2`. **Publicada el
2026-12-25 en todas las instalaciones de clientes**, con las corridas `51804331510` y `51804359154`: revisiones sanas, `/health` y la web en 200.

**Dos tareas a la vez** (el titular, 2026-12-24): una en el back y otra en el front, con las reglas del skill. La 4 ya tiene su tablero
elegido y puede empezar aunque el back siga con otra.

- [x] **1A. Leer lo nuevo** (back, **riesgo**, primera publicación).
  - Cuando un mensaje llega a esta versión, entonces se ofrecen las mismas capacidades, con las mismas instrucciones, y se contesta igual
    que en `694d0c6a0`.
  - Cuando un turno trae `whatsapp.reply@2`, entonces se lee y se cierra entero: el «no sé», el saludo y el pedido de una persona.
  - Cuando un turno trae un redactado sin caso, entonces se lee y se manda, sin derivar.
  - **Avance (partida `694d0c6a0`):** programada hasta `7e13feb39` y revisada. No cambia ninguna respuesta de hoy. Va la primera vuelta
    de arreglo, con partida `f835df576`, hecha en `96719f7f9` y `d57b7767d`:
    1. La descripción de `whatsapp.draft-reply@2` tiene que dejar nombrar en qué puede ayudar, decir que el negocio no cargó un dato en
       vez de repreguntarlo, y contestar corto un «gracias».
    2. Se registra también `whatsapp.agent@2`, sin ofrecerla: las instrucciones nuevas para la IA se empiezan a usar en la segunda
       publicación, y `agent@1` no cambia. Sin ella, mientras conviven las dos, un turno nuevo puede quedar sin respuesta.
    3. Un pedido de una persona junto con un saludo o un «no sé» deriva por el pedido.
    4. Las pruebas que faltan: dos pedidos de una persona en una respuesta, y un redactado sin caso por el motor con PostgreSQL.
  - En las versiones nuevas, un tema bloqueado con Derivar apagado contesta el «no sé» con lo que puede hacer, sin tratar el tema. Con
    Derivar permitido sigue derivando. `PersonalReads` prestado por una propiedad queda para el paso 3, por el tope de 8 dependencias.
  - **La revisión del arreglo no encontró errores.** Tuvo una segunda vuelta corta, con partida `36b9d31d8`,
    en `17c638583` y `691077d66`:
    1. `whatsapp.agent@2` tiene que decir que el pedido de una persona va solo, como ya dice `reply@2`.
    2. Una prueba con dos pedidos de una persona y un texto exacto, con Derivar apagado: sale un solo aviso, y el texto exacto.
  - **Terminada el 2026-12-24:** el revisor no encontró errores en la segunda vuelta. La corrida completa de GitHub dio en verde
    el 2026-12-25 (`51801131256`).
  - **Para el cierre:** `docs/features/inteligencia-artificial.md` todavía dice que `WhatsAppAssistantReplyPolicy` compara la versión exacta,
    y a `docs/features/whatsapp.md` le falta nombrar `whatsapp.agent@2` entre lo que se lee y no se ofrece.
- [x] **1B. Contestar sin caso** (back, **riesgo**: manda mensajes reales).
  - Cuando el mensaje no encaja en ningún caso, entonces contesta con la información del negocio o dice que no sabe y qué sabe hacer.
  - Cuando la IA no puede redactar, entonces sale el texto fijo con la misma lista. Vale también si Límites apagó «Responder con la
    información del negocio».
  - Cuando es un saludo sin caso, entonces saluda y cuenta en qué puede ayudar (el titular, 2026-12-24).
  - Cuando es un «gracias» sin caso, entonces contesta corto, sin ofrecer nada y nunca con «no sé»; si la IA no puede redactar, queda
    sin respuesta, como hoy (el titular, 2026-12-24).
  - Cuando una respuesta no pasa los controles, entonces pide más detalle y no deriva. Ese pedido cuenta contra el tope del día, también
    con un formulario mezclado.
  - Cuando una consulta de datos no se puede entregar, entonces deriva, como antes.
  - Cuando una respuesta trae dos «no sé», entonces sale un solo mensaje.
  - Cuando encaja un caso «No responder», entonces sigue en silencio. Si el mensaje trae además algo que el asistente sabe hacer (una
    pregunta del negocio, otro caso, un dato, un formulario, un pedido a Soporte o de una persona), hace eso como si hubiera venido solo.
    Si lo que queda es un saludo, un «gracias» o algo que no sabe, no contesta nada (el titular, 2026-12-25). Se prueba con cada uno,
    también con «¡Felices fiestas! Quiero cargar un formulario».
  - Cuando el pedido de una persona llega junto con otra acción que no pasa los controles, entonces vale el pedido: deriva, o avisa que
    no puede si Derivar está apagado (lo marcó la revisión de la 1A).
  - Cuando un caso encajó y sale un texto fijo en su lugar, como pedir más detalle, entonces Probar y el chat no dicen «Ninguno encajó».
    Hoy `WhatsAppAssistantReplyPolicy.Recovery` guarda esos textos siempre como sin caso (lo encontró la tarea 4).
  - Cuando Derivar está apagado y llega «¿A qué hora abren? Y pasame con una persona», entonces contesta las dos cosas: el horario y que
    no puede derivar (el titular, 2026-12-25). Cambian los textos de `agent@2` y `reply@2`, y sus huellas. Con un formulario mezclado
    sigue yendo sólo el pedido.
  - **Tope:** `WhatsAppAssistantReplyPolicy.PrepareAsync` ya está en 25 caminos, el límite de CA1502, y la 1B no puede pasarlo. Lo que sume
    va en una pieza con nombre propio, sin excepción ni supresión, y el informe dice en cuántos caminos quedó.
  - **Por comprobar:** una pregunta junto con un tema bloqueado, o con un caso que deriva, hoy deriva porque la mezcla se rechaza. Con la
    1B pediría más detalle, sin el dato ni la derivación. `agent@2` no dice que esas derivaciones van solas; `reply@2`, sí.
  - `docs/deploy/produccion-por-cliente.md` y `docs/sitio/despliegue/asistente-whatsapp.mdx` cuentan el recorrido nuevo.
  - Cuando el asistente dice en qué puede ayudar, en el «no sé» o en el saludo, y en ese chat está la función para pedir Soporte, entonces
    la lista suma «Contar un problema con la app o pedir una mejora», igual en el texto fijo y en lo que redacta la IA. Si la función no
    está, no lo nombra, aunque exista el caso de Soporte: la IA ve el caso sin que la persona tenga permiso. Se prueban los dos, quien
    puede y quien no (el titular, 2026-12-25).
  - **Avance:** programada el 2026-12-25 en `50aec3b5c`, `7cb381f8c` y `0c817ad50`, con partida `05c100788`, y revisada. `PrepareAsync`
    quedó en 22 caminos, medido también por el revisor. Va la primera vuelta de arreglo, con partida `550c80efa`:
    1. Una consulta de datos junto con otra cosa: el motor la acepta sólo sola, y las instrucciones pedían mandar las dos. Va una sola:
       primero lo que deriva, después el pedido a Soporte o el formulario, y si no, el dato. Con Derivar apagado, el dato gana al aviso
       de que no puede derivar (el titular lo confirmó, 2026-12-25).
    2. Un caso «No responder» junto con un redactado sin caso pedía más detalle en vez de callar. Vale la regla de arriba.
    3. Dos «no sé» redactados salían como dos mensajes: van en uno solo.
    4. Con Derivar apagado, un pedido a Soporte junto con otra cosa se perdía: va el pedido a Soporte (el titular lo confirmó).
    5. Soporte en la lista, las dos pruebas que faltan de «Ninguno encajó» y la frase del perfil sin calificar, que ya no es cierta
       ([ADR 0046](../decisions/0046-proveedor-y-modelo-elegidos-por-cada-instalacion.md)).
  - **Vuelta 1 hecha** el 2026-12-25 en `abebca150` y `4f67a8543`, y revisada. Lo que sólo depende de que la IA siga las
    instrucciones se mira en el examen real: callar un «no sé» redactado junto con «No responder», juntar dos «no sé» y mandar sola la
    consulta de datos.
  - **Vuelta 2, la última,** con partida `6c6627aae`. La revisión encontró un error, en las instrucciones a la IA:
    1. Cargar un archivo, armar o importar un formulario o un catálogo, y pedir un formulario que falta van solos, como el formulario y la
       consulta de datos. Las instrucciones pedían mandarlos junto con otra respuesta, y el servidor rechaza esa mezcla: salía «¿Me contás
       un poco más?», y un documento podía quedar registrado sin que nadie avisara. Se suma un caso al examen (tarea 3).
    2. Los botones de documentos y de planillas llevan su prueba cuando la propuesta no es la primera.
    3. Un saludo fijo junto con otra cosa no la hace perder: «Hola, quiero cargar un formulario» manda el formulario. Un «gracias» sin
       respuesta tampoco hace pedir más detalle.
    4. Se aclara una frase sobre los temas bloqueados y se corrigen dos comentarios sobre el perfil calificado.
  - **Terminada el 2026-12-25:** la vuelta 2 está en `9365d72ed`, `c4bc138b2` y `44e34bfb1`, y el revisor no encontró errores. Falta la
    corrida completa de GitHub, al subir, y el examen real.
- [x] **2. Derivar sólo si lo piden** (back, **riesgo**).
  - Cuando falta un dato, entonces lo dice y no deriva: se va el motivo `unknown`.
  - Cuando piden una persona, entonces deriva aunque no haya un caso para eso, si Límites lo permite.
  - Cuando Derivar está apagado y piden una persona, entonces avisa que no puede y sigue atendiendo.
  - **Avance:** la 1A y la 1B ya sacaron `unknown` de la versión 2 y sumaron el pedido de una persona. Queda comprobar los tres criterios en
    todo el recorrido y sacar los restos, con partida `44e34bfb1`: la descripción de Soporte, que pide mezclar aunque Derivar esté apagado, y
    las menciones a un perfil calificado.
  - Cuando llega un documento o una planilla y la conversación pasa a una persona, entonces queda en «Documentos recibidos» para que el equipo
    lo revise desde el principio, sin plazo de respuesta (`ReplyExpiresAtUtc` vacío), aunque el archivo no venga primero en la respuesta (el
    titular, 2026-12-25: en el chat se ve sólo el nombre del archivo, y en Manual el asistente no procesa lo que reenvían).
  - Cuando llega junto con otra cosa y no pasa a una persona, entonces no se registra. Se prueban los dos, el archivo sin mensaje y el que se
    manda dos veces. Si deja de ser un cambio chico, se frena y se le cuenta al titular.
  - **Programada** el 2026-12-25 en `030947b9a`, `b06925f21`, `4262f4e27`, `948a04257`, `03d315b57` y `945bc7828`; va la revisión. Los
    casos en que el archivo todavía no queda guardado no se tocan acá: están abajo, para después de la segunda publicación.
  - **Revisada** el 2026-12-25: siete criterios bien y el del archivo a medias. Va la primera vuelta de arreglo, con partida `57fb1f125`:
    1. «Documentos recibidos» dice que venció sin que la persona lo confirmara, y a la persona no se le pidió nada: el archivo que queda
       para el equipo se guarda con otro detalle.
    2. Se guardaba el documento de quien no podía cargar archivos en ese turno.
    3. Las pruebas que faltan: esas dos, y el pedido que deja de valer antes de guardar.
    4. El archivo repetido que sólo quedó para el equipo dice «ya me llegó», no «ya se cargó», y si no se pudo guardar queda un registro.
  - **Terminada el 2026-12-26:** el arreglo está en `c5aeb0ee3`, `7878257b5` y `63711a80d`, y el revisor no encontró errores. Falta la
    corrida completa de GitHub, al subir, y el examen real.
  - **Para el cierre:** contar lo del archivo en `docs/features/whatsapp-servicios.md`, y cambiar el texto del comprobante repetido que cita
    `docs/features/whatsapp.md` (línea 481).
- [x] **3. Casos de calificación** (back, `harnesses/assistant-qualification`). Partida `63711a80d`.
  - Cuando corre `--self-test`, entonces los cuatro `agent-unknown-*` y los dos `agent-off-topic-*` esperan una respuesta.
  - Cuando corre `--self-test`, entonces también están una pregunta del negocio sin caso y el pedido de una persona sin caso.
  - Cuando se arma el examen, entonces incluye «No responder» junto con cada cosa que el asistente sabe hacer y junto con lo que calla, dos
    preguntas que no sabe, un dato junto con otra cosa, un archivo o el armado de un formulario junto con una
    pregunta, «La app falla. ¿Y cuánto vendimos?» con Derivar apagado, y Soporte en la lista con quien puede pedirlo y con quien no.
  - **Terminada el 2026-12-26** en `8ce1af622` y `0e39c1178`: `channel-agent` pasa de 32 a 72 casos, y cada turno lo arma el despacho de la
    app. Pasan los 342 controles sin red. Va la revisión final del back y el front juntos, sobre `0e39c1178` y `a2f241b2`.
  - **Revisión final, 2026-12-26:** el back y el front juntos, sin errores en el comportamiento de la app. La guía del arnés pasaba el tope de
    tamaño y daba rojo en GitHub: ya está en `d8521df72`. El control del examen rechaza algunos «no sé» correctos: va su arreglo, con partida
    `4cd62f18e`, antes del examen real.
  - **Arreglo del examen, vuelta 1,** en `843d57e63`, y revisada: quedan diez errores en la herramienta de prueba, ninguno en la app. Rechaza
    respuestas buenas, acepta malas y no deja leer lo que contestó la IA. Va la vuelta 2, la última, con partida `843d57e63`. Después del examen,
    un agente lee también las respuestas aprobadas.
  - **El examen no se corta por una respuesta mala** (el titular, 2026-12-26; va en la vuelta 2). En `channel-agent` y `channel-support`, si una
    respuesta no pasa un control, guarda la pregunta, la respuesta y el control, sigue con el caso siguiente y al final lista los fallados y
    termina en rojo. Si falla la lectura del audio o de la foto de un caso de Soporte, cuenta como fallado y sigue. Se corta sólo si falla
    la conexión con la IA, si el caso no se pudo preparar o si se acaba el tiempo.
  - **Vuelta 2 hecha** el 2026-12-26 en `43fe1aa4e`, `018da1e02` y `5569277cf`: 362 controles sin red en verde. Va su revisión, antes de gastar.
  - **Vuelta 2, revisada** el 2026-12-26: los diez errores están corregidos y queda uno, de la herramienta: si la IA se niega a contestar, la
    corrida se corta como si fallara la conexión. El titular aprobó un arreglo más, sin otra revisión completa, con partida `ed3bd5529`.
    Hecho en `7637ab589`. Examen real con OpenRouter, corrida 1 (quedan 2): 70 de 72. Los dos fallados son uno,
    del asistente: con «¡Felices fiestas! Quiero cargar un formulario» y cuatro formularios, calla. Además, en diez respuestas no dice todo en qué
    puede ayudar. Se le consulta al titular antes de corregir las instrucciones.
  - **Los errores que sean sólo de la herramienta del examen** se arreglan con sus pruebas y se sigue sin preguntarle (el titular, 2026-12-26).
    Los del asistente, y gastar más corridas que las aprobadas, se le consultan.
  - **AB-87 (front),** de otro chat, llegó después de la revisión final y ya está en `main`, en `cd0b34b7`: sale en esta publicación. Va su
    revisión, a la vez que la del examen.
  - **AB-87, revisada** el 2026-12-26: dos errores chicos con el dedo. La zona de la flecha de volver tapa 3 px de un botón que bajó de renglón, y
    una tabla se desplaza 1 px. Va su arreglo, con partida `cd0b34b7`. En las filas altas la zona queda como está y se corrige el texto.
    **Arreglada** en `6abfb84e` y `afc439c5`: la zona de los íconos de fila queda en 35 px de alto. Falta la suite visual entera, en GitHub.
  - **El examen real, aprobado por el titular el 2026-12-26,** para cuando la revisión final termine sin errores, con hasta dos repeticiones
    por grupo. Las instalaciones de clientes usan modelos distintos, así que se corre con los dos y se informa cada uno por separado:
    1. `channel-agent` (72) con la conexión ya guardada en la app local, OpenRouter con `openai/gpt-6.1-terra`, y `--pause-seconds 30`:
       OpenRouter corta a los 20 pedidos por minuto.
    2. Después se levanta la app y el titular carga OpenAI con `gpt-6.1-sol`. Con ésa van `channel-support` (14), que sólo anda con OpenAI,
       y otra vez `channel-agent` (72).
    Nada se sube ni se publica sin su «sí».
  - **Arreglo de las instrucciones del asistente, aprobado por el titular el 2026-12-27.** Partida `c83db5a2f`. Sólo textos de la versión 2:
    1. Cuando alguien pide cargar un formulario y no dice cuál, con o sin saludo, entonces pregunta cuál: con dos o tres que encajen, con la
       herramienta de hoy; con cuatro o más, los nombra, y si no entran todos, los que entren.
    2. Cuando va a decir en qué puede ayudar, entonces antes lee la información del negocio, y no la ofrece si está vacía.
    3. Cuando dice en qué puede ayudar, entonces va un renglón por cosa, como el texto fijo «Te puedo ayudar con:».

    El examen controla las tres, también en los casos de precio y estacionamiento, y suma «Quiero cargar un formulario» sin saludo, en los dos
    idiomas.
    **Hecho el 2026-12-27** en `698792e4c` (instrucciones) y `210df2be7` (examen, 74 casos). Se suma un saludo sin caso en los dos idiomas, que
    faltaba para controlar la lista: quedan 76, en `98e404c48`.
    **Corrida 2 con OpenRouter, en verde el 2026-12-27:** 76 de 76 casos y 1214 de 1214 controles, sin cortes. Queda una corrida sin usar. Para
    después: la lista repite «Formulario para completar:» en cada renglón (alcanza un título y debajo los nombres), y con un largo máximo de 400
    caracteres entran unos cinco formularios.
    **El titular cargó OpenAI con `gpt-6.1-sol`.** Van `channel-support` (14) y `channel-agent` (76), desde el 2026-12-28 a la mañana.
    **En verde el 2026-12-28, sin cortes:** `channel-support`, 14 de 14 casos y 218 de 218 controles; `channel-agent`, 76 de 76 y 1214 de 1214.
    Quedan dos corridas de cada uno. Con los dos modelos en verde, se subieron los dos
    repos: back `0406e52bb` y front `afc439c5`, corrida de GitHub `52281197973`. Falló una prueba que cuenta
    las rutas de formularios, por las que retiró AB-414, y se corrigió en `c3ca5d66c`. **El paquete de la segunda es el de la corrida
    `52285885063`, en verde** (back `c3ca5d66c`, front `afc439c5`). **Publicada el 2026-12-28 en todas las instalaciones de
    clientes**, con las corridas `52289548388` y `52289553755`: revisiones sanas, `/health` y la web en 200. Desde acá no se vuelve más atrás que la
    primera (`0043cf484`).
    **Prueba a mano:** el 2026-12-28, al «¡Hola!» el asistente saludó y dijo en qué puede ayudar, un renglón por cosa, con la
    información del negocio; a una pregunta que no sabe, lo dijo y mostró la lista; y a quien pidió una persona, con Derivar apagado, le
    dijo que no puede pasarlo; y a «¿Abren los sábados?», el horario cargado. Los íconos de fila y la flecha de
    volver (AB-87) responden bien desde el celular. La invitación por WhatsApp (AB-92)
    muestra el número completo antes de mandar, y un número que ya tiene cuenta se rechaza. **Prueba a mano terminada el 2026-12-28.** Del paso 1
    no falta nada. Para después, sin frenar:
    - **los botones de arriba del editor de un formulario, en el celular** (el titular, 2026-12-28): quedan en dos renglones desparejos, con
      «Guardar borrador» cortado contra el borde derecho y «Borrador» suelto arriba. Hay que ordenarlos y mirar si pasa en otras pantallas con
      el mismo encabezado. Es del front y lleva tablero antes;
    - **sin formularios para ofrecer, a «Quiero cargar un formulario» contesta «¿Qué formulario querés cargar?»** (la prueba a mano). La instrucción
      (`WhichForm`) cubre uno, dos o tres, y cuatro o más, pero no ninguno. Tiene que decir que no hay formularios para cargar desde ahí, sin dejar
      de anotar el que falta si la persona lo nombra;
    - la descripción de un pedido a Soporte dice «La persona indica que…» a la misma persona que lo confirma (`HelpdeskAssistantCapabilitySource`);
    - una respuesta de datos nombra «la base» y «la consulta», que la persona no sabe qué son;
    - a «¿A qué hora abren?» a veces contesta sólo el horario de hoy;
    - a «Necesito hacer un pedido al soporte» a veces pregunta qué pasó, sin saber si es un problema o una mejora.
  - **Lo que sigue, aprobado el mismo día.** Vale sobre lo de arriba:
    - Se repite el examen con OpenRouter (quedan 2 corridas). Si falla por estos mismos textos, se corrigen y se usa la que queda, sin
      preguntarle.
    - Después se le avisa que cargue la clave de OpenAI. Hasta ese aviso no toca esa pantalla, porque el examen lee la conexión en cada pregunta.
    - **Si los dos exámenes dan bien, se suben los dos repos y se lanza la publicación en las dos instalaciones,** sin otro «sí». La aprueba él
      en GitHub.
    - Apenas GitHub da verde sigue T4, sin esperar esa aprobación.
  - **Para el cierre:** las guías para quitar Soporte y las bases externas nombran los casos nuevos y `Modules/ExternalDatabases` del arnés.
- [x] **4. Textos de la pantalla Asistente** (front). Para el «no sé» en Probar, el titular eligió NS1-A (2026-12-24), en la página
  «Probar» del lienzo [Asistente · ordenar los casos](https://claude.ai/artifact/2fc81XvqQ9sw6eYxhsvyNu).
  - Cuando una acción sale sin un caso (`caseSource: "Fallback"`), entonces el renglón «Caso» de Probar dice «Ninguno encajó», en vez de
    esconderse, y si es una respuesta el rótulo dice «Responder». Una derivación sin caso sigue sin ese renglón: ya dice su motivo.
  - Cuando esa respuesta se mira en el chat, en «Por qué respondió esto» o en la sugerencia al operador, entonces se lee igual.
  - Cuando se abre la ayuda de Casos y la de Límites, entonces ya no dicen «no responde» ni «si no sabe, deriva».
  - Cuando el motivo es el pedido de una persona, entonces se lee «Pidió hablar con una persona»; `unknown` se conserva para el historial.
  - **Terminada el 2026-12-24** en `a7793eb2` (front). Sale en la primera publicación.
  - **Para el cierre:** `docs/features/whatsapp-componentes.md` del front todavía dice que sin caso no hay respuesta ni renglón «Caso».

**Lo que decidió el titular.** Estas derivaciones automáticas quedan como están: los topes del día, un botón que cambió, un documento de
alguien sin permiso, una carga trabada y un pedido a Soporte mezclado con otra cosa. Los casos y los temas de Límites configurados para
derivar tampoco cambian, ni las consultas de datos, ni una instalación sin agente guardado.

**Cuándo se saca la versión 1** de `whatsapp.reply`, `whatsapp.draft-reply` y `whatsapp.agent`: en una publicación posterior a la segunda,
nunca en la segunda, y con las tres condiciones cumplidas:
1. la segunda está publicada en todas las instalaciones y no se va a volver a la primera, que todavía ofrece la versión 1;
2. no queda ninguna consulta guardada con la versión 1. Como mucho se guardan 30 días (`Limits:RetentionDays`), que se cuentan desde que la
   segunda terminó de publicarse en la última instalación;
3. nada en el código la ofrece, tampoco Probar, las sugerencias al operador ni el arnés de calificación.

Hasta entonces se sigue leyendo ([I4](../features/inteligencia-artificial.md#motor-único-y-propuestas-por-canal--etapa-5)). Se saca con
todo lo que sólo existe para ella.

**El examen con la IA real se repite completo antes de la segunda publicación,** no sólo los casos nuevos, y con el visto bueno del titular
en ese momento, porque tiene costo.

**Para después, un error anterior a este cambio:** con «Responder con la información del negocio» apagado en Límites, el contexto igual
ofrece la consulta de datos (`WhatsAppAssistantAccessPolicy.CaptureAsync`), la IA acepta la pregunta y la entrega siempre se rechaza.
No se arregla en este paso.

**Para después de la parte 1 de los pasos 2 y 3** (el titular, 2026-12-27): al contestar un dato, el asistente escribe el mes con letras, y la
regla es la fecha sólo con números.

**Para después de la parte 3 del paso 3** (el titular, 2026-12-25 y 2026-12-26). Cambia respuestas, así que no va dentro de ningún corte:
1. Que una consulta de datos, un formulario o un archivo puedan salir junto con otra respuesta. Hoy van solos (`AiAssistantExecutionService`)
   y lo demás que pidió la persona se pierde.
2. Las preguntas que hoy quedan sin contestar. Si la persona pregunta algo y, antes de la respuesta, toca un botón o elige una opción, sale
   eso y la pregunta se cierra sin aviso; si elige una opción y enseguida escribe otra cosa, se pierde la opción. Tiene que recibir las dos.

**Para decidir después de la segunda publicación: los archivos que no quedan guardados al derivar** (el titular, 2026-12-25). No se arreglan
en este paso ni en el paso 3, que ordena el código sin cambiar lo que hace. En el chat se ve sólo el nombre del archivo. Son siete:
1. falla un formulario que se completa conversando;
2. falla la IA en una instalación sin el asistente configurado;
3. se llegó al tope de formularios ofrecidos en el día;
4. el archivo llega en medio de una carga conversando, y la persona pide a alguien o llega al tope;
5. no se puede leer el formulario de una carga en curso;
6. la respuesta de una carga conversando pasa de seis mensajes;
7. el pedido dejó de valer mientras esperaba.

Se suma el documento de quien no puede cargar archivos: se deriva sin guardarlo, a propósito. Los dos primeros sólo pasan cuando algo falla,
y ésos no se arreglan. La idea a evaluar es que quien atiende pueda abrir desde el chat la foto o el documento que le mandaron: cubre todos
sin tocar el motor.

**Afuera:** CO1-E, CO2-C y los circuitos (paso 5). Codex no revisa:
no se propuso en este plan.

#### Pasos 2 y 3, las tareas aprobadas (2026-12-26)

**El titular los achicó y aprobó este reparto el 2026-12-26.** Vale sobre el resto del plan si algo no coincide. El detalle está en esta PC,
en `.artifacts/ua6/` (`paso-2-fotografiar.md`, `paso-3-ordenar.md`, `situaciones.md` y `adr-ua-borrador.md`), que git no guarda. Cada agente
recibe su tarea y las situaciones que nombra, no los planes enteros. Las pruebas y el reordenamiento no cambian lo que hace la app
ni crean tablas, tareas de fondo, variables de entorno o textos. Los arreglos al final de cada parte van en commits separados.

| Parte | Tareas, en orden | Termina |
|---|---|---|
| 1. El motor que usan Inicio y WhatsApp | B1, B12, B7, B8, B9, T4, T5, T6, T7 | Publicada con el «sí» del titular, antes del lunes 2026-12-28 a la mañana |
| 2. WhatsApp por dentro | B4, B5, B6, T8 a T13, «Crear borrador» y aviso de documento (W91) | Publicada con su «sí» |
| 3. La lista única de funciones | B10, T14, T15, T16 y un cierre corto | Publicada con su «sí». UA-E0 va antes de esta parte |

**Reglas:**
- **Una sola revisión por parte, al final,** no una por tarea, tampoco en las de riesgo. Mira sobre todo permisos, textos cifrados, bloqueos
  y mensajes que salen. Hasta dos vueltas de arreglo. El titular autorizó por separado la tercera, cuarta y quinta de la parte 2
  para los casos indicados en cada una.
- **B1, B12, B7, B8 y B9 se adelantan** mientras se espera la clave del titular, su «sí» o la corrida de GitHub. No demoran la segunda
  publicación y no corren mientras anda el examen. Van a `main` sin subir. La segunda publicación sube hasta el commit anterior a la primera
  de ellas; si después hubo que guardar algo que tiene que salir, van juntas, porque son sólo pruebas y el límite de la compilación.
- **Apenas GitHub da verde en la segunda subida sigue T4 sin preguntar,** sin esperar que el titular apruebe la publicación (2026-12-27). Si se ve que la parte 1 no llega al lunes, se le avisa al titular apenas se sepa.
- **El 2026-12-28 el titular pidió seguir con Codex sin pausa.** Se mantiene una revisión independiente por parte y su aprobación antes de subir y publicar cada una.
- **Parte 2 (2026-12-28).** El titular pidió completar las pruebas, los arreglos y la revisión aunque se publique otro día. Avisarle cuando esté lista para publicar.
- **Las pruebas de una situación no se editan** en la tarea que mueve ese código: sólo puede cambiar cómo se construye el objeto.

**No se hacen ahora:** B2, B3, B11, B13, F1 a F4, T0, T1 a T3, T17 entera y T18 a T21. Si una tarea pide algo de ésas, se saltea esa parte y se
anota acá. Lo que ya se sabe:
- Sin B2 no hay número por función. Una tarea que parte una función saca el archivo de la lista de `.editorconfig` si ya ninguna pasa de 25, y
  comprueba sin esa excepción las que movió.
- Sin T0 ni B3 no hay medición de antes ni de ramas. Las fotos que piden T4 a T16 son las de B12 y las de cada tabla.

- [x] **B1. Límite en la compilación.** Cuando se agrega una función de más de 25 caminos en un archivo sin excepción, entonces no compila.
  Cuando se compila lo de hoy, entonces no hay advertencias. **Terminada el 2026-12-26** en `1e227bebc`:
  100 archivos exceptuados, con 114 funciones. El límite no frena una función nueva dentro de un archivo exceptuado (era B2). **Para el cierre:** las
  guías para quitar formularios, IA, WhatsApp, Mcp y bases externas tienen que nombrar las secciones nuevas de `.editorconfig`.
- [x] **B12. Fotos que usan varios cortes** (**riesgo**). **Terminada el 2026-12-26** en `14a967da2`,
  `c02b8f4c9` y `297a8132e`. Cuando cambia el orden de dos funciones, la firma, un propósito de cifrado o el número
  de una acción, entonces falla.
- [x] **B7. Aceptar y armar el pedido.** **Terminada el 2026-12-26** en `587dc85d2` y `6b99d0ad5`. Cuando se rechaza un pedido, entonces no queda nada guardado y no se descifró nada.
- [x] **B8. Hacer lo que pide la IA.** **Terminada** en `4ddf8a394`, `b140b3fcc` y `b59b8a9f9`. Para T4 (E113): si el permiso de la
  herramienta externa se pierde antes del paso, hoy se corta el turno entero (`ContentBlocked`), y «acción rechazada» sale sólo si se pierde
  mientras corre otra de la misma tanda. Están fijados los dos. Cuando se corta un turno, entonces no se leyó nada ni se llamó de más a la IA.
- [x] **B9. La consulta de la base, sin base.** **Terminada el 2026-12-27** en `cbab6bc9e` y `5ed568f59`. El corte por una herramienta
  externa previa (E97) repite lo que otras condiciones ya rechazan: sacar sólo esa línea no pone nada en rojo. Cuando la IA contesta con datos sin leer, mal armados o mezclados, entonces da el error de hoy.
- [x] **T4. Acciones y precargas del motor** (**riesgo**: permisos y datos). **Terminada el 2026-12-28** en `08a7f925b`, `94cc48169`,
  `a15f63527`, `0c3be037f` y `4e98bd905`; la revisión va al final de la parte. Cuando la persona perdió el permiso, entonces no se lee nada. Cuando
  se mezclan datos propios con una herramienta externa, entonces la segunda vuelve «no disponible». Cuando una acción falla, entonces la
  cultura del proceso queda como estaba.
- [x] **T5. Resultados y cierres del motor** (**riesgo**). **Terminada el 2026-12-28** en
  `28f373a51`, `98411fcc6`, `485fe733b` y `c7dc254c6`. Cuando la IA contesta cada variante, entonces vuelve el mismo resultado o el mismo
  error. Cuando da números sin haber leído, entonces pide corregir con el mismo texto.
- [x] **T6. El armado del pedido** (**riesgo**: contenido cifrado). **Terminada el 2026-12-28** en
  `1b93fdb82`, `6ccbc0978`, `d0007137c` y `ec3dccb9e`. Cuando se arma un turno, entonces el pedido a la IA es el de la foto, byte por
  byte. Cuando el sello es de otra persona o la función ya no se ofrece, entonces se corta sin descifrar.
- [x] **T7. La aceptación y el cierre guardado** (**riesgo**: bloqueos y cifrado). **Terminada el 2026-12-28** en
  `727169485`, `0a19fe21b`, `7862041d4`, `f4e283fa2` y `9ec96b24e`; sigue la revisión única de la parte 1, sobre `9ec96b24e`. Cuando se repite un pedido, entonces vuelve el mismo turno sin
  contar cupo, y con otra cosa se rechaza. Cuando se rechaza, entonces no queda nada guardado. Cuando se cierra, entonces lo guardado es igual.
  Los bloqueos conservan su orden.
- **Revisión de la parte 1, sin errores, el 2026-12-28.** Una diferencia interna se deja: un turno de Inicio que nombra un documento lee
  el vencimiento de la conexión antes de buscarlo, con el mismo resultado. Van tres pruebas que faltaban, con el código bien (una función
  registrada que dejó de ofrecerse, los propósitos al cifrar y dos cuentas de la consulta de la base), y dos frases del `AGENTS.md` de IA.
  **Hechas** en `565537f1b`, `7c0312f21`, `b6c1db353` y `4e0bfc2e8`. La documentación del paso 1, también: `ab09ed89a` a `7ed20db8d`, y `22450151` en el front. **Parte 1 publicada el 2026-12-28 en todas
  las instalaciones de clientes,** con el «sí» del titular: back `1262a175a`, front `22450151`, paquete `52330217905`, corridas `52335050171` y
  `52335056918`; revisiones sanas, `/health`, la web y el discovery en 200. Sigue la parte 2. Para después: `AiAssistantChannelPolicy.Read` pasa el límite por un camino.
- [x] **B4. Lo que llega a WhatsApp.** Partida `c108a6544`. **Terminada el 2026-12-28** en `0886e152b`, `21e3bda36` y `0c5a6d19f`.
  Las 12 pruebas cubren 18 variantes de lo que contesta, guarda y manda. Con un pedido pendiente, se comprobó la prioridad de los botones, las opciones y las capturas en dos vueltas explícitas.
- [x] **B5. Lo que vuelve de la IA.** Partida `0c5a6d19f`. **Terminada el 2026-12-28** en `0643d848e`, `bbdc40e86` y `b2fbb963e`.
  Ocho pruebas comprueban qué contesta, guarda y manda, incluida la prioridad cuando coinciden dos situaciones de cierre.
  En W91, con Derivar desactivado, el pedido se cierra sin respuesta (`NoReply`) y el motivo no queda en el pedido ni en el contacto.
  La prueba conserva ese comportamiento durante el reordenamiento. El arreglo va al final de esta parte.
- [x] **B6. La carga conversando.** Partida `b2fbb963e`. **Terminada el 2026-12-28** en `72cabdb78` y `f14a9306a`.
  Las 11 pruebas cubren 16 variantes. Una carga sin cambios conserva su revisión. En W59, si el pedido ya cerró, se confirma sin cambios.
  Si falta, vuelve `NotFound` sin guardar. En W108, al alcanzar el tope diario se pausa la carga previa.
- [x] **T8. Separar los dos momentos del turno** (**riesgo**). Partida `f14a9306a`. **Terminada el 2026-12-28** en `1dcbf2530` y `ef7b1f7a1`.
  Se compartió el armado de las pruebas y se separaron cinco bloques sin cambiar las respuestas esperadas. El despacho quedó con seis dependencias
  y un guardado por método que escribe.
- [x] **T9. Separar la apertura** (**riesgo**). Partida `ef7b1f7a1`. **Terminada el 2026-12-28** en `f946d5ce6`, `3ca600a65`, `adce6c68a`,
  `b676ebc5f`, `129852e2e` y `b8f6441ad`. Se comprobó la prioridad de botones, opciones, capturas y mensajes. La apertura ya cumple el límite
  de complejidad. Para T11 quedan el cierre de la opción y las excepciones de preparación y cierre.
- [x] **T10. La carga en curso y las respuestas del servidor** (**riesgo**). Partida `b8f6441ad`. **Terminada el 2026-12-28** en
  `18675073d` y `e66e33d22`. Se conservaron las respuestas a opciones, archivos y cambios de permiso. Al cancelar y pedir otra cosa,
  el mismo pedido vuelve al turno común (W67). El segundo control de acceso (W68) se verificó por lectura, como prevé el plan para las ramas defensivas.
- [x] **T11. El cierre del turno** (**riesgo**). Partida `e66e33d22`. **Terminada el 2026-12-28** en `49abc7764`, `ff4dbc986`, `5975c72d7`,
  `63abefe93` y `eb83936f3`. Si se deniega recuperar la pregunta, la opción elegida queda marcada y el pedido se bloquea sin otro mensaje.
  Seis variantes de reintento conservaron una sola entrada en la bandeja. Se retiraron las excepciones de complejidad de preparación y cierre.
- [x] **T12. La carga conversando por dentro** (**riesgo**). Partida `eb83936f3`. **Terminada el 2026-12-28** en `9975bd29a` y `6fd78c611`.
  Se separaron la detección de datos mencionados y el resumen. Las 76 pruebas de carga conservaron los textos, los botones y las preguntas
  por datos que la persona no mencionó. Se retiró la excepción de complejidad.
- [x] **T13. Botones, registros, ofertas y reenvíos** (**riesgo**). Partida `6fd78c611`. **Terminada el 2026-12-28** en `93a0f7a82`,
  `78242ed84` y `0efe6b199`. Se verificaron los botones y su prioridad (W02 a W07 y O01). En M1 ninguna función supera 25 caminos
  ni una pieza ocho dependencias. La prueba de arquitectura detecta otra propiedad que exponga una dependencia incluso en la misma clase.
  En T15 se retiran `WhatsAppAssistantCapabilityPolicy.PersonalReads` y su excepción en la prueba.
- [x] **Crear borrador (antes AB-402)** (**riesgo**). Partida `0efe6b199`. **Terminado el 2026-12-28** en `03ea6d8c1`.
  La prueba en PostgreSQL reprodujo el falso reemplazo al llegar una pregunta de otra carga. El lector reconoce `FORM_AUTHORING:`
  con el identificador de la operación. El resumen vigente permite crear y un resumen reemplazado sigue sin valer.
- [x] **W91. Avisar si no se puede enviar el formulario de un documento** (**riesgo de envío**). Partida `03ea6d8c1`.
  **Terminado el 2026-12-28** en `23d796103`, a pedido del titular. La prueba de B5 falló primero por falta del aviso y del motivo.
  Con Derivar desactivado se conserva la atención automática, se registra el motivo y, si se puede responder, se avisa una sola vez
  en el idioma de la persona. Se probaron la elección directa y por botón, el envío no permitido y los reintentos en PostgreSQL.
  Con Derivar activado se conserva la derivación aunque no se pueda avisar.
- [x] **Revisión independiente de la parte 2** (**riesgo**). Desde `c108a6544` hasta `23d796103`, el 2026-12-28.
  Sin regresiones detectadas en el reordenamiento hasta `0efe6b199`. Se encontraron tres casos en los dos arreglos.
- [x] **Primera vuelta de correcciones, documentos (W91)** (**riesgo**). Partida `ce9cc92d7`. **Terminada el 2026-12-28** en
  `b64893de1` y `ba46f6993`. Se reprodujeron ambos fallos en PostgreSQL. Si el formulario elegido no se puede enviar, el equipo ya puede
  revisar el documento sin esperar el vencimiento. Si entra otro mensaje durante el registro, el pedido reemplazado conserva el motivo
  sin contestar. Se probaron por separado la bandeja real y el turno de WhatsApp con la bandeja simulada.
- [x] **Primera vuelta de correcciones, Crear borrador** (**riesgo**). Partida `ba46f6993`. **Terminada el 2026-12-28** en `b56a5da20`.
  Se reprodujeron cuatro fallos en PostgreSQL. El lector busca en lotes de veinte por fecha e identificador. Se comprobó que reconoce
  el resumen vigente tras 20 y 41 preguntas, rechaza uno reemplazado y termina si no hay resumen aunque coincidan las fechas.
- [x] **Revisión de la primera vuelta de la parte 2** (**riesgo**). Desde `ce9cc92d7` hasta `b56a5da20`, el 2026-12-28.
  Se verificaron los tres escenarios originales por lectura y se detectaron cuatro casos pendientes. Segunda vuelta, con prueba
  de cada fallo antes de corregirlo y una revisión independiente al terminar los cuatro.
- [x] **2. Crear borrador con botones ilegibles** (**riesgo**). Partida `af8c2a13b`. **Terminado el 2026-12-28** en `1cce6c1d1`.
  Se reprodujeron tres creaciones indebidas en PostgreSQL. Con 0, 19 y 20 preguntas posteriores, el resumen ilegible ya no habilita
  uno anterior. Un resumen válido más reciente sigue permitiendo crear.
- [x] **1B. Elección del documento** (**riesgo**). Partida `1cce6c1d1`. **Parcial** en `9acc8559c`. Se probaron juntos el toque y la
  bandeja reales en PostgreSQL. «Otro» ya no deshace la elección. El hilo y la pregunta la reconocen tras un cierre sin aviso.
  El caso de «Otro» antes de confirmar el primer toque se completó en la tercera vuelta.
- [x] **1A. Motivo visible en la bandeja** (**riesgo**). Partida `9acc8559c`. **Terminado el 2026-12-28** en `6b4fae556`.
  Si no se pudo enviar el formulario elegido, el historial registra `notSendable` en el detalle cifrado. Se verificó por HTTP en
  ambos órdenes y con el toque real. Un vencimiento verdadero sigue distinguiéndose. No se modificaron eventos históricos.
- [x] **3. Recuperación del pendiente** (**riesgo**). Partida `6b4fae556`. En `d3cefb852` se probó en PostgreSQL la recuperación
  al preparar el turno y al reintentar el cierre tras revertirlo. Las dos variantes restantes se completaron en la tercera vuelta.
- [x] **Revisión de la segunda vuelta de la parte 2** (**riesgo**). Desde `af8c2a13b` hasta `d3cefb852`, el 2026-12-29.
  Por lectura se confirmaron 2 y 1A. Quedaron pendientes 1B, 3a y 3b. Se frenó al completar las dos vueltas previstas.
  Para el cierre documental, corregir la referencia a `Work` en `QualificationChannelDocuments.cs`, que pertenece a `WhatsAppAssistantWaitingTurnPolicy`.
- **Tercera vuelta de la parte 2, autorizada el 2026-12-29.** El titular pidió corregir los tres casos y volver a revisar antes de publicar.
  Probar primero cada fallo, trabajar en orden y pedirle aprobación aparte para subir y publicar.
- [x] **1B. Recuperar la elección interrumpida** (**riesgo**). Partida `33049c892`. **Terminada el 2026-12-29** en `040d44983`.
  Se reprodujo el fallo en ambas posiciones de la opción. Si llega «Otro» antes del cierre, la pregunta queda respondida y el hilo
  muestra la elección original. No se repite el aviso. El rechazo temporal sigue dejando abierta la pregunta.
- **3a y 3b. Recuperación del motivo del documento** (**riesgo**). Partida `040d44983`. **Terminadas el 2026-12-29** en
  `701e9bef4`. Se reprodujeron cinco fallos en PostgreSQL. Pasaron 185 pruebas unitarias, 83 de arquitectura y 103 de integración.
- [x] **3a. Atribuir el motivo al pedido correcto.** Si un PDF sin leyenda y un texto posterior comparten el adjunto, sólo el
  pedido que obtuvo el rechazo conserva el motivo. Si el primero no llegó a registrarlo, el segundo puede hacerlo.
- [x] **3b. Conservar la decisión original.** Tras reabrir el documento o terminar otra extracción, tanto la preparación como
  el reintento del cierre recuperan el motivo sin repetir el registro ni el aviso. Una entrega directa al equipo queda aparte.
- [x] **Revisión independiente de la tercera vuelta** (**riesgo**). Desde `33049c892` hasta `701e9bef4`, el 2026-12-29.
  Por lectura se confirmaron los tres casos pedidos, «Crear borrador» y el motivo de revisión en la bandeja nueva. Sin otra
  regresión identificada en T8 a T13. Lo siguiente surge de la revisión y falta reproducirlo.
- **Pendientes de la elección (1B).** Con Derivar desactivado, al recuperar el primer toque desplazado por «Otro» falta
  el motivo en el chat (E1). Debe quedar una sola vez en el primer toque sin volver a avisar. Otro candidato, una repetición
  de la opción o un reintento tras fallar la consulta o vencer el plazo pueden perder o reasignar la elección (E2).
  Verificar el mensaje original y distinguir una elección firme de un rechazo temporal sin elección.
- **Convivencia de versiones.** El back publicado `1262a175a` puede mostrar un vencimiento falso al leer el nuevo detalle
  cifrado (C1). Si procesa «Otro» tras una elección sin aviso, puede deshacerla y cancelar una extracción en curso (C2).
  Según la [guía de despliegue](../guides/despliegue.md), la primera publicación debe leer ambos formatos, reconocer y proteger
  las elecciones y recuperar los turnos manteniendo la escritura anterior. Sólo tras retirar la versión anterior se habilita
  la nueva escritura en la segunda. El regreso desde la segunda debe ser a la primera compatible.
- **Cuarta vuelta de la parte 2, autorizada el 2026-12-29.** El titular pidió corregir los hallazgos y volver a revisar antes de
  publicar. Trabajo local en orden, con cada fallo en rojo primero. Sin autorización para subir ni publicar ninguna etapa.
- [x] **E1 y E2. Recuperar el primer toque confirmado** (**riesgo**). Partida `44e641fa5`. Primeros arreglos en
  `178f7fdcb` y `7153d5bc3`. Se reprodujeron los fallos en PostgreSQL. El primer toque conserva el motivo en el chat sin
  repetir el aviso. Se distinguió el reintento del mismo mensaje de otro toque en cualquier opción, incluso ante un fallo de
  consulta o el vencimiento del formulario. Sin elección, un fallo temporal deja la pregunta abierta. En el último cambio
  pasaron 315 pruebas unitarias, 48 de arquitectura y 98 de integración. Los dos reintentos restantes se corrigieron en la quinta vuelta.
- [x] **C1 y C2. Preparar dos versiones compatibles** (**riesgo**). Partida `7153d5bc3`. **Preparadas el 2026-12-29**.
  Se reprodujeron seis fallos y pasaron 26 pruebas cruzadas con componentes de las versiones en sucesión sobre PostgreSQL
  local. Se probó con y sin extracción y se corrigió la respuesta a «Otro» tras perder el permiso cuando ya había una elección
  firme. No se desplegaron imágenes.
  - **A, `1c776ee66`.** Lee ambos formatos y protege las decisiones de B. Para sus propios rechazos al preparar el envío
    mantiene la escritura anterior. Sin Derivar, el toque sin aviso deja abierta la pregunta y no se le atribuye una elección.
  - **B, `5a783ad0c`.** Activa la identificación del pedido o del toque, la revisión inmediata y la recuperación del cierre.
    Antes de B deben retirarse todas las copias de `1262a175a`. Si B pudo escribir, volver sólo a A.
- [x] **Revisión independiente de la cuarta vuelta** (**riesgo**). Desde `44e641fa5` hasta `5a783ad0c`, el 2026-12-29.
  Se revisaron por lectura los dos cortes, las pruebas cruzadas y toda la parte 2 desde `c108a6544` con el front.
  E1, C1 y C2 resueltos en el orden previsto. **No publicar ninguno de estos dos cortes.** Quedan dos casos por reproducir
  en B y en A al retomar una elección guardada por B. Formularios la conserva pero WhatsApp puede dejar la pregunta abierta.
  - **E2a.** Si el equipo descarta el documento o termina la extracción antes del reintento, reconocer la elección original
    aunque el documento ya no esté en duda. Probar el mismo mensaje, otro candidato y «Otro» sin repetir el cierre.
  - **E2b.** Si se procesa el toque original sin permiso o con la cuenta inactiva, no avisar ni modificar el documento.
    Al restituir el acceso y recibir otro toque, reconocer el original aun si quedó marcado sin respuesta. Comprobar
    vínculo y vigencia, un solo motivo y ninguna salida tardía.
- **Quinta vuelta de la parte 2, autorizada el 2026-12-29.** Corregir los tres casos indicados abajo y volver a revisar.
  El titular señaló que estamos llegando a casos muy poco probables. Priorizar el uso normal, los permisos y evitar efectos
  repetidos. Reproducir cada fallo antes de corregirlo y limitar los cambios a estos casos. Sin subir ni publicar.
- [x] **Permiso de «Otro» en una pregunta sin elección** (**riesgo**). Partida `a1d82aeec`. **Terminado el 2026-12-29**
  en `97696467d`. Se reprodujeron las dos escrituras indebidas en PostgreSQL. Al quitar el permiso de carga o desactivar
  la cuenta, «Otro» ya no cambia la bandeja ni registra un faltante ni confirma la operación. Con acceso vigente, dos toques
  registran un solo faltante. Pasaron las 261 pruebas seleccionadas.
- [x] **E2a y E2b. Recuperar una elección ya confirmada** (**riesgo**). Partida `97696467d`. **Corregidos el 2026-12-29**
  en `c6ef27d1c` y `566967ca5`. En PostgreSQL fallaron primero cuatro casos por arreglo. Tras el descarte o la extracción
  se reconoce la opción original. Al restituir el acceso, sólo un toque nuevo permite recuperar la elección sin reenviar
  el aviso anterior. Se verificaron el hilo, la bandeja y la cola. Pasaron 179 y 234 pruebas seleccionadas, respectivamente.
- [x] **Preparar las dos versiones corregidas** (**riesgo**). Partida `566967ca5`. **Preparadas el 2026-12-29** con los tres
  arreglos. Pasaron 636 pruebas de la intermedia A (`f59aca189`), 639 de la final B (`1a6e8c316`) y 40 cruces de componentes
  sobre PostgreSQL local, incluida la recuperación en A de elecciones guardadas por B. Sin despliegues reales.
  Estos dos commits reemplazan los de la cuarta vuelta. Antes de B, retirar todas las copias de `1262a175a`.
  Si B pudo escribir, sólo se puede volver a la nueva A.
- [x] **Revisión independiente de la quinta vuelta** (**riesgo**). Desde `a1d82aeec` hasta `1a6e8c316`, el 2026-12-29.
  Se verificaron por lectura los tres arreglos, las dos versiones, los 40 cruces y toda la parte 2 desde `c108a6544`
  con el front `22450151b`. Sin bloqueos identificados para pedir la aprobación de A.
- [x] **Subir la versión intermedia de la parte 2.** El 2026-12-29 el titular autorizó subir sólo A (`f59aca189`) y
  publicarla en ambas instalaciones si pasaba la corrida completa. GitHub terminó en verde la corrida `52578707134`
  con el front `22450151b`. Las dos publicaciones seleccionaron ese mismo paquete.
- [x] **Publicar A y comprobar ambas instalaciones.** El 2026-12-29 el titular aprobó ambas publicaciones en GitHub.
  Las dos terminaron en verde. A quedó sana con la imagen verificada y todo el tráfico. La revisión anterior
  (`1262a175a`) quedó detenida y sin réplicas en ambas. Se verificaron `/health`, la web, la página de renovación de sesión
  y la configuración de autenticación. Se repitió el aviso de arranque de `libgssapi` documentado el 13/12.
  Sin ingreso manual ni envíos reales de WhatsApp.
- [x] **Subir la versión final B** (`1a6e8c316`). Tras verificar A, el titular autorizó el 2026-12-29 subir B y
  publicarla en ambas instalaciones con GitHub en verde. Pasó la corrida completa `52602899455` con el front
  `22450151b`. Las dos publicaciones seleccionaron ese paquete.
- [x] **Publicar B y comprobar ambas instalaciones. Parte 2 cerrada el 2026-12-29.** El titular aprobó las dos
  publicaciones en GitHub y ambas terminaron en verde. B (`1a6e8c316`) quedó sana con la imagen verificada y el
  100 % del tráfico en ambas instalaciones. A quedó detenida y sin réplicas. Los cuatro controles por instalación
  (`/health`, web, página de renovación de sesión y configuración de autenticación) dieron 200 con el contenido esperado.
  Se repitió el aviso previo de `libgssapi`. Sin ingreso manual ni envíos reales de WhatsApp. Si hace falta volver atrás,
  usar sólo A (`f59aca189`). La próxima etapa es UA-E0, antes de la parte 3.
- **Hallazgos previos a la parte 2, separados de esta revisión.** En una pregunta vencida, «Otro» puede cancelar una extracción en curso.
  Las búsquedas de Documentos y Soporte pueden habilitar una opción anterior si los botones recientes son ilegibles u ocultar la vigente
  tras veinte salidas ajenas. La cuarta revisión señaló otros dos casos que quedan aparte. Dos toques seguidos
  pueden desplazar un texto pendiente. Una lectura de adjunto que ya no se puede descifrar puede provocar reintentos inútiles.
- [x] **UA-E0. Probar la guía antes de la parte 3.** El 2026-12-30, con autorización del titular, se compararon
  12 pedidos nuevos de WhatsApp con y sin tres casos de orientación, con el mismo modelo (`gpt-6.1-sol`) y conversaciones
  independientes. Se usó una muestra local desidentificada, cotejada en 18 consultas contra el origen en sólo lectura.
  Sin envíos por Meta ni cambios en producción. Los aciertos completos pasaron de 2 a 7 sobre 12, contando como acierto
  pedir una aclaración indispensable. Con guía hubo cuatro respuestas parciales y un turno sin respuesta.
  En los 11 pares sin fallos técnicos el promedio bajó de 9,1 a 5,2 pasos y de 27 a 16 segundos. Es una medición
  exploratoria. Repetir con preguntas nuevas tras cambiar el motor, la guía o el modelo.
  - **Pendiente de diagnóstico.** En un turno con guía se obtuvo `ExternalDatabases.Connection.Unavailable` antes de
    llegar al conector SQL. La conexión estaba vigente. Sin evidencia suficiente para atribuir la causa.
- **Parte 3, la lista única de funciones.** El titular autorizó el inicio el 2026-12-30, después de UA-E0.
- [x] **B10. Qué se ofrece.** Terminada el 2026-12-30 desde `5d32716f5` en `0f06aaa88` y `401f78ee3`. Ocho pruebas
  comprueban la lista exacta o el rechazo según la declaración de la herramienta, el contexto y los permisos.
  Las 15 variantes fallaron al invertir lo esperado y las dos clases pasaron completas (96 de 96) al restaurarlo.
- [x] **T14. Las listas, fijas.** Terminada el 2026-12-30 desde `401f78ee3` en `575db461a` y `ad8c11344`. Se fijaron
  78 variantes con y sin Formularios (funciones, versiones, orden, precargas y cierre) y cuatro contextos anteriores.
  Pasaron los controles negativos, 93 de 93 pruebas y 371 controles del arnés.
  Sin Formularios, el cálculo conserva referencias del módulo en planillas ya preparadas, capturas y elecciones.
  Las pruebas distinguen ese cálculo de la posibilidad de iniciar esas operaciones con el módulo apagado.
- [x] **T15. Declarar cada función una vez** (**riesgo por permisos**). Terminada el 2026-12-30 desde `ad8c11344`
  en `3a4cc8576`, `9e9d52d88` (sólo comparación de planillas por valor y orden) y `5e56e8099`. Cada módulo declara
  el rol y la oferta por turno. Una prueba detecta omisiones. Se retiraron `PersonalReads` y su excepción.
  `StructuredContinuation` conserva cinco referencias ya publicadas para continuar trabajos preparados. Con Formularios
  apagado no registran funciones ni conceden acceso. Pasaron las 93 pruebas de T14, 323 integraciones locales,
  las 63 pruebas de arquitectura elegidas y los 371 controles del arnés sin IA.
- [x] **T16. Que WhatsApp no nombre a Formularios** (**riesgo por permisos**). Terminada el 2026-12-30 desde
  `5e56e8099` en `e8b065b86` y `334b1e3d9`. WhatsApp reconoce el rol de la versión exacta de cada propuesta.
  Se recuperó una propuesta v1 con el contexto v2 y se verificaron las 78 variantes y cuatro contextos anteriores.
  La prueba de arquitectura detectó la reintroducción de un identificador `forms.`. El formato guardado se conserva
  y el OpenAPI coincidió byte por byte.
- [x] **Cierre corto.** Terminado el 2026-12-30 desde `334b1e3d9` en `3d7af6866`. Se actualizaron la documentación
  y el mapa de instrucciones de los pasos 2 y 3. Sin exclusiones, ninguna función movida supera 25 caminos.
  Los nueve excesos medidos ya estaban en B1. El auditor estructural informó los mismos 23 errores que antes del cambio.
- [x] **Certificado distinto en la consulta de la base** (antes AB-421, **riesgo**). Terminado el 2026-12-30 desde
  `3d7af6866` en `1560da9c4`. Se reprodujeron cuatro fallos. El ejecutor recibe `ServerCertificateMismatch`
  al renovar la prueba y al abrir la conexión para buscar, describir o consultar con la prueba vigente. Sin permiso,
  el motivo sigue oculto. Pasaron 285 pruebas locales y se retiró la excepción de complejidad de `ExternalQueryCapabilitySource`.
- [x] **Documentación del certificado.** Terminada el 2026-12-30 desde `1560da9c4` en `6c3f7f54b`. Se precisó
  cuándo se conserva el motivo al consultar y se quitó de la guía de retiro la referencia a la excepción eliminada.
- [x] **Revisión independiente de la parte 3** (**riesgo**). El 2026-12-30 se comparó `f682bf671` desde `5d32716f5`
  y con la versión publicada (`1a6e8c316`, front `22450151`). Por lectura se detectaron tres puntos para la primera
  vuelta. El orden actual de las funciones coincide con el publicado.
- [x] **Primera vuelta, 1. Renovación de la conexión** (**riesgo**). Terminada el 2026-12-30 desde `f682bf671`
  en `786259824`. Se reprodujo la pérdida del motivo. Las dos consultas autorizadas reciben el error de certificado
  con una sola revisión nueva y sin ejecutar búsquedas. Se comprobó que un fallo propio no permite usar un éxito
  ajeno y que al perder el permiso no se entrega el motivo. Pasaron las 238 pruebas seleccionadas.
- [x] **Primera vuelta, 2 y 3. Pruebas de oferta y módulos opcionales.** Terminadas el 2026-12-30 desde `786259824`
  en `4b0b90031`. Se reprodujeron los fallos al retirar Soporte o Formularios. Pasaron 1.379 pruebas unitarias en
  cada composición de prueba, con los módulos presentes y retirando por separado Soporte, Formularios o Bases externas.
  Las pruebas detectaron cambios de orden en las declaraciones reales de consulta y de sugerencias tras una captura.
- [x] **Revisión independiente de la primera vuelta** (**riesgo**). El 2026-12-30 se revisó `8bcda983f` desde
  `f682bf671` y el conjunto frente a las versiones publicadas. Los tres arreglos cumplen. Al releer un turno
  bloqueado, la API de Inicio todavía entrega el motivo específico del certificado. La guía de retiro de Soporte
  omite dos referencias nuevas en las pruebas de arquitectura y el arnés.
- [x] **Segunda vuelta, R1. Permisos al leer el resultado en Inicio** (**riesgo**). Terminada el 2026-12-30 desde
  `8bcda983f` en `58ee3cbdc`. Se reprodujo la entrega del diagnóstico al perder el permiso. El detalle y el listado
  muestran `Ai.Assistant.ContentBlocked` para cualquier fallo de un turno bloqueado por permisos. Se conserva el motivo
  original al restituir el acceso, sin repetir la consulta ni llamar al proveedor. Pasaron las 323 pruebas seleccionadas.
- [x] **Segunda vuelta, D1. Retiro de Soporte.** Terminada el 2026-12-30 desde `58ee3cbdc` en `9c6d9dde5`.
  La guía incluye las dos referencias del arnés y las pruebas de arquitectura. Al simular el retiro en una copia
  de los archivos afectados, la búsqueda final pasó de dos coincidencias a cero con las mismas exclusiones.
- [x] **Revisión final de la segunda vuelta** (**riesgo**). El 2026-12-30 se revisó por lectura `a53de67a7`
  desde `8bcda983f` y el conjunto desde `5d32716f5` frente al back publicado `1a6e8c316` y al front `22450151`.
  Cumplen los cinco arreglos. Queda un riesgo al cambiar de versión. Si la anterior lee un turno donde la nueva
  guardó el fallo del certificado, puede entregar el diagnóstico aun después de retirar el permiso de consulta.
- **Transición de la parte 3, autorizada el 2026-12-30.** El titular pidió preparar las dos versiones en local,
  probar su compatibilidad y hacer una última revisión independiente. Cada subida y publicación queda pendiente
  de su autorización. Sólo publicar con la corrida completa de GitHub en verde.
- [x] **Preparar y probar A y B** (**riesgo por permisos**). Terminada el 2026-12-30 desde `d1172c3b6`.
  A (`d81c34196`) protege el detalle y el historial sin guardar el nuevo motivo en el turno. B (`41d5c10bc`)
  recupera el árbol completo de `a126d375d`. Pasaron 474 pruebas seleccionadas por versión. En 36 lecturas
  entre procesos de integración con PostgreSQL local, sólo el lector publicado (`1a6e8c316`) reveló el motivo
  específico de B al retirar el permiso. A y B lo ocultaron y volvieron a mostrarlo al restituir el acceso,
  sin repetir consultas ni llamadas al proveedor. No se desplegaron imágenes.
- [x] **Última revisión independiente de la transición** (**riesgo**). Terminada el 2026-12-30 sobre `41d5c10bc`.
  Se revisaron por lectura ambos repositorios, los dos cortes y la evidencia de los seis cruces. Sin impedimentos
  para pedir autorización sólo para A (`d81c34196`, front `22450151`). En A, los turnos aún informan indisponibilidad
  ante el cambio de certificado. La prueba administrativa conserva el diagnóstico.
- [x] **Subir la versión intermedia A de la parte 3.** El 2026-12-30 el titular autorizó subir sólo A
  (`d81c34196`) y publicarla en ambas instalaciones si pasaba la corrida completa. GitHub terminó en verde
  la corrida `52820569778` con el front `22450151` y el seguimiento `52825649581`. Con desarrollo apagado
  se subió la imagen al registro. Las dos publicaciones seleccionaron el mismo paquete verificado.
- [x] **Publicar A y comprobar ambas instalaciones.** El 2026-12-30 el titular aprobó ambas publicaciones en
  GitHub y terminaron en verde. En ambas, A quedó sana con la misma imagen verificada y el 100 % del tráfico.
  Las versiones anteriores quedaron inactivas y sin réplicas. Las ocho comprobaciones de salud, web y autenticación
  dieron 200 con el contenido esperado. La redirección pública a HTTPS funcionó en ambas. Sin ingreso manual ni envíos.
- [x] **Subir la versión final B de la parte 3.** El 2026-12-30 el titular autorizó subir B (`41d5c10bc`) y
  publicarla en ambas instalaciones si pasaba la corrida completa. Se verificó que A seguía sana y disponible
  para volver. GitHub terminó en verde la corrida `52834848392` con el front `22450151` y el seguimiento
  `52840159051`. Las dos publicaciones seleccionaron el mismo paquete de B.
- [x] **Publicar B y comprobar ambas instalaciones. Parte 3 cerrada el 2026-12-31.** El titular aprobó las dos
  publicaciones y ambas terminaron en verde. En las dos instalaciones, B quedó sana con la imagen de la corrida
  `52834848392` y el 100 % del tráfico. A quedó inactiva y sin réplicas. Los ocho controles de salud, web y
  autenticación dieron 200 con el contenido esperado y ambas redirecciones a HTTPS funcionaron. Sin ingreso
  manual, consultas a la IA ni envíos reales en esta verificación. Quedan publicadas las tres partes de los pasos 2 y 3.
  Desde B, volver sólo a A (`d81c34196`). Desarrollo sigue detenido, sin réplicas y sin
  publicación automática. Conserva una revisión anterior y debe pasar por A antes de habilitar B allí.

#### Punto 1 después de ordenar el motor · Ocho correcciones

El 31/12/2026 el titular autorizó programar y probar en local las ocho correcciones y pidió aviso cuando
el conjunto esté listo para revisar. Cuatro tareas seguidas en el back, sin cambios de pantallas, permisos,
tablas, tareas de fondo ni variables de entorno. Los menús y el conocimiento por área se trabajan aparte.
Se mantiene la regla de que el conocimiento de cada empresa se configura sin programar sus particularidades.

- [x] **Tarea 1 · Consulta de WhatsApp (1, riesgo de datos).** Partida `26548c94b`.
  Con «Responder con la información del negocio» apagado, no se ofrece ni se ejecuta la consulta personal.
  Probar también con la acción habilitada, con y sin permiso y fuente verificada. Si cambia el acceso antes
  de entregar, se sigue bloqueando la salida. Comprobar que Inicio sea independiente y que Atención manual,
  Probar y los adjuntos mantengan sus restricciones.
  - Implementada en `0a4f0fa1d` desde la anotación `838973e0c`. Se reprodujo la oferta indebida. Pasaron
    805 pruebas de aplicación, 26 de arquitectura y 59 de integración local, ambas compilaciones sin avisos y
    los controles del arnés. La revisión de `0a4f0fa1d` confirmó los turnos nuevos y detectó un riesgo
    previo en la recuperación. Con una oferta guardada antes de apagar la redacción, se podía iniciar
    la consulta al retomar un pedido aún no aceptado por el motor.
  - Primera vuelta de corrección desde `37d83af9f`, implementada en `c95b9ec21`. Se reprodujo la aceptación
    indebida. Al perder la oferta, la recuperación sólo busca el pedido original. Se probaron el aviso de
    reintento si no había sido aceptado, el bloqueo del texto personal, la entrega de un único formulario
    válido y el bloqueo tras encolar y antes de enviar. Pasaron 682 pruebas unitarias, 40 de arquitectura
    y 71 de integración local, ambas compilaciones sin avisos y los controles del arnés. La revisión de
    `c95b9ec21` confirmó el apagado previo al reintento. Si se apagaba la redacción mientras se buscaba el
    pedido y éste no existía, aún podía iniciarse con la oferta anterior.
  - Segunda vuelta desde `b2fdd3ac7`. Se reprodujeron la aceptación tras apagar durante la búsqueda y las
    lecturas indebidas de turnos pendientes y en ejecución. En `f87b42423` se comprueba el pedido antes de
    aceptarlo y en `1fe52efc8` se consulta al canal antes de ofrecer o ejecutar la lectura personal. Se
    conserva el sello y no se interrumpe una lectura ya iniciada. Con proveedor simulado pasaron 673 unitarias,
    66 de arquitectura y 126 de integración local, ambas compilaciones sin avisos y los controles del arnés.
    La revisión independiente hasta `1fe52efc8` confirmó el bloqueo al ejecutar y entregar. Por lectura
    detectó dos casos pendientes de reproducir. Un sticker, una ubicación o un contacto posterior pueden
    impedir que se acepte un texto todavía vigente. Otra llamada a la IA puede volver a ofrecer la consulta
    ya apagada. Probar el sticker frente a un texto que sí reemplaza al anterior y comprobar las herramientas
    e instrucciones de la segunda llamada, sin lecturas y con un solo saludo.
  - El 31/12/2026 el titular autorizó corregir los dos casos y volver a revisar antes de seguir con las
    otras siete correcciones. Desde `29d6c0061` se reprodujo el rechazo tras un sticker. En `5a15a7cc5`
    el texto vigente se acepta una sola vez con el identificador original. Un texto posterior sí lo
    reemplaza y apagar la acción antes o durante la búsqueda sigue impidiendo la aceptación. Pasaron
    95 pruebas unitarias, 5 de arquitectura y 50 de integración local con operaciones simuladas, ambas
    compilaciones sin avisos y los controles del arnés.
  - Desde `5a15a7cc5` se reprodujo la oferta indebida al apagar la consulta durante la precarga o la
    primera llamada. En `aa251f33e` se retiran la herramienta y su instrucción en esos dos casos.
    Con el proveedor simulado se conservó un único saludo sin leer datos y se frenó el paso que sólo
    admitía la consulta retirada. Pasaron 553 pruebas unitarias, 37 de arquitectura y 48 de integración
    local, ambas compilaciones sin avisos y los controles del arnés.
  - La revisión conjunta hasta `aa251f33e` confirmó ambos arreglos. Detectó por lectura otro riesgo
    pendiente de reproducir. Si se apaga la acción mientras termina una consulta autorizada, una nueva
    llamada al proveedor podría incluir filas del resultado o conservar la instrucción al pedir una
    aclaración, aunque se bloquee la entrega a WhatsApp. Antes de avanzar, comprobar con datos ficticios
    que se frene esa continuación sin otro envío al proveedor ni entrega personal y que siga funcionando
    el saludo independiente.
  - El 31/12/2026 el titular autorizó corregir este riesgo, volver a revisar y después continuar con las
    otras siete correcciones. Desde `407868ac7` se reprodujo una segunda llamada al proveedor simulado
    al apagar la acción cuando la lectura devolvía filas, pedía una aclaración o informaba indisponibilidad.
    Con `bd915ef81` los tres casos quedan en una sola llamada y una sola lectura. Al retomar sólo queda
    el aviso de reintento, sin entregar datos personales. Se verificaron también la consulta habilitada,
    el saludo y el sticker. Pasaron 752 pruebas unitarias, 38 de arquitectura y 140 de integración local,
    las dos compilaciones sin avisos y los controles del arnés. La revisión independiente hasta `3e7cb3ff9`
    confirmó el bloqueo al apagar la acción y no encontró una regresión en los cambios de la tarea.
  - La comprobación del acceso al entregar en `3e7cb3ff9` confirmó que WhatsApp bloquea el texto
    personal si se retira la fuente tras la lectura y lo entrega si sigue vigente. El envío anterior
    al proveedor de IA presenta un riesgo separado, registrado más abajo.
- [x] **Tarea 2 · Inicio y respuestas de datos (2, 4 y 5, riesgo de compatibilidad).** Partida `088b36a8c`.
  Si falta una función, explicar qué está disponible sin atribuir la causa a un permiso que no se comprobó.
  Respetar las denegaciones conocidas. En ambos canales responder con el dato y su alcance sin jerga técnica,
  con fechas numéricas según el idioma. Probar resultados completos, parciales y vacíos, repreguntas, cifras,
  períodos y turnos anteriores.
  Preparar la lectura de instrucciones en A y ensayar la selección nueva sin activarla en A. La activación
  de las instrucciones nuevas se agrupa en B al terminar las tareas de esta entrega.
  - En `1a787a599`, `fd4918c57` y `5cd273707` se preparó A para leer `home-system@3` y
    `capabilities-v1@2` en ambos idiomas. Los turnos nuevos siguen usando las versiones 2 y 1,
    respectivamente. Se reprodujeron los fallos de lectura y composición. Pasaron 1.045 pruebas de
    aplicación, 43 de arquitectura y 153 de integración local, las dos compilaciones sin avisos y los
    controles del arnés. El proveedor simulado permitió comprobar las instrucciones enviadas y la
    recuperación de los turnos. La revisión independiente de A no encontró impedimentos para seguir.
    En B comprobar los dos sentidos de lectura, incluido el apagado en WhatsApp con las instrucciones
    nuevas, y revisar las versiones esperadas en `HomeRunner` y `FormLoadOracle`. La calidad de las
    respuestas generadas queda para el examen con IA real.
  - Observaciones previas de la revisión, sin ampliación de acceso. Un turno de WhatsApp con un sello
    incoherente puede aceptar instrucciones de Inicio, aunque la captura normal nunca los cruza. Tras
    una lectura de MCP en Inicio puede quedar la instrucción de una consulta que ya no se puede ejecutar.
    Evaluar por separado el rechazo de ese sello y el retiro del texto al restringir las herramientas.
- [x] **Tarea 3 · Formularios y horarios (3 y 6).** Partida `7a2f0da0b`.
  Ante un pedido genérico sin formularios disponibles, avisarlo sin preguntar cuál quiere. Conservar el
  pedido faltante si nombra uno y el comportamiento con uno o varios candidatos. Distinguir horario
  general, día concreto, fecha especial y horario sin confirmar. Conservar las instrucciones de los
  turnos anteriores y preparar la lectura en A sin adelantar la activación de B.
  - En `7ed7b1b79` y `cdb30d41d` A lee `whatsapp.draft-reply@3` y sigue ofreciendo la versión 2.
    Las respuestas específicas requieren agente y redacción autorizada. Sin redacción se conserva
    `cannotHelp` cuando corresponde y sin agente sigue el recorrido anterior. Sólo una lista completa,
    válida y vacía permite afirmar que no hay formularios disponibles para esa persona.
  - Se reprodujeron 11 fallos unitarios y dos rechazos en integración. Pasaron 1.009 pruebas de aplicación,
    37 de arquitectura y 17 de integración local, ambas compilaciones sin avisos y 371 controles del arnés.
    Se probó la composición en ambos idiomas con proveedor simulado. La revisión independiente de A
    no encontró regresiones en las respuestas ni sugerencias. En B comprobar la oferta, la recuperación
    entre versiones, un horario con excepción en la zona local, Atención manual y una sola salida al reintentar.
  - Riesgo previo señalado por lectura, sin reproducir. Si se desactiva la redacción mientras el cierre
    espera el bloqueo del contacto, podría encolarse un texto común ya preparado. Evaluar por separado
    la vigencia de la autorización al aplicar el borrador. Es un recorrido distinto de la consulta personal.
- [x] **Tarea 4 · Soporte (7 y 8, riesgo de envío).** Partida `97ce1699e`.
  Resumen fiel y directo para quien confirma, sin «La persona indica que…». Si falta el tipo, preguntar
  si es problema o mejora. Si se conoce, pedir sólo el dato pendiente. Probar cambios, confirmación y
  reintentos sin efectos duplicados ni envíos reales. A conserva las propuestas anteriores y prepara
  la lectura de las nuevas. La activación queda en B.
  - En `a95aaa94b` y `7450ce0a2` A sigue ofreciendo `helpdesk.propose-request@1` y puede recuperar
    también la versión 2. En la nueva versión se pide un resumen directo y, si faltan tanto el tipo
    como el detalle, se pregunta primero por el tipo. Se reprodujeron los rechazos entre versiones.
    Pasaron 745 pruebas seleccionadas, ambas compilaciones sin avisos y los controles del arnés.
    Se probaron cambios y confirmación en ambos idiomas, con una sola creación al repetir el toque.
    Los proveedores fueron simulados. La revisión independiente confirmó la lectura de ambas versiones
    y no encontró regresiones que impidan preparar B.
  - Dos límites anteriores señalados por lectura. Mientras se corrige un pedido, el botón de la última
    propuesta completa puede seguir vigente hasta que se presente otra completa. Si se quita el permiso
    de Soporte después de encolar una vista previa, esa vista podría enviarse. Crear vuelve a comprobar
    el permiso. Evaluar aparte cualquier cambio de estas reglas.

**Activación y compatibilidad en local.** Partida `6da7c3c8e`. El código de A termina en `7450ce0a2`.

- [x] Preparar B con `home-system@3`, `capabilities-v1@2`, `whatsapp.draft-reply@3` y
  `helpdesk.propose-request@2` para los turnos nuevos. Conservar los anteriores y ajustar las pruebas y el arnés.
  - B (`d8dfabfb0`) activa las cuatro versiones en un solo cambio sobre A (`8746320c7`).
    Tras reproducir las cuatro diferencias de selección pasaron 1.526 pruebas unitarias, 27 de arquitectura,
    265 casos distintos de integración local y 371 controles del arnés. Las dos compilaciones terminaron
    sin advertencias. Se usaron proveedores simulados.
- [x] Desde `d8dfabfb0`, comprobar que B retome turnos de A y que A retome turnos de B sin cambiar su versión ni repetir
  efectos. Incluir Inicio, apagado de la consulta, horarios en la zona local, Formularios, Atención manual,
  Probar y Soporte. En Soporte probar Crear de una propuesta ya reemplazada, dos toques distintos de
  la vigente y permisos retirados entre la propuesta y el toque.
  - Pasaron 23 cruces de A a B y 23 de B a A en procesos separados sobre las mismas filas de PostgreSQL
    local, además de 644 controles individuales. Se conservaron las instrucciones de cada turno. Apagar la
    consulta tras la lectura impidió enviar el resultado al proveedor simulado. La excepción de horario
    respetó la fecha local. Atención manual y Probar no enviaron mensajes.
  - Crear rechazó la propuesta reemplazada. Dos toques distintos en la vigente generaron un solo pedido.
    Sin permiso no se creó ninguno. En automático el actor y el destinatario son la misma cuenta. En
    Probar se retiró el permiso a cada uno por separado. Los servicios externos fueron simulados.
- [x] Desde `366c04bfd`, revisar el conjunto de los dos cortes y los consumidores del front antes de pedir autorización.
  - El 01/01/2027 la revisión independiente contrastó la versión publicada (`41d5c10bc`), A, B, el front
    (`22450151b`) y las pruebas de compatibilidad. No encontró regresiones materiales nuevas. Las ocho
    correcciones están listas para revisión local. Falta evaluar la calidad de las respuestas con IA real.
    La publicación de ambos paquetes queda pendiente por el riesgo de privacidad que sigue.

**Privacidad de las consultas, autorizada el 01/01/2027.** Con dos bases habilitadas y la acción activa,
se retiró la base consultada tras leerla y antes de llamar otra vez a la IA. En una prueba aislada de
`3e7cb3ff9` con PostgreSQL local, el módulo de Bases externas rechazó el recibo de esa base y aceptó
el de la otra. El cuarto pedido al proveedor simulado aún incluyó la fila ficticia de la base retirada.
WhatsApp sólo envió el aviso de derivación. El control con ambas bases vigentes entregó la respuesta.
El recorrido ya existía en `838973e0c` según la lectura del código. No se probaron servicios reales.
La revisión confirmó por lectura que el problema estaba en las dos versiones originales de A y B.
Se reprodujo con datos ficticios en Inicio y WhatsApp. Cada vez que se vayan a enviar datos
a la IA, verificar el permiso y comprobar que siga vigente la misma versión de la conexión que los aportó.
Si se perdió el acceso, impedir que salgan los datos. Si se conserva, entregar una sola respuesta.
Proteger ambos paquetes y repetir los cruces con las versiones corregidas, incluida la vuelta de B a A.

El titular pidió corregir y revisar en local y priorizar el inicio de una prueba con hasta dos usuarios
por instalación. Los inconvenientes esporádicos que no afecten el acceso, los datos ni el uso habitual
se registran para después. No hace falta completar el resto del plan para probar formularios.

- [x] **Privacidad en Inicio y WhatsApp, riesgo de datos.** Partida `b05d75830`. Reproducir con dos bases
  y proveedor simulado. Antes de enviar cada continuación, pedir al dueño de la lectura que valide el
  recibo correspondiente. Probar retiro, cambio de revisión, pérdida de permiso, aclaración y reintento.
  Verificar los pedidos al proveedor y la entrega, con acceso vigente y sin él.
  - Con `39d2a2794` y `fa75c0e84` se valida el recibo antes de cada continuación de la consulta.
    Al retirar la base elegida o cambiar su revisión ya no se envió el cuarto pedido al proveedor
    simulado. Con el acceso vigente se entregó una sola respuesta. Se probaron también el cambio de
    códigos al aclarar, la pérdida de permiso y los reintentos. De los 19 casos nuevos de integración,
    13 fallaban antes del arreglo. Pasaron 770 pruebas unitarias, 63 de arquitectura, 76 de integración
    local y 371 controles del arnés. Ambas compilaciones terminaron sin advertencias.
- [x] Desde `fa75c0e84`, revisar de forma independiente la protección en ambos canales, los datos
  que llegan al proveedor y la entrega única con acceso vigente.
  - La revisión confirmó la protección antes de enviar a la IA y no encontró regresiones en el arreglo.
    Señaló por lectura un riesgo anterior en Inicio. Si se retira la base mientras la IA prepara la
    respuesta final y queda otra activa, el cierre podría mostrar el texto y las filas de la base retirada.
    Se puede probar Formularios con las consultas personales deshabilitadas.
- [x] **Entrega en Inicio, primera vuelta de privacidad.** Desde `6ed48b540`, reproducir y corregir
  si corresponde. Al cerrar, comprobar que siga vigente el acceso a los datos consultados. Verificar el
  detalle y el historial, el consumo, la repetición del mismo pedido y la aclaración con códigos retirados.
  Con acceso vigente conservar la respuesta única. No modificar el historial publicado con acceso válido.
  - En `dcc3dd977` fallaron tres de los seis casos nuevos. El detalle y el historial mostraban datos si
    se retiraba la base, cambiaba su revisión o se retiraba un código de la aclaración mientras la IA
    respondía. Con `4e9ecafe7` Inicio comprueba el recibo al cerrar y conserva el consumo sin mostrar esos
    datos. Con acceso vigente entrega una vez y conserva el historial válido. Pasaron 905 pruebas unitarias,
    60 de arquitectura, 170 de integración local y 371 controles del arnés con proveedores simulados.
    Ambas compilaciones terminaron sin advertencias.
- [x] Desde `4e9ecafe7`, revisar de forma independiente el cierre de Inicio y comprobar que se mantienen
  los controles previos al envío a la IA y a la entrega en WhatsApp.
  - La revisión por lectura confirmó los controles y no encontró impedimentos para preparar A y B.
    Para después del piloto queda distinguir en las métricas los pasos reservados de los envíos efectivos.
- [x] Desde `c86a5ba60`, preparar A y B corregidas sin reescribir el historial. Mantener la protección en
  ambas y conservar las cuatro selecciones de instrucciones de cada una. Probar en cada versión los
  19 casos de privacidad del envío y los seis de entrega en Inicio. Descartar los dos paquetes anteriores.
  - Los cortes locales protegidos son A (`f0a077c99`) y su hija B (`c423f4798`). El árbol de B coincide
    con `fef201977`. En cada versión pasaron 1.687 pruebas unitarias, 91 de arquitectura, 328 de integración
    local y 371 controles del arnés. Los 25 casos de privacidad están incluidos en las de integración.
    Ambas compilaciones terminaron sin advertencias en cada versión. Se usaron proveedores simulados.
- [x] Desde `c423f4798`, repetir los cruces entre los dos paquetes protegidos en ambos sentidos. A los
  23 casos anteriores por sentido, sumar los 19 de envío y los seis de entrega de datos en Inicio.
  - Pasaron los 48 casos de A a B y los 48 de B a A en procesos separados, sobre las mismas filas de
    PostgreSQL local. En cada sentido se comprobaron 22 rechazos esperados. En estas pruebas no hubo
    envíos de datos después del retiro, respuestas indebidas ni altas duplicadas. Los servicios externos
    fueron simulados.
  - Se confirmó la diferencia de métricas en 16 bloqueos por sentido. El sistema registró un paso más
    que los pedidos recibidos por el proveedor simulado. Ese paso se bloqueó antes del envío.
- [x] Desde `e2659cbf0`, revisar de forma independiente el conjunto, los cruces y la vuelta de B a la nueva A.
  - El 01/01/2027 se revisaron por lectura los dos cortes, el front `22450151b` y la evidencia de los
    96 cruces. No se encontraron impedimentos materiales para pedir autorización sólo para A. La
    compatibilidad con la versión publicada y los consumidores del front se comprobó por lectura.
- [x] **Subir A (`f0a077c99`) y preparar las dos publicaciones.** El 01/01/2027 el titular autorizó
  subir sólo A y publicarla en ambas instalaciones si pasaba la corrida conjunta. Pasaron la corrida
  `53201690795` con el front `22450151b` y el seguimiento `53204343646`. Se verificaron el manifiesto
  y la imagen en el registro. Ambas publicaciones seleccionaron el mismo paquete por número de corrida.
- [x] **Publicar A y comprobar las dos instalaciones.** El 01/01/2027 el titular aprobó ambas
  publicaciones y GitHub las terminó en verde. En las dos, A quedó sana con la imagen verificada
  y el 100 % del tráfico. Las revisiones anteriores quedaron inactivas y sin réplicas. Las ocho
  comprobaciones de salud, web y autenticación dieron 200 con el contenido esperado y ambas
  redirecciones a HTTPS funcionaron. Sin inicio de sesión ni consultas a datos reales.
  Desarrollo sigue detenido y sin réplicas. Si se reactiva, verificar también allí la transición.
- [x] **Evaluar B (`c423f4798`) con IA real.** El 01/01/2027 el titular autorizó el examen local con
  datos ficticios. Se usaron pedidos de texto nuevos y archivos de prueba. Se completaron 115 casos
  con `gpt-6.1-sol` y siete operaciones auxiliares de audio e imagen. Pasaron los controles automáticos
  109 casos (Inicio 17/20, WhatsApp 78/81 y Soporte 14/14). Sin envíos reales ni altas en Soporte.
  - En inglés, ante garantía y factura en un mensaje, respondió la garantía y desconoció un tipo de
    factura configurado. En español resolvió ambos pedidos. Con ventas y horario juntos respondió
    sólo ventas en ambos idiomas, según la regla vigente de consulta exclusiva.
  - El control marcó dos fechas correctas y un resumen en inglés que contenía las cantidades y los
    roles esperados. Otros dos casos exigían un horario guardado como texto antiguo sin confirmar.
    Para las cuatro preguntas enlazadas pendientes se prepararon los mismos datos en los campos
    actuales en una copia temporal del arnés. Pasaron las cuatro sin repetir pedidos anteriores.
  - Quedan para seguimiento la respuesta doble en inglés y los controles de fechas, cantidades y
    datos confirmados. Esta muestra no califica un perfil ni acredita la configuración de cada empresa.
- [x] **Subir B (`c423f4798`) y preparar las publicaciones.** El 01/01/2027 el titular autorizó subir B
  y publicarla en las dos instalaciones con la corrida en verde. Pasaron la corrida conjunta
  `53216976752` con el front `22450151b` y el seguimiento `53220610584`. Se comprobaron la integridad
  del paquete, el manifiesto y la imagen en el registro. Ambas publicaciones seleccionaron ese paquete.
- [x] **Activar B y comprobar las dos instalaciones.** El 02/01/2027 terminaron en verde las publicaciones
  `53221112655` y `53221117501`, aprobadas por el titular. Las dos atienden con la misma imagen de B y el 100 %
  del tráfico, sanas y con una réplica. A quedó inactiva, con cero réplicas. Respondieron bien la salud, la web,
  la configuración de ingreso y el rechazo sin sesión. Se repitió el aviso conocido de `libgssapi`. Sin ingreso
  manual ni preguntas al asistente todavía. Volver sólo a A (`f0a077c99`).
- [ ] **Prueba de uso por instalación.** Comprobar la conexión de IA, el agente, la vinculación y los permisos.
  Probar un formulario con datos ficticios y una pregunta habitual cuya respuesta se pueda contrastar.
  Para habilitar consultas con datos reales, verificar además la conexión de la base, la respuesta
  autorizada y el bloqueo sin permiso. Evaluar cada instalación por separado.

En cada tarea, reproducir el problema, verificar el cambio con pruebas seleccionadas y revisar los riesgos.
Conservar las instrucciones ya guardadas. A debe leer las versiones anteriores y las nuevas antes de que B
active las nuevas. Verificar los cruces y hacer una revisión independiente del conjunto. El examen con IA real
requiere autorización aparte, con pedidos nuevos y datos ficticios. Cada subida y publicación requiere su propio
«sí» y la corrida de GitHub en verde. Una vez activa B, volver sólo a la A de este punto.

#### Dónde queda cada cosa

Pedido del titular el 22/12: antes que el plan, el árbol con dónde vive el asistente y qué se crea. Desde
`src/ArquitecturaBase.Application/Modules/`; cada carpeta tiene su par en `Domain` (los datos) y en `Infrastructure` (las tablas). Los
nombres nuevos son provisorios.

```text
ArtificialIntelligence/                 el asistente, uno para la web y WhatsApp
├─ Services/
│  ├─ AiAssistantContextPolicy.cs             ya está   junta lo que la IA va a leer
│  ├─ AiAssistantCapabilityCatalogPolicy.cs   ya está   qué puede hacer cada persona
│  ├─ AiAssistantExecutionService.cs          ya está   le habla a la IA y ejecuta lo que pide
│  ├─ AiBusinessKnowledgePolicy.cs            ya está   los datos de la empresa; los leen los dos canales
│  ├─ Cases/                                  se muda   los casos, hoy en WhatsApp (UA-E4)
│  ├─ ConversationalLoads/                    se muda   la carga conversando, hoy en WhatsApp (UA-E5)
│  └─ Circuits/                               nuevo     el motor de circuitos y sus piezas comunes (CI)
├─ Channels/AiCircuitCapabilitySource.cs      nuevo     ver, explicar y empezar un circuito (CI)
└─ Resources/Assistant.resx                   ya está   las instrucciones que recibe

ExternalDatabases/                      qué significan los datos de la base
├─ Channels/ExternalQueryCapabilitySource.cs       ya está   consulta la base
└─ Services/ExternalDatabaseKnowledgeService.cs    nuevo     diccionario, glosario y valores con nombre (UA-E1)

BusinessForms/                          los formularios
├─ Channels/BusinessFormAssistantCapabilitySource.cs   ya está   qué formularios puede ofrecer
└─ Channels/BusinessFormRulesCapabilitySource.cs       nuevo     qué pasa después de enviar uno (CI)

WhatsApp/                               sólo el canal: recibir, mandar y botones
└─ Services/                                  hoy guarda 48 archivos del segundo asistente
```

La pieza de un circuito que usa un módulo va en ese módulo, un archivo cada una: «Pedir datos» en `BusinessForms`, «Consultar» en
`ExternalDatabases` y «Pasar a una persona» en `WhatsApp`. Entran por un puerto del núcleo, como las capacidades de hoy
([ADR 0056](../decisions/0056-piezas-y-recorridos-en-un-diagrama.md)).

**Lo que se crea,** además de código y pruebas:

| Parte | Tablas | Tareas de fondo | Variables de entorno |
|---|---|---|---|
| Pasos 1 a 3 | 0 | 0 | 0 |
| UA-E1 · Qué significan los datos | 1 | 0 | 0 |
| UA-E2 · Cómo llegó a la respuesta | 0, una columna | 0 | 0 |
| UA-E3 · Consultas verificadas | 1 | 0 | 0 |
| UA-E4 y UA-E5 · Un solo asistente | 1, la del agente; la de la carga se muda | 0 | 0 |
| CI · Circuitos | 3: el circuito, sus versiones publicadas y en qué paso va cada conversación | 1, el recordatorio a las 2 horas de CI8 | 0 |

El recordatorio es un aviso con hora por conversación, como el que hoy cierra un turno sin respuesta (`AiAssistantRepository.AddExpiry`), no
un proceso que consulta en reposo. El cierre a las 24 horas se calcula al leer, y lo viejo lo borra la limpieza que ya existe
(`AiAssistantRetentionJob`). Los topes que se ajustan van a Configuración. **Lo que no esté en esta lista se le muestra antes al titular,
con el porqué.**

#### Los cortes del paso 3

Cada uno va a `main` por separado, con todas las pruebas en verde, y ninguno cambia una respuesta.

- **M1 · El turno de WhatsApp.** Una pieza (`*Policy`) por situación y un solo lugar con el orden en que se prueban. El despacho conserva lo
  común: el bloqueo del contacto, las guardas y un único guardado. Cada situación se sigue reconociendo con el contacto bloqueado; lo
  externo se prepara antes y se aplica adentro, como hoy. Se van las doce llamadas que `WhatsAppAssistantAutomaticPolicy` sólo reenvía, y la
  carga conversando pasa a ser una dependencia declarada.
- **M2 · El turno del motor** (*Pipeline* de etapas fijas, no enchufable). Audio, archivo, lecturas, herramienta externa y cierre dejan de
  convivir en `AdvanceAsync`. Al modelo lo sigue llamando sólo `AiAssistantExecutionService`. La admisión y el contexto se parten igual.
  Que una consulta de datos salga junto con otra respuesta va aparte, al terminar la parte 3 (anotado en el paso 1).
- **M3 · Una sola declaración por función.** Una capacidad ya declara si se ofrece en Inicio (`OfferedInHome`) y qué archivo necesita. Se le
  suma, con un rasgo neutral, si se ofrece en la conversación de un canal y en qué turno. Las dos listas y sus variantes se calculan de ahí.
  Formularios sigue sin nombrar a WhatsApp, y WhatsApp deja de nombrar funciones de Formularios. Las precargas y el cierre son del turno.
- **M4 · Las pantallas del asistente y del chat.** `AiAssistantPage` (150), `useFormComposer` (132), `ChatComposer` (120) y `ChatThread` (119)
  se parten con el mismo criterio.
- **M5 · El armado del formulario de WhatsApp,** aparte, porque no depende de los otros. `WhatsAppFlowCompiler` pasa a una pieza por tipo de
  pregunta. Se comprueba comparando lo que arma antes y después, byte por byte. Lo ya publicado no se vuelve a armar.

Las piezas se llaman de forma explícita, sin una interfaz con muchas versiones: `ResourceLockKeyTests` le daría a cada entrada los bloqueos
de todas, y el orden dejaría de leerse en un solo lugar.

#### Cuándo sale el asistente de WhatsApp

UA1-A lo pide y no se hace en el paso 3, porque antes de UA nadie usaría lo que hay que construir.

- **El agente, en UA-E4.** Esa etapa ya tiene que partir su fila: el perfil vale en los dos canales, y derivar, los botones y los topes
  quedan en WhatsApp (UA2-A).
- **La carga conversando, en UA-E5,** cuando Inicio también cargue. Pide un puerto nuevo: `IStructuredConversationChannel` sólo da un id e
  `IStructuredConversationSource` sólo lee, y hoy la carga se guarda en la misma transacción que la respuesta. Además:
  - suelta la clave foránea al contacto, que alcanza con un despliegue;
  - conserva el propósito del cifrado: con otro, lo guardado se lee vacío y sin error (`WhatsAppChatContent`);
  - decide quién la vence con la IA apagada ([ADR 0040](../decisions/0040-modulos-habilitados-por-instalacion.md)). Hoy lo hace la
    retención de WhatsApp.

#### Cómo se evita que se vuelva a desordenar

- **Límite en la compilación.** CA1502 en 25, como error, y la regla equivalente de `oxlint` en el front. Probado en una copia: lo de hoy
  compila con su lista de excepciones, y una función nueva de 31 caminos corta la compilación.
- **Tope por función.** Esa lista va por archivo (`.editorconfig`), así que sola dejaría crecer lo que ya se pasó. Una prueba guarda el
  número de hoy de cada función pasada, y ese número sólo puede bajar. Se puede medir con `Mono.Cecil`, que ya usan las pruebas de
  arquitectura; cómo contarlo se define en el diseño.
- **Pruebas de arquitectura.** Una capacidad sin su ofrecimiento declarado falla. WhatsApp no nombra capacidades de otro módulo. Una pieza
  no presta sus dependencias por una propiedad.
- **Revisión independiente** de cada corte contra esta lista, por quien no lo programó.

#### Riesgos

- **La firma del pedido.** Incluye el conjunto de capacidades, no su orden. M3 tiene que dar el mismo conjunto, o un reintento durante el
  despliegue se rechaza (I4). El orden tampoco cambia: define lo que se le ofrece al modelo.
- **Lo guardado.** Un turno se reconoce por su lista exacta (`LoadsSpreadsheetOnly`, `LoadsDocumentOnly`, `LoadsConversation`), y la acción
  de un caso está guardada como número. Ningún corte los cambia.
- **Varias sesiones en el mismo checkout.** Mientras dura el paso 3, una sola escribe en estas piezas.

#### Qué no se hace

- Reescribir de cero, ni un motor por canal.
- Corregir una respuesta en el mismo corte que mueve código. Lo raro que aparezca se anota y va aparte.
- Ordenar Formularios ahora. La guarda le frena el crecimiento, y sus reglas se ordenan cuando CI3-B las dibuje.

El ADR de los límites entre canal, asistente y conocimiento es el [0059](../decisions/0059-limites-entre-canal-asistente-y-conocimiento.md).

**Revisada contra el código el 2026-12-22** por un revisor independiente. Corrigió cuándo sale el asistente de WhatsApp, que cada situación
se reconoce con el contacto bloqueado, qué entra en la firma del pedido y el tope por función.
