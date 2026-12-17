# ADR 0047: lecturas definidas sobre bases externas, para catálogos y para el asistente de Inicio

## Estado

Actualización del 16/12/2026. El [ADR 0051](0051-consultas-estructuradas-del-asistente.md) implementa la primera lectura parametrizada desde Inicio y el informe personal de empleados vinculados. Los puntos de esta propuesta sobre catálogos, pantalla de configuración y atención de clientes externos siguen pendientes.

**Propuesta**, 2026-12-13. Sale de la [hoja de ruta de catálogos](../plans/2026-10-21-catalogos-con-origenes-externos.md#origen-base-externa-bx-2026-12-13)
(BX, AB-351) y de las [consultas a la base de la empresa](../plans/2026-10-21-casos-del-asistente.md#consultas-a-la-base-de-la-empresa-cq-2026-12-13)
(CQ, AB-352). Completa el punto 6 del [ADR 0041](0041-bases-externas-de-solo-lectura-por-tunel.md): el primer consumidor
fija la forma de las lecturas y sus consultas parametrizadas. Se apoya en el [0018](0018-robustez-proporcional-al-efecto.md),
el [0019](0019-sql-de-configuracion-acotado-a-catalogos.md), el [0020](0020-motor-unico-de-ia-con-capacidades.md), el
[0042](0042-conexiones-mcp-gobernadas-para-el-asistente.md) y el [0044](0044-indice-de-referencias-de-catalogos-y-locks-por-definicion.md).

Los puntos 3 a 6 siguen la opción recomendada de las decisiones BX1 a BX4 y CQ1; si el titular elige otra, cambian. Una revisión
independiente del mismo día ([informe](../reviews/2026-12-13-codex-lecturas-definidas-bx-cq.md)) encontró once huecos; se
verificaron contra el código y están incorporados.

## Contexto

El módulo `ExternalDatabases` da de alta, guarda y prueba conexiones de sólo lectura a SQL Server por túnel, pero no lee
datos de negocio. Dos consumidores necesitan esos datos:
- **los catálogos:** las listas que ya viven en el ERP de la empresa (proveedores, campos, lotes, clientes por vendedor),
  copiadas a nuestra base como hoy se copian las listas de ARCA (`External`);
- **el asistente de Inicio:** consultas en vivo que un empleado con permiso hace en el chat (el stock de un artículo, los
  pedidos de un cliente).

Hay cuatro condiciones:
- nadie escribe SQL, ni el usuario ni el modelo. El 0019 deja la consulta configurable sólo para `Catalogs.Query` sobre
  vistas propias, y el 0042 da al modelo sólo esquemas aprobados; este ADR sigue la misma línea para la base del cliente;
- nada por cliente ni por ERP en el código;
- el núcleo no nombra al módulo, y los formularios y la IA no lo referencian;
- el contacto de WhatsApp es un interlocutor externo: no recibe lo que se le permite a un empleado.

## Decisión

1. **Una sola pieza: la lectura definida** (`ExternalDatabaseRead`, entidad del módulo `ExternalDatabases`, patrón Query
   Object). La arma un administrador con `externaldatabases.manage` eligiendo de listas, nunca escribiendo texto:
   - la conexión;
   - una tabla o vista que el login puede leer, tomada de los metadatos de esa base (`sys.objects`, `sys.columns` y
     `HAS_PERMS_BY_NAME`);
   - las columnas, de los tipos admitidos (abajo);
   - filtros fijos, sobre una columna, con un operador que corresponde a su tipo y un valor tipado: `=` y `≠` en todos;
     `<`, `≤`, `>` y `≥` en números y fechas; vacío y no vacío (`IS NULL`, `IS NOT NULL`) en todos;
   - el orden y el tope de filas;
   - su uso: **catálogo** (qué columna es el código, cuál el texto, cuál el valor y cuáles van como campos) o **asistente**
     (sus parámetros, su descripción y su permiso, en el punto 5).

   **Tipos admitidos**, los que pasan a un tipo nuestro sin pérdida:
   - texto: `char`, `varchar`, `nchar`, `nvarchar` (sin `max`) y `uniqueidentifier` (en la forma `D`) a `Text`;
   - enteros: `tinyint`, `smallint`, `int` y `bigint` a `Integer`;
   - decimales exactos: `decimal`, `numeric`, `money` y `smallmoney` a `Decimal`;
   - `date` a `Date`, y `bit` a `Boolean`;
   - `datetime`, `datetime2` y `smalldatetime` sólo como columna que se muestra en una consulta del asistente, en texto
     ISO 8601, nunca como código, valor, campo ni filtro;
   - el resto (`float`, `real`, los `max`, `xml`, binarios, `sql_variant`, `time`, `datetimeoffset`) no se ofrece.

   Las comparaciones usan la intercalación de la columna en el servidor. Se guarda con revisión y 409 ante un conflicto,
   como la configuración interna (ADR 0018). Sin joins: si hace falta cruzar tablas, el administrador de esa base crea una
   vista y la lectura la elige.

2. **El servidor compila la lectura a un solo `SELECT` y lo corre cerrado.** Un constructor de Infrastructure (Builder)
   arma `SELECT TOP (@limit) … FROM … WHERE … ORDER BY …`:
   - cada parte de un identificador (esquema, objeto, columna) sale de los metadatos y se arma por separado entre
     corchetes, con sus `]` duplicados; nunca se concatena un valor;
   - cada valor, de un filtro fijo o de un parámetro, va como `SqlParameter` con su tipo y su tamaño;
   - en «empieza con» y «contiene», el valor escapa primero el carácter de escape (`\`) y después `%`, `_` y `[`, y la
     condición lleva `ESCAPE '\'`;
   - antes de correr, el objeto, sus columnas, sus tipos y el permiso de `SELECT` se vuelven a buscar en los metadatos. Si
     algo cambió, la lectura queda **«No se puede usar»** con su código estable y no corre;
   - como esa revisión no evita una carrera con un cambio de esquema, la ejecución también falla cerrada: un objeto o una
     columna que no existe, o un permiso negado, son una falla con código, nunca un resultado parcial;
   - corre sólo sobre una conexión activa con una prueba de sólo lectura vigente (`IsReadableAt`, ADR 0041); si venció, se
     vuelve a probar antes;
   - **una lectura es completa o es una falla.** Pide una fila más que el tope: si llega, la lectura falla
     (`ExternalDatabases.Read.TooManyRows`). Lo mismo si pasa el tope de bytes o una conversión no entra en su tipo. Nunca
     devuelve una lista cortada como si fuera entera;
   - el tiempo límite es el de la conexión (de 3 a 30 s). Nada de lo leído ni los valores de los parámetros van a un log:
     sólo la lectura, la conexión y el código.

   Hoy hay un solo motor, SQL Server. Si llega otro, el constructor pasa a ser una estrategia por motor; no se arma el
   registro antes.

3. **Los catálogos usan el puerto que ya existe.** El módulo implementa `IStructuredCatalogFeed`. Cada lectura de uso
   catálogo es un catálogo `External` en la carpeta del sistema «Bases externas», con su clave:
   - **la clave** es `extdb.` más 16 caracteres hexadecimales en minúsculas (22 en total, dentro de los 32 del puerto y de
     la columna). Se genera al crear la lectura, se guarda en ella con un índice único (una colisión genera otra) y no
     cambia al renombrarla ni al editarla. Una lectura nueva es otra clave y otro catálogo;
   - **el puerto se amplía** con `ListCatalogsAsync`, porque estas listas son configuración y no una lista fija en el código
     (por defecto devuelve `Catalogs`, así ARCA no cambia), y con campos opcionales en el catálogo y en cada opción, para
     que una lista agrupada pueda filtrar por persona y elegirse primero por un campo, como un Manual con campos (E2, LD1-A);
   - **el contrato del puerto dice que una lista es completa:** quien no la pudo leer entera devuelve una falla. Hoy
     `ApplyFeed` trata toda lista como entera y desactiva lo que falta;
   - **las opciones:** el código va hasta 80 caracteres y el valor hasta 64, como en la tabla de opciones. Un código o un
     texto nulo, o dos códigos que difieren sólo en mayúsculas, hacen fallar la lectura (`FeedInvalid`) sin tocar la copia.
     Un texto de más de 30 caracteres se corta con «…», como hace ARCA, y el texto entero puede ir como campo (BX3);
   - **el tope de 10.000 opciones cuenta también las inactivas.** Para que el recambio de un período no lo agote, al aplicar
     se borran las opciones inactivas que nunca se usaron, con el índice de referencias y los locks del borrado de opciones
     (ADR 0044). Las usadas se conservan y cuentan; si con ellas no entra, la lectura falla con `TooManyItems` y la copia
     queda como estaba.

4. **El ciclo de vida de un catálogo de una lectura:**

   | Qué pasa | Qué ve el catálogo |
   | --- | --- |
   | Guardar la lectura | Aparece en la próxima pasada de la lectura programada, en hasta 5 minutos; mientras tanto, la lectura dice «El catálogo se crea en unos minutos». El catálogo nace con la primera lectura que funciona |
   | Una lectura falla (túnel caído, base que no responde, tope) | Conserva la última copia y muestra el motivo. Vuelve a leerse 15 minutos después, en la pasada programada: no es un reintento durable |
   | La lectura se desactiva o se pausa su conexión | El origen la sigue declarando y su lectura devuelve el motivo: igual que una falla, hasta que se reactiva |
   | La lectura se borra o el módulo se apaga | La clave deja de declararse. Formularios lo calcula al leer el catálogo (ningún origen instalado declara su clave), muestra «Sin origen», conserva la última copia y deja de actualizarla, sin escribir nada. Un catálogo «Sin origen» se puede dar de baja a mano (BX4). Al volver a prender el módulo, sigue actualizándose |

   La regla de «Sin origen» es de Formularios y sirve igual para ARCA.

5. **«Actualizar ahora»** en el detalle de cualquier catálogo `External`:
   - `POST /api/forms/catalogs/{id}/refresh`, con `formcatalogs.manage`, la política de escritura de límite de pedidos y
     su lugar en `ExplicitRouteInventoryTests`;
   - lee en el momento con la misma reserva y los mismos locks que la lectura programada y responde el estado del origen;
   - 409 `Forms.Catalog.FeedBusy` si otra lectura tiene la reserva, `Forms.Catalog.ReadOnly` si no es `External` y
     `Forms.Catalog.FeedNotDeclared` si no tiene origen;
   - **la reserva es la ficha:** al aplicar, la lectura comprueba que la reserva siga siendo la suya (el vencimiento que
     reservó) y, si no, descarta lo leído. Vale también para la lectura programada: hoy una lectura que tardara más que la
     reserva podía aplicar encima de otra más nueva. El tiempo límite de la lectura (hasta 30 s) queda debajo de la reserva
     (2 minutos).

   Leer no tiene efecto afuera: sin operación durable, reintentos ni estado incierto (ADR 0018).

6. **El asistente usa la familia de lecturas externas que ya existe.** El módulo implementa `IAssistantCapabilitySource` con
   una capacidad `externaldb.read@1` marcada `ExternalToolFamily` y `OfferedInHome`, como `mcp.tool@1`. Cada lectura de uso
   asistente es una herramienta aprobada (`AssistantExternalToolOffer`):
   - el modelo ve sólo el alias, la descripción aprobada (de 10 a 300 caracteres) y un esquema plano con los parámetros;
   - el permiso lo elige el administrador del catálogo activo; el turno lo sella;
   - **antes de ejecutar**, como `McpAssistantCapabilitySource`, vuelve a leer la lectura (activa y con la misma revisión que
     se ofreció), la conexión (con su prueba vigente), el permiso efectivo de la persona y la selección sellada;
   - el resultado va truncado y marcado como dato externo no confiable. La marca baja el riesgo de que un texto del ERP
     traiga instrucciones, pero no lo elimina: el arnés lo evalúa con filas hostiles;
   - rigen la tanda externa única por turno y la exclusión con las lecturas internas sensibles y las propuestas del 0042.

   **El cupo es uno solo para las dos familias.** El motor ya da a las familias externas, juntas, como mucho
   `min(4, 16 − terminales − capacidades no externas)` ofertas (`AiAssistantCapabilityCatalogPolicy`). En Inicio, con todo
   prendido, son 5 consultas fijas, 6 de Formularios y la terminal: entran justo 4. Hoy las llena en el orden del Id, así que
   `externaldb.read` dejaría afuera a `mcp.tool`. Por eso el motor pasa a alternar entre familias (una oferta de cada una por
   vuelta) hasta llenar el cupo: es un cambio genérico del motor, que no nombra a ninguna. El máximo de lecturas habilitadas
   en Configuración es administración, aparte de ese cupo de ofertas.

   **Lo que sale de la base:** sólo quien tiene `externaldatabases.manage` ve metadatos y primeras filas, y sólo de las
   columnas elegidas. Al habilitar una lectura de uso asistente, la pantalla avisa que los valores de esas columnas se
   mandan al proveedor de IA de la instalación y quedan en la conversación según su retención.

7. **Los parámetros del asistente son valores, nunca nombres.** Un parámetro se ata a una columna con un operador de su
   tipo (`=` en todos; «empieza con» y «contiene» sólo en texto, con el escape del punto 2) y tiene largo máximo. El modelo
   completa los valores; la tabla, las columnas, los filtros fijos y el tope los fija la lectura.

8. **Por WhatsApp, no, por ahora** (CQ2). `externaldb.read@1` se ofrece sólo en Inicio, como `mcp.tool@1`. Responder por
   WhatsApp con datos de la base, por ejemplo el saldo de un cliente, necesita su propio ADR: la clave que filtra (el CUIT de
   la cuenta vinculada) la pone el servidor desde el Subject, nunca el modelo. Iría con la etapa de agentes del
   [plan del asistente](../plans/2026-10-21-casos-del-asistente.md#tercera-etapa-agentes).

9. **I4.**
   - **Campos en `External`:** la etapa BX-E2 despliega primero todo lo que lee un `External` con campos y tolera que no
     los tenga (lo guardado en `FieldsJson` y `FieldValuesJson`, que ya usan los Manual, las ofertas, los filtros, la planilla
     y los contratos del front), sin que ningún origen los mande. BX-E3, en otro despliegue, recién los escribe. Una vez
     escritos, no se vuelve a una imagen anterior a BX-E2.
   - **`externaldb.read@1`:** se registra un despliegue antes de ofrecerse, así la clasificación de sellos
     (`AiAssistantCapabilityCatalogPolicy.Classify`) la conoce antes de que un turno la selle.

## Consecuencias

- **Nada del cliente en Git:** el ERP, sus tablas y sus columnas son configuración de cada instalación.
- **Un mecanismo, dos consumidores:** la lectura, su validación y su constructor son los mismos para catálogos y para el
  asistente. Lo que cambia es el adaptador: `ExternalDatabaseCatalogFeed` o `ExternalDatabaseAssistantCapabilitySource`.
- **Se extiende lo que hay, sin mecanismos nuevos:** la lectura programada y la reserva de los `External`, el cupo y el
  aislamiento del motor, y la conexión, la política de destino y el TLS del conector. No hay otro programador, ni cola
  durable, ni registro de estrategias por motor.
- **Formularios y la IA no conocen al módulo:** lo reciben por `IStructuredCatalogFeed` y por `IAssistantCapabilitySource`.
  Los puertos de metadatos y de ejecución son del módulo (`Modules/ExternalDatabases/Interfaces`), no del núcleo.
  `ModuleBoundaryTests` vigila las dependencias.
- **Pruebas:**
  - unitarias del constructor (nombres con `]`, valores de inyección, comodines literales y el carácter de escape, tope y
    filtros por tipo) y del dominio (clave, tipos, operadores);
  - integración con SQL Server en un contenedor, como `ExternalDatabaseSqlServerTests`: metadatos, tipos, una vista,
    permisos de objeto y de columna negados, un objeto que cambió entre la revisión y la ejecución, y 10.000, 10.001 y un
    recambio de códigos;
  - en Formularios: lista completa e incompleta, campos, «Sin origen», «Actualizar ahora» (permiso, límite, reserva ocupada
    y una lectura vencida que no aplica);
  - en la IA: alternancia de familias con el cupo lleno en los dos órdenes, permiso que falta, revocación y cambio de la
    lectura entre la oferta y la ejecución, turnos sellados, e instrucciones dentro de una fila en el arnés
    `assistant-qualification`.
- **Lo que pierde:** sin joins ni funciones, una lista que no sale de una tabla o vista necesita que alguien cree la vista
  en la base del cliente. En Inicio, las consultas a la base y las herramientas MCP comparten cuatro lugares.

## Alternativas descartadas

- **SQL escrito por el administrador, validado con un parser** (el camino de `Query` en el ADR 0019): un parser de T-SQL
  con listas de funciones y operadores es una superficie de ataque grande para lo que resuelven una tabla, una vista y
  filtros.
- **Que el modelo elija la tabla o las columnas:** lo descarta este ADR, en la línea del 0019 y del 0042.
- **Plantillas por ERP en el código:** el producto es genérico. Una plantilla, si llega, son datos que se cargan.
- **Un servidor MCP delante de la base:** habría que construirlo y mantenerlo igual, y el módulo `Mcp` rechaza a propósito
  las direcciones privadas.
- **El origen «Base externa» dentro de la pantalla de Catálogos:** obliga a un puerto nuevo para que Formularios liste
  conexiones, tablas y columnas de otro módulo. Con `IStructuredCatalogFeed` el catálogo aparece solo, como los de ARCA.
- **Consultar la base al mandar cada formulario:** si el túnel o el servidor del cliente se caen, los formularios dejan de
  andar. La copia local los protege.
- **Un cupo de cuatro por familia:** no entra en las dieciséis definiciones de Inicio con todo prendido.
- **Cortar la lista al tope y aplicarla:** desactivaría opciones vigentes que quedaron afuera y cambiaría los formularios.
