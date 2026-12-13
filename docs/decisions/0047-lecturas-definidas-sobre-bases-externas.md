# ADR 0047: lecturas definidas sobre bases externas, para catálogos y para el asistente de Inicio

## Estado

**Propuesta**, 2026-12-13. Sale de la [hoja de ruta de catálogos](../plans/2026-10-21-catalogos-con-origenes-externos.md#origen-base-externa-bx-2026-12-13)
(BX) y de las [consultas a la base de la empresa](../plans/2026-10-21-casos-del-asistente.md#consultas-a-la-base-de-la-empresa-cq-2026-12-13)
(CQ). Completa el punto 6 del [ADR 0041](0041-bases-externas-de-solo-lectura-por-tunel.md): el primer consumidor fija la
forma de las lecturas y sus consultas parametrizadas. Se apoya en el [0018](0018-robustez-proporcional-al-efecto.md), el
[0019](0019-sql-de-configuracion-acotado-a-catalogos.md), el [0020](0020-motor-unico-de-ia-con-capacidades.md) y el
[0042](0042-conexiones-mcp-gobernadas-para-el-asistente.md).

## Contexto

El módulo `ExternalDatabases` da de alta, guarda y prueba conexiones de sólo lectura a SQL Server por túnel, pero no lee
datos de negocio. Dos consumidores necesitan esos datos:
- **los catálogos:** las listas que ya viven en el ERP de la empresa (proveedores, campos, lotes, clientes por vendedor),
  copiadas a nuestra base como hoy se copian las listas de ARCA (`External`);
- **el asistente de Inicio:** consultas en vivo que un empleado con permiso hace en el chat (el stock de un artículo, los
  pedidos de un cliente).

Hay cuatro condiciones:
- nadie escribe SQL: ni el usuario ni el modelo ([ADR 0019](0019-sql-de-configuracion-acotado-a-catalogos.md));
- nada por cliente ni por ERP en el código;
- el núcleo no nombra al módulo, y los formularios y la IA no lo referencian;
- el contacto de WhatsApp es un interlocutor externo: no recibe lo que se le permite a un empleado.

## Decisión

1. **Una sola pieza: la lectura definida** (`ExternalDatabaseRead`, entidad del módulo `ExternalDatabases`, patrón Query
   Object). La arma un administrador con `externaldatabases.manage` eligiendo de listas, nunca escribiendo texto:
   - la conexión;
   - una tabla o vista que el login puede leer, tomada de los metadatos de esa base (`sys.objects`, `sys.columns` y
     `HAS_PERMS_BY_NAME`);
   - las columnas, cada una con el tipo nuestro que le corresponde (`Text`, `Integer`, `Decimal`, `Date` o `Boolean`);
   - filtros fijos, sobre una columna, con un operador de una lista cerrada (`=`, `≠`, `<`, `≤`, `>`, `≥`, vacío, no vacío)
     y un valor tipado;
   - el orden y el tope de filas;
   - su uso: **catálogo** (qué columna es el código, cuál el texto, cuál el valor y cuáles van como campos) o **asistente**
     (sus parámetros, su descripción y su permiso, en el punto 6).

   Se guarda con revisión y 409 ante un conflicto, como la configuración interna (ADR 0018). Sin joins: si hace falta cruzar
   tablas, el administrador de esa base crea una vista y la lectura la elige.

2. **El servidor compila la lectura a un solo `SELECT`.** Un constructor de Infrastructure (Builder) arma
   `SELECT TOP (@limit) [col], … FROM [esquema].[objeto] WHERE … ORDER BY …`:
   - cada identificador sale de los metadatos y va entre corchetes con sus `]` duplicados;
   - cada valor, de un filtro fijo o de un parámetro, va como `SqlParameter` con su tipo;
   - antes de correr, el objeto y sus columnas se vuelven a buscar en los metadatos con los mismos tipos. Si algo cambió, la
     lectura queda **«No se puede usar»** con su código estable y no corre, como un catálogo inválido del ADR 0019;
   - corre sólo sobre una conexión activa con una prueba de sólo lectura vigente (`IsReadableAt`, ADR 0041); si venció, se
     vuelve a probar antes;
   - tiempo límite de la conexión y topes de filas y de bytes. Nada de lo leído ni los valores de los parámetros van a un
     log: sólo la lectura, la conexión y el código.

   Hoy hay un solo motor, SQL Server. Si llega otro, el constructor pasa a ser una estrategia por motor; no se arma el
   registro antes.

3. **Los catálogos usan el puerto que ya existe.** El módulo implementa `IStructuredCatalogFeed`: cada lectura de uso
   catálogo es un catálogo `External`, con una clave estable derivada de la lectura (renombrarla no la cambia), en la carpeta
   del sistema «Bases externas». Formularios lo copia, lo actualiza y desactiva lo que deja de venir como hace con ARCA. El
   puerto del núcleo se amplía:
   - `ListCatalogsAsync`, porque las listas de este módulo son configuración y no una lista fija en el código (por defecto
     devuelve `Catalogs`, así ARCA no cambia);
   - campos opcionales en el catálogo y en cada opción, para que una lista agrupada (lotes por campo, clientes por
     vendedor) pueda filtrar por persona y elegirse primero por un campo, como un catálogo Manual con campos (E2, LD1-A);
   - un texto de más de 30 caracteres se corta con «…», como hace ARCA, y el texto entero puede ir como campo.

4. **Cuándo se actualiza un catálogo:** con la lectura diaria que ya corre (`FormCatalogFeedJob`, cada 5 minutos busca
   los que tocan) y con **«Actualizar ahora»** en el detalle de cualquier catálogo `External`, que lee en el momento con la
   misma reserva y el mismo lock. Leer no tiene efecto afuera: sin operación durable, reintentos ni estado incierto
   (ADR 0018). Una falla deja lo que había y guarda el motivo.

5. **El asistente usa la familia de lecturas externas que ya existe.** El módulo implementa `IAssistantCapabilitySource`
   con una capacidad `externaldb.read@1` marcada `ExternalToolFamily` y `OfferedInHome`, como `mcp.tool@1`. Cada lectura de
   uso asistente es una herramienta aprobada (`AssistantExternalToolOffer`), con todas las reglas del ADR 0042:
   - el modelo ve sólo el alias, la descripción aprobada (de 10 a 300 caracteres) y un esquema plano con los parámetros;
   - el permiso lo elige el administrador del catálogo activo; el turno lo sella y lo revalida;
   - el resultado va truncado y marcado como dato externo no confiable: un texto del ERP también puede traer instrucciones;
   - una sola tanda externa por turno y exclusión con las lecturas internas sensibles y las propuestas;
   - un tope de herramientas habilitadas en Configuración, con el mismo límite técnico que MCP (4 por defecto).

6. **Los parámetros del asistente son valores, nunca nombres.** Un parámetro se ata a una columna con un operador de una
   lista cerrada (`=`, «empieza con» y «contiene», estos dos sólo en texto y con `%`, `_` y `[` escapados) y tiene tipo y
   largo máximo. El modelo completa los valores; la tabla, las columnas, los filtros fijos y el tope los fija la lectura.

7. **Por WhatsApp, no.** `externaldb.read@1` se ofrece sólo en Inicio, como `mcp.tool@1`. Responder por WhatsApp con datos
   de la base, por ejemplo el saldo de un cliente, necesita su propio ADR: la clave que filtra (el CUIT de la cuenta
   vinculada) la pone el servidor desde el Subject, nunca el modelo, y va con la etapa de agentes del
   [plan del asistente](../plans/2026-10-21-casos-del-asistente.md#tercera-etapa-agentes).

8. **I4.** `externaldb.read@1` se registra un despliegue antes de ofrecerse, y los campos nuevos del puerto de listas se
   leen un despliegue antes de escribirse ([desplegar](../guides/despliegue.md)).

## Consecuencias

- **Nada del cliente en Git:** el ERP, sus tablas y sus columnas son configuración de cada instalación.
- **Un mecanismo, dos consumidores:** la lectura, su validación y su constructor son los mismos para catálogos y para el
  asistente. Lo que cambia es el adaptador: `ExternalDatabaseCatalogFeed` o `ExternalDatabaseAssistantCapabilitySource`.
- **Formularios y la IA no conocen al módulo:** lo reciben por `IStructuredCatalogFeed` y por `IAssistantCapabilitySource`.
  `ModuleBoundaryTests` lo verifica.
- **Pruebas:** unitarias del constructor (corchetes, `]` en un nombre, parámetros, tope, filtros) y del dominio; integración
  con SQL Server en un contenedor, como `ExternalDatabaseSqlServerTests` (metadatos, tipos, una vista, un permiso negado,
  un objeto que cambió); la lista con campos y «Actualizar ahora» en Formularios; y en la IA, la selección entre lecturas,
  un permiso que falta e instrucciones dentro de una fila, también en el arnés `assistant-qualification`.
- **Lo que pierde:** sin joins ni funciones, una lista que no sale de una tabla o vista necesita que alguien cree la vista
  en la base del cliente.

## Alternativas descartadas

- **SQL escrito por el administrador, validado con un parser** (el camino de `Query` en el ADR 0019): un parser de T-SQL
  con listas de funciones y operadores es una superficie de ataque grande para lo que resuelven una tabla, una vista y
  filtros.
- **Que el modelo elija la tabla o las columnas:** el ADR 0019 y el ADR 0042 lo prohíben; el modelo sólo completa valores.
- **Plantillas por ERP en el código:** el producto es genérico. Una plantilla, si llega, son datos que se cargan.
- **Un servidor MCP delante de la base:** habría que construirlo y mantenerlo igual, y el módulo `Mcp` rechaza a propósito
  las direcciones privadas.
- **El origen «Base externa» dentro de la pantalla de Catálogos:** obliga a un puerto nuevo para que Formularios liste
  conexiones, tablas y columnas de otro módulo. Con `IStructuredCatalogFeed` el catálogo aparece solo, como los de ARCA.
- **Consultar la base al mandar cada formulario:** si el túnel o el servidor del cliente se caen, los formularios dejan de
  andar. La copia local los protege.
