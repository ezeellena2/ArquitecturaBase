# Revisión independiente: lecturas definidas BX y CQ

Fecha: 2026-12-13. Alcance: ADR 0047, apartados BX, CQ y Conectividad, y sus entradas de índice, en el commit `b25d734fb`; el árbol estaba limpio al iniciar. Se contrastaron contratos, servicios, entidades y pruebas mediante lectura estática. No se ejecutaron pruebas ni hay todavía un constructor BX/CQ que permita demostrar su seguridad. Las rutas de evidencia son relativas a la raíz del repositorio.

## Hallazgos

### 1. Bloqueante — una lectura incompleta puede desactivar opciones válidas

**Afirmación:** BX limita filas y bytes y desactiva lo que deja de venir (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:37`, `:52`, `:60`; `docs/plans/2026-10-21-catalogos-con-origenes-externos.md:112`).

**Evidencia:** `src/ArquitecturaBase.Application/Models/StructuredData/StructuredCatalogFeedModels.cs:20` sólo distingue lista y falla, no completitud. `src/ArquitecturaBase.Domain/Modules/BusinessForms/BusinessFormCatalog.Feed.cs:35` trata cada lista exitosa como completa y `:69` desactiva todos los códigos ausentes. Un `TOP` alcanzado o un corte de bytes puede parecer una lectura exitosa, dejar opciones vigentes afuera y alterar formularios. Además `BusinessFormCatalog.cs:9` fija 10.000 opciones, pero `BusinessFormCatalog.Feed.cs:45` cuenta también los códigos históricos inactivos: una lista con menos de 10.000 actuales puede agotar el cupo por recambio.

**Cambio propuesto:** exigir lectura completa antes de aplicar diferencias, detectar el desborde leyendo al menos una fila adicional y tratarlo como falla sin modificar la copia; definir lo mismo para bytes, duplicados, nulos y conversiones. Explicitar que el límite incluye históricos, cómo se recupera un catálogo que lo alcanza y probar 10.000, 10.001 y recambio de códigos. No truncar una lista que se presenta como completa.

### 2. Bloqueante — no está definido el ciclo de vida del catálogo huérfano

**Afirmación:** cada lectura aparece como `External`, lo que deja de venir se desactiva y una falla conserva la copia (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:58`; `:68`; `docs/plans/2026-10-21-catalogos-con-origenes-externos.md:125`).

**Evidencia:** `FormCatalogFeedService.cs:25` y `:141` trabajan sólo con claves declaradas por feeds instalados; al desaparecer una declaración no se visita ni se marca el catálogo guardado. `:77` y `:120` registran fallas sólo para claves que siguen declaradas; `BusinessFormCatalog.Feed.cs:69` desactiva **opciones** ausentes de una respuesta exitosa, no catálogos cuyo feed desapareció. Sin módulo no existe el feed (`src/ArquitecturaBase.Application/Interfaces/Channels/IStructuredCatalogFeed.cs:8`).

**Cambio propuesto:** decidir explícitamente por separado qué pasa al borrar o deshabilitar la lectura, pausar la conexión, apagar el módulo y fallar temporalmente la conexión: estado visible, uso de la última copia, conservación de referencias y modo de reactivación. Mantener declarada la lectura cuando corresponda informar falla; si se permite borrarla, definir cómo se marca la copia sin acoplar Formularios a otro módulo. Probar cada transición y los formularios que ya la usan. No presentar la desactivación automática como comportamiento existente.

### 3. Importante — la segunda familia ya comparte cupo y puede quedar invisible

**Afirmación:** CQ plantea hasta cuatro por familia y propone compartir el límite sólo si no entran (`docs/plans/2026-10-21-casos-del-asistente.md:73`).

