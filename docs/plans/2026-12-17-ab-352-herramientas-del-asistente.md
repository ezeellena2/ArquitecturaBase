# AB-352 · Preguntas de negocio desde Inicio y WhatsApp

## Entrega del 17/12/2026

El motor de IA usa la conexión verificada de [Bases externas](../features/bases-externas.md#consultas-personales) y el túnel de la instalación. No requiere configurar una herramienta por tabla. Se retiró el servidor de Gestión y la provisión de DAB ([ADR 0053](../decisions/0053-sql-mcp-en-la-replica-de-la-api.md)). AB-357 continúa por separado.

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