**Evidencia y cuenta:** para Inicio sin adjunto, con IA, Formularios y MCP habilitados, todos los permisos relevantes y perfil apto, hay cinco consultas fijas (`src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantChannelPolicy.cs:11`, `:32`); seis de Formularios: dos lecturas y dos propuestas de autoría (`src/ArquitecturaBase.Application/Modules/BusinessForms/Channels/BusinessFormAuthoringAssistantCapabilitySource.cs:38`) y lectura de metadatos más propuesta de filtros (`BusinessFormCatalogAssistantCapabilitySource.cs:20`); una terminal `assistant_answer` (`AiAssistantChannelPolicy.cs:13`, `:37`); y hasta cuatro ofertas MCP: **5 + 6 + 1 + 4 = 16**. La propuesta de importar planilla exige adjunto (`BusinessFormAuthoringAssistantCapabilitySource.cs:50`) y las externas sólo se ofrecen sin adjunto (`AiAssistantCapabilityCatalogPolicy.cs:174`). Permisos, módulos y perfil pueden reducir la cuenta. Las familias son marcadores, no definiciones enviadas: el armado expande sólo ofertas (`AiAssistantContextPolicy.cs:142`, `:155`).

El cupo **ya es global**, `min(4, 16 - terminales - capacidades no externas)` (`AiAssistantCapabilityCatalogPolicy.cs:36`, `:132`, `:141`). Las familias se recorren en orden y se corta al llenarlo (`:151`); Inicio ordena por ID (`AiAssistantChannelPolicy.cs:35`), por lo que `externaldb.read` precedería a `mcp.tool` y cuatro lecturas elegibles podrían desplazar todas las MCP. La segunda familia entra como registro, pero no tiene garantizada ninguna oferta: nunca entran cuatro más cuatro.

**Cambio propuesto:** corregir el cálculo y documentar el límite compartido y el criterio de selección; decidir cómo evitar la exclusión silenciosa entre familias y probar ambos órdenes, permisos insuficientes, cupo lleno y turnos sellados. Reusar el límite global existente antes de crear otro mecanismo de reparto.

### 4. Importante — autorización de lectura y exposición al proveedor de IA insuficientemente especificadas

**Afirmación:** un administrador con `externaldatabases.manage` elige columnas; cada consulta se habilita con un permiso y el modelo recibe su resultado (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:29`, `:73`).

**Evidencia:** el permiso de configuración de conexión existe en `src/ArquitecturaBase.Api/Modules/ExternalDatabases/Controllers/ExternalDatabasesController.cs:36`; el adaptador MCP vuelve a validar permiso, estado y selección inmediatamente antes de invocar (`src/ArquitecturaBase.Application/Modules/Mcp/Channels/McpAssistantCapabilitySource.cs:60`, `:132`). La ejecución envía el resultado de herramienta al proveedor (`src/ArquitecturaBase.Application/Modules/ArtificialIntelligence/Services/AiAssistantExecutionService.cs:324`; `AiAssistantContextPolicy.cs:163`). El permiso del empleado no limita por sí solo qué columnas puede leer el administrador en la previsualización ni qué datos se remiten y conservan fuera de la base de origen. La instrucción en una fila sigue siendo no confiable: marcarla no garantiza que el modelo la ignore.

**Cambio propuesto:** precisar quién puede ver metadatos y muestras y aprobar la salida al proveedor, mostrar columnas y ejemplos antes de habilitar, y advertir que los valores seleccionados se envían al modelo y quedan sujetos a las reglas de conversación/proveedor. Exigir revisión vigente de lectura y conexión, permiso efectivo y selección sellada al ejecutar, como MCP; prohibir columnas no aprobadas también en muestras de CQ. Probar revocación y cambios entre oferta y ejecución, y evaluar en el arnés instrucciones hostiles sin presentar el marcador como garantía absoluta.

### 5. Importante — falta concretar la clave dinámica y los límites del mapeo

**Afirmación:** la clave se deriva de la lectura y permanece estable al renombrarla (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:58`).

**Evidencia:** el contrato admite hasta 32 caracteres minúsculos (`src/ArquitecturaBase.Application/Models/StructuredData/StructuredCatalogFeedModels.cs:3`), y la columna tiene longitud 32 (`src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Configurations/BusinessFormCatalogConfiguration.cs:31`). Un GUID en formato `N` ya ocupa 32, de modo que agregarle un prefijo lo excede. Las claves deben ser únicas entre feeds (`FormCatalogFeedService.cs:141`). Los códigos se comparan sin distinguir mayúsculas (`BusinessFormCatalog.Feed.cs:39`) y la persistencia limita código a 80 y valor a 64 (`src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Persistence/Configurations/BusinessFormCatalogItemConfiguration.cs:13`).

**Cambio propuesto:** fijar codificación, espacio de nombres y longitud exactos, unicidad y comportamiento ante colisión, recreación y borrado, sin truncar identificadores; validar el contrato completo antes de guardar. Definir normalización y errores para código, valor, textos y campos, inclusive duplicados que difieren sólo en mayúsculas; testear que un error conserva la copia. No suponer que todos los tipos SQL son representables sin pérdida.

### 6. Importante — «Actualizar ahora» necesita contrato HTTP y concurrencia definidos

**Afirmación:** se agrega para todo `External`, con la misma reserva y lock (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:68`).

**Evidencia:** el job reserva, lee y aplica en ámbitos separados (`src/ArquitecturaBase.Infrastructure/Modules/BusinessForms/Workers/FormCatalogFeedJob.cs:26`); `FormCatalogFeedService.cs:21`, `:72`, `:91`, `:132` usa lease de dos minutos y lock de clave y catálogo. No recibe revisión esperada ni un token de dueño de reserva al aplicar; un lector que termine después de vencer la reserva podría aplicar sobre otro más reciente. El patrón HTTP de modificación exige `CatalogsManage` y `WritePolicy` (`src/ArquitecturaBase.Api/Modules/BusinessForms/Controllers/FormCatalogsController.cs:49`); el inventario explícito está en `tests/ArquitecturaBase.Api.IntegrationTests/Contracts/ExplicitRouteInventoryTests.cs:13`.

**Cambio propuesto:** especificar ruta MVC, permiso, límite de pedidos, respuesta ante reserva ocupada, revisión esperada y 409, y tratamiento de origen ausente. Reusar la reserva y locks existentes, pero impedir que una lectura vencida o basada en una definición modificada sobrescriba otra: verificar revisión/identidad de reserva al aplicar, con prueba de carrera proporcionada al efecto. Incorporar la ruta al inventario y probar autorización, límite y concurrencia.

### 7. Importante — el SQL seguro requiere contratos y pruebas más precisos

**Afirmación:** identificadores de metadatos entre corchetes con `]` duplicado, valores parametrizados y comodines escapados (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:44`, `:82`).

**Evidencia:** hoy `SqlClientExternalDatabaseConnector` implementa la conexión y prueba de permisos (`src/ArquitecturaBase.Infrastructure/Modules/ExternalDatabases/Sql/SqlClientExternalDatabaseConnector.cs:13`, `:130`), no el generador propuesto. `ExternalDatabaseSqlServerTests.cs:7` existe y es integración del conector; no demuestra el SQL todavía inexistente. Un metadato sigue siendo texto externo: los parámetros no protegen identificadores y `LIKE` da significado especial a `%`, `_`, `[` y al carácter elegido como escape.

**Cambio propuesto:** fijar un escape de `LIKE` explícito y escapar primero su propio carácter, además de `%`, `_` y `[`, con `ESCAPE`; construir cada componente del identificador por separado, duplicando `]`, sin concatenar valores. Definir lista de tipos SQL admitidos, conversión sin pérdida, `NULL`, operador por tipo, tamaño y collation; fallar cerrado si la columna o su autorización cambia. Cubrir nombres hostiles, valores de inyección, comodines literales, permisos de objeto y columna, vista y cambios de esquema en SQL Server real en contenedor. La comprobación previa de metadatos no elimina por sí sola una carrera con DDL: la ejecución también debe fallar de forma segura.

### 8. Importante — el I4 de los campos no garantiza compatibilidad de datos persistidos

**Afirmación:** BX2 lee los campos nuevos un despliegue antes de que BX3 los escriba (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:91`; `docs/plans/2026-10-21-catalogos-con-origenes-externos.md:161`).

**Evidencia:** el puerto actual es un intercambio en proceso, sin campos (`StructuredCatalogFeedModels.cs:8`, `:15`); Formularios aplica y persiste los datos (`FormCatalogFeedService.cs:106`). I4 se refiere a valores y formatos persistidos y a imágenes viejas durante el despliegue o rollback (`docs/guides/despliegue.md:49`), no sólo a invocar un método nuevo.

**Cambio propuesto:** identificar tablas, DTO, serializaciones y consumidores del front afectados; migrar aditivamente y desplegar primero lectores que toleren los nuevos datos persistidos y su ausencia, luego habilitar escrituras. Probar despliegue mixto y rollback dentro de la ventana pertinente. Para CQ, registrar sin ofrecer primero es coherente, pero verificar además la lectura y clasificación de sellos de turnos (`AiAssistantCapabilityCatalogPolicy.cs:45`).

### 9. Menor — creación inmediata y reintentos están descriptos de forma imprecisa

**Afirmación:** al guardar la lectura aparece el catálogo y no hay reintentos (`docs/plans/2026-10-21-catalogos-con-origenes-externos.md:112`; `docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:68`).

**Evidencia:** el catálogo se crea recién al aplicar la primera lectura exitosa (`FormCatalogFeedService.cs:106`); el job revisa cada cinco minutos (`FormCatalogFeedJob.cs:65`) y una falla vuelve a quedar elegible a los 15 minutos (`FormCatalogFeedService.cs:22`, `:67`). Eso no es una operación durable con reintentos de efecto externo, pero sí una nueva lectura programada.

**Cambio propuesto:** decir si guardar dispara una lectura o si la creación es eventual y qué se muestra ante falla; distinguir la siguiente sincronización periódica del reintento durable que ADR 0018 descarta.

### 10. Menor — atribución excesiva a ADR previos y estado de decisiones

**Afirmación:** ADR 0019 y 0042 prohíben que el modelo elija tabla o columnas (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:110`); BX1–BX3 y CQ1–CQ2 se presentan como alternativas pendientes (`docs/plans/2026-10-21-catalogos-con-origenes-externos.md:133`; `docs/plans/2026-10-21-casos-del-asistente.md:77`).

**Evidencia:** ADR 0019 restringe la consulta configurable a `Catalogs.Query` y vistas inventariadas (`docs/decisions/0019-sql-de-configuracion-acotado-a-catalogos.md:15`); ADR 0042 gobierna herramientas MCP y sus esquemas aprobados (`docs/decisions/0042-conexiones-mcp-gobernadas-para-el-asistente.md:38`). La prohibición para esta nueva lectura es una decisión apropiada de 0047, no una prohibición textual general de ambos. A la vez, 0047 ya expresa como decisión ubicación, frecuencia y truncado que BX deja abiertos (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:58`, `:66`, `:68`). El índice de CQ presenta WhatsApp como futuro aunque CQ2 ofrece también nunca (`docs/plans/README.md:33`).

**Cambio propuesto:** atribuir la restricción a 0047 y citar los antecedentes por su alcance real; marcar sus puntos como propuestas sujetas a BX/CQ, o retirar alternativas que ya se hayan decidido. Alinear el índice de CQ con esa incertidumbre.

### 11. Menor — evitar mecanismos y generalizaciones anticipados

**Afirmación:** la propuesta reutiliza el feed y la familia externa (`docs/decisions/0047-lecturas-definidas-sobre-bases-externas.md:58`, `:73`).

**Evidencia:** `IStructuredCatalogFeed` ya ofrece lecturas y preparación (`IStructuredCatalogFeed.cs:10`); `FormCatalogFeedService.cs:21` ya tiene programación, reserva, locks y falla; el motor ya impone el cupo global y aislamiento entre ámbitos (`AiAssistantCapabilityCatalogPolicy.cs:145`; `AiAssistantExecutionService.cs:188`). El conector ya aplica política de destino, credencial, TLS y límites (`SqlClientExternalDatabaseConnector.cs:130`, `:196`).

**Cambio propuesto:** extender estos mecanismos para el consumidor real y extraer la apertura de conexión común si hace falta, sin segundo scheduler, cola durable, registro de estrategias para motores futuros ni abstracción por entidad. El adaptador, la consulta de metadatos y el compilador sí tienen consumidores concretos en BX/CQ; no son por sí mismos sobrediseño. Si se agrega un límite configurable por familia, justificarlo como administración de habilitaciones, separado del cupo global de ofertas existente.

## Confirmado correcto

- Existen `IStructuredCatalogFeed`, `StructuredFeedCatalog` y `StructuredFeedItem` con máximo 30 (`IStructuredCatalogFeed.cs:10`; `StructuredCatalogFeedModels.cs:8`, `:15`); `FormCatalogFeedJob` y `FormCatalogFeedService` existen y copian catálogos `External` diariamente con revisión periódica y reserva (`FormCatalogFeedJob.cs:56`; `FormCatalogFeedService.cs:18`, `:21`). ARCA implementa el feed en `src/ArquitecturaBase.Application/Modules/Arca/Channels/Invoicing/ArcaStructuredCatalogFeed.cs`.
- Existen `IAssistantCapabilitySource.ListExternalToolsAsync` (`src/ArquitecturaBase.Application/Interfaces/Channels/IAssistantCapabilitySource.cs`), `ExternalToolFamily`, `OfferedInHome` y `AssistantExternalToolOffer` (`src/ArquitecturaBase.Application/Models/Assistant/AssistantCapabilityModels.cs:27`, `:99`), y `McpAssistantCapabilitySource` (`src/ArquitecturaBase.Application/Modules/Mcp/Channels/McpAssistantCapabilitySource.cs:30`). Hay exclusión entre externas, lecturas sensibles y propuestas, una tanda externa y marcado de resultado (`AiAssistantExecutionService.cs:148`, `:188`, `:324`); `AiAssistantExecutionServiceTests.cs:141` prueba cruces y una tanda.
- `IsReadableAt` exige conexión activa y prueba exitosa vigente (`src/ArquitecturaBase.Domain/Modules/ExternalDatabases/ExternalDatabaseConnection.cs:81`); el conector SQL y `ExternalDatabaseSqlServerTests` existen. Eso no demuestra aún la corrección de los componentes propuestos.
- Los puertos neutrales en `Application/Interfaces/Channels`, sus modelos neutrales y los adaptadores propietarios permiten que Formularios e IA no referencien ExternalDatabases; `tests/ArquitecturaBase.ArchitectureTests/ModuleBoundaryTests.cs:61`, `:99` comprueba límites de dependencias. Los puertos de metadatos y ejecución pertenecen a `Application/Modules/ExternalDatabases/Interfaces`, según su función, no al núcleo.
- El enfoque de un motor de IA y adaptadores se alinea con ADR 0020; SQL construido con operadores cerrados y valores parametrizados es compatible con el objetivo de ADR 0019 sin ampliar `Catalogs.Query`; la prueba vigente y túnel siguen ADR 0041; el aislamiento de herramientas sigue ADR 0042; leer y conservar la copia ante falla es proporcionado a ADR 0018. Son condiciones de diseño, sujetas a las pruebas y precisiones anteriores.
- Conectividad remite al túnel y al módulo existente, y los índices identifican 0047 como propuesta (`docs/plans/2026-10-21-catalogos-con-origenes-externos.md:70`; `docs/decisions/README.md:70`). No se detectó necesidad actual de un servidor MCP delante de SQL ni de una estrategia para otros motores.

## Verificación de Claude Code y cambios aplicados (2026-12-13)

Cada hallazgo se contrastó con el código antes de tocar la propuesta; los once se confirmaron. Lo que cambió en el
[ADR 0047](../decisions/0047-lecturas-definidas-sobre-bases-externas.md), la sección BX de la
[hoja de ruta de catálogos](../plans/2026-10-21-catalogos-con-origenes-externos.md#origen-base-externa-bx-2026-12-13) y la
sección CQ del [plan del asistente](../plans/2026-10-21-casos-del-asistente.md#consultas-a-la-base-de-la-empresa-cq-2026-12-13):

| Hallazgo | Comprobado en | Cambio |
| --- | --- | --- |
| 1. Lectura incompleta | `BusinessFormCatalog.Feed.cs:35-74` aplica toda lista como entera y desactiva lo que falta; `:46` cuenta las inactivas en el tope | Una lectura es completa o es una falla (una fila más que el tope, bytes, conversiones). El contrato del puerto lo dice. Al aplicar se borran las inactivas que nunca se usaron con el índice del ADR 0044; si con las usadas no entra, `TooManyItems` sin tocar la copia |
| 2. Catálogo huérfano | `FormCatalogFeedService.cs:25-42` y `:141-149` sólo recorren claves declaradas | Ciclo de vida en el punto 4 del ADR: falla, lectura desactivada y conexión pausada muestran el motivo; lectura borrada o módulo apagado quedan «Sin origen», calculado al leer y válido también para ARCA. Decisión nueva BX4 |
| 3. Cupo compartido | `AiAssistantCapabilityCatalogPolicy.cs` (`MaximumExternalTools`, cálculo de `capacity` y recorrido por familia); orden por Id en el constructor | Se documenta el cupo único de cuatro, contado con todo prendido (5 + 6 + 1 = 12), y el motor pasa a alternar entre familias. Se retiró el «A verificar» |
| 4. Autorización y exposición | `McpAssistantCapabilitySource` revalida antes de invocar; el resultado va al proveedor | Revalidación antes de ejecutar, metadatos y filas de ejemplo sólo con `externaldatabases.manage` y sólo de las columnas elegidas, aviso de que los valores van al proveedor, y la marca de dato no confiable sin presentarla como garantía |
| 5. Clave y mapeo | Clave de 32 en el puerto y en la columna; código 80 y valor 64 en `BusinessFormCatalogItemConfiguration.cs:13-14`; duplicados sin mayúsculas en `BusinessFormCatalog.Feed.cs:40` | `extdb.` más 16 hexadecimales (22), índice único y fija desde que se crea; reglas de código, valor, nulos y duplicados; lista cerrada de tipos SQL admitidos |
| 6. «Actualizar ahora» | `FormCatalogFeedService.cs:91-130` aplica sin comprobar la reserva | Ruta, permiso, límite, 409 y la reserva como ficha al aplicar, también para la lectura programada |
| 7. SQL seguro | El constructor todavía no existe | Identificadores por partes, escape de `LIKE` con `ESCAPE '\'` y el propio carácter primero, operadores por tipo y falla cerrada ante un cambio de esquema durante la ejecución |
| 8. I4 de los campos | `FieldsJson` y `FieldValuesJson` ya existen para Manual | BX-E2 lee campos en `External` en todo lo persistido y en el front un despliegue antes de que BX-E3 los escriba, sin volver atrás después; la capacidad se registra antes de ofrecerse |
| 9. Creación y reintentos | El catálogo nace con la primera lectura que funciona; la falla vuelve a leerse a los 15 minutos | El recorrido dice «hasta 5 minutos» y distingue la pasada programada del reintento durable |
| 10. Atribución | ADR 0019 y 0042 por su alcance real | La restricción es de este ADR, en la línea de esos dos; los puntos que dependen de BX1 a BX4 y CQ1 lo dicen; el índice de CQ deja WhatsApp como decisión |
| 11. Sobrediseño | — | Sin otro programador, cola durable ni registro de estrategias; el máximo de lecturas habilitadas se separa del cupo de ofertas |

Además, las etapas pasaron a llamarse BX-E0 a BX-E4 y CQ-E0 a CQ-E3, para no confundirlas con las decisiones BX1 a BX4 y
CQ1 a CQ2.
