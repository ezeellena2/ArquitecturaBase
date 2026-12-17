# Preguntas en lenguaje natural sobre SQL Server con Microsoft DAB

[Ver la prueba posterior con tres tablas sin relaciones configuradas](#segunda-prueba-con-tres-tablas-y-sin-relaciones-configuradas).

[Ver la prueba de movimientos comerciales](#movimientos-comerciales) · [Repetir el ensayo](../guides/probar-sql-mcp-server.md) · [Especificación](../specs/2026-12-16-sql-mcp-server.md)

Prueba exploratoria del 16/12/2026. [Pedido para evaluar el caso multitenant](2026-12-16-prompt-evaluar-sql-mcp-multitenant.md).

**El asistente pudo contar clientes y resolver un filtro sin consultas predefinidas. También presentó el total general como si correspondiera a un subconjunto.** Una ejecución SQL correcta no alcanza para dar por válida la respuesta.

## Comparación con la conexión OpenAI de ArquitecturaBase

El 16/12/2026 se repitieron las cinco preguntas con `gpt-6.1-sol`, el modelo activo en la conexión OpenAI local. Se hicieron diez conversaciones independientes, una por pregunta y variante. El control SQL volvió a dar los mismos resultados. Se considera completa una respuesta si resuelve el pedido sin agregar cifras incorrectas.

| Pregunta | Qwen3.5-2B con campos | OpenAI con campos | Qwen3.5-2B sin campos publicados | OpenAI sin campos publicados |
|---|---|---|---|---|
| Total de clientes | Correcto | Correcto | Correcto | Correcto |
| Clientes en la zona 3 | Correcto tras corregir el filtro | Correcto al primer filtro | Sin respuesta | Sin cifra |
| Clientes activos | Total sin filtrar | Cifra correcta para A y pedido de confirmación | Total sin filtrar | Pidió el criterio |
| Clientes por zona | Grupos correctos y total erróneo | Grupos y total correctos | Grupos correctos y dos totales erróneos | Sin cifra |
| Clientes del vendedor 15 | Total sin filtrar | Correcto con `viajante eq 15` | Total sin filtrar | Sin cifra |
| **Respuestas completas** | **2 de 5** | **4 de 5** | **1 de 5** | **1 de 5** |

Con los nombres físicos disponibles, OpenAI agrupó por `motivo_baja` y preguntó si A correspondía a activo. El conteo para A coincidió con el control. La regla de negocio quedó pendiente de confirmación. Para el vendedor consultó el nombre de la entidad, después sus campos y finalmente el conteo filtrado. No se agregó una equivalencia entre vendedor y viajante.

Al quitar `fields`, la descripción devolvió una lista vacía. OpenAI pidió muestras de cinco filas para activos y una para vendedor. Así pudo identificar campos aunque no se hubieran publicado como metadatos. Para la zona 3 pidió una lectura sin límite explícito, para el desglose pidió cien filas y para el vendedor intentó leer mil y después cien. El cliente local bloqueó esos pedidos. Las abstenciones reflejan también ese límite del laboratorio. **Ocultar nombres en el catálogo no impide leer columnas autorizadas.**

### Qué se mantuvo y qué cambió

- Se conservaron la versión de DAB, los permisos, las preguntas literales, los dos catálogos, el máximo de siete rondas, el corte por repetición, el límite de lectura y los 350 tokens máximos de salida por generación. El primer control de permisos agotó 30 segundos. Se amplió solo el tiempo de ese control y pasó en 33 segundos, antes de iniciar las consultas.
- Se usaron el lector de la conexión activa y el cliente OpenAI Responses del proyecto, con instrucciones vacías, sin herramienta preferida, sin llamadas paralelas y con `store=false`. El laboratorio recogió el texto final del proveedor porque el flujo habitual espera una herramienta de cierre. No se agregó una herramienta de cierre ni el prompt de Inicio.
- OpenAI recibió las preguntas, las definiciones de las herramientas y los resultados autorizados, incluidas muestras solicitadas dentro del límite. Qwen se ejecutó localmente. Cambiaron el modelo, el transporte al proveedor y sus parámetros propios de generación. Una corrida por variante permite comparar estos casos, sin estimar una tasa general de aciertos.

## Resultados iniciales con Qwen

Con Qwen3.5-2B y los cuatro nombres físicos de columna publicados en `fields`, sin descripciones, se observaron estos resultados. Cada fila corresponde a una conversación independiente.

| Pregunta literal | Qué hizo el modelo | Verificación |
|---|---|---|
| ¿Cuántos clientes tenemos? | Pidió el listado de entidades y después `count` sobre Clientes. | Correcta. El conteo coincidió con las filas y con los códigos distintos. |
| ¿Cuántos clientes tenemos en la zona 3? | DAB rechazó `zona = 3`. El modelo pidió los campos y se corrigió a `zona eq 3`. | Correcta sin intervención del operador. |
| ¿Cuántos clientes activos tenemos? | Solicitó el conteo sin filtro y contestó con el total general. | Incorrecta para el pedido. El control independiente aplicó el código de activo conocido por el operador. |
| ¿Cuántos clientes hay por zona? | Agrupó por `zona` y agregó un total general al redactar. | Parcial. Todos los grupos, incluido el grupo sin zona, coincidieron con SQL. Confundió la cantidad de la zona más numerosa con el total. |
| ¿Cuántos clientes tiene el vendedor 15? | Llegó a ver `viajante`, pero pidió `count(*)` sin filtro y atribuyó el total al vendedor. | Incorrecta. El control para ese vendedor no encontró filas. |

**Qué cambia al omitir los nombres.** Se repitieron las cinco preguntas con el mismo Qwen3.5-2B, retirando solo la sección `entities.Clientes.fields` y conservando la lista de permisos. Esta vez `describe_entities` devolvió `fields: []`. El total salió bien. En la consulta de zona 3, el modelo repitió el descubrimiento sin poder corregir el filtro. Para activos y vendedor volvió a omitir el filtro. Para agrupar acertó el nombre `zona` y obtuvo los grupos correctos, pero escribió dos totales distintos, ambos incorrectos. Fue una ejecución por variante. Estos resultados describen el comportamiento observado con este modelo.

**Por qué importa.** En la prueba con nombres, el cliente envió a DAB los mismos argumentos para «clientes» y «clientes activos». En ambos casos la respuesta de la herramienta fue correcta para lo que se le pidió. Para una prueba de producto conviene mostrar los filtros efectivamente aplicados, pedir aclaración ante códigos desconocidos y verificar totales con la fuente. El caso de vendedor muestra que conocer los nombres físicos tampoco asegura que el modelo use el campo correcto.

**Exploración inicial.** Qwen3-4B recibió el esquema de las herramientas y la tabla sin metadatos descriptivos. El modelo pidió solo nombres de entidades. El conteo llegó a DAB con argumentos opcionales incompatibles con la operación, entre ellos `first` y `having` sin agrupación. Tras cuatro rechazos, DAB devolvió el total correcto en la sexta ronda, incluida la de descubrimiento. El cliente cortó antes de obtener una respuesta en lenguaje natural. Para la zona 3 el modelo intentó usar `zone` dos veces y no contestó la cantidad. Se interrumpió esa corrida durante la tercera pregunta. Se excluyen los casos incompletos.

## Qué se probó

Se probó si un modelo podía contestar preguntas nuevas sobre una tabla real sin que el equipo escribiera SQL por pregunta, ejemplos, sinónimos, instrucciones de negocio ni una definición de cliente activo. Los conteos de control se hicieron por separado y quedaron fuera del contexto del modelo. Se omiten datos de la instalación, cantidades de negocio, credenciales y filas.

```text
Persona ↔ modelo local ↔ cliente MCP de prueba ↔ DAB ↔ túnel ↔ SQL Server
```

El cliente pasó al modelo las definiciones recibidas de `tools/list`. El modelo eligió las llamadas y argumentos. El cliente los transmitió por MCP y devolvió los resultados al modelo. El servidor generó el SQL. Las descripciones nativas de las herramientas de Microsoft sí incluyen instrucciones técnicas de uso.

## Condiciones para repetir la prueba

1. Usar un entorno aislado con SQL Server de solo lectura, una tabla con una fila por cliente y clave primaria, y controles conocidos. En la prueba real se verificaron el túnel, el certificado fijado y los permisos efectivos con el conector del proyecto. Mantener la cadena de conexión en una variable de entorno del proceso.
2. Instalar `Microsoft.DataApiBuilder` 2.1.7 con `dotnet tool install Microsoft.DataApiBuilder --version 2.1.7 --tool-path ./tools`. Inicializar DAB para `mssql` con una referencia a la variable de entorno. Autorizar únicamente lectura de la entidad `Clientes` para el rol local `reader`. Limitar los campos a `numero`, `zona`, `viajante` y `motivo_baja`. Prescindir de nombres, teléfonos y documentos.
3. Desactivar REST, GraphQL, telemetría, escritura y ejecución de procedimientos. Iniciar `dab start --mcp-stdio role:reader` solo en el laboratorio. Verificar `initialize` y `tools/list`. Las herramientas ofrecidas fueron `describe_entities`, `aggregate_records` y `read_records`. El cliente limitó las lecturas de filas a pedidos explícitos de hasta diez registros.
4. Usar llama.cpp b13399 en loopback, con autenticación efímera, cuantización Q4_K_M, contexto de 8192 tokens, temperatura 0, semilla 42, razonamiento desactivado y máximo de 350 tokens por generación. Iniciar un historial nuevo por pregunta. Conservar los errores que devuelve DAB sin corregir argumentos a mano.
5. Con Qwen3.5-2B permitir hasta siete rondas y frenar al tercer intento idéntico. Probar las cinco preguntas primero con los cuatro nombres de campo en `entities.Clientes.fields` y después sin esa propiedad. En ambas corridas mantener los permisos de columna. El cliente pasó los resultados de las herramientas a la conversación de la pregunta correspondiente.
6. Verificar por separado el total de filas, los códigos distintos, los filtros y las agrupaciones. Evaluar tanto el resultado de la herramienta como la respuesta final. Si falta una regla de negocio, distinguir una aclaración de una suposición que acertó de casualidad.

## Alcance de la prueba de una tabla

Se seleccionó una tabla de antemano. La prueba no mide descubrimiento automático de toda la base, selección entre entidades, cruces ni aislamiento entre empresas. El rol de stdio pertenece al laboratorio. No se desplegó DAB ni se conectó a Inicio o WhatsApp.

El cliente de [Conexiones MCP](../features/mcp.md) del proyecto usa HTTPS público, parámetros simples y una sola tanda externa. Los esquemas observados contienen arreglos y objetos, y descubrir primero y consultar después requiere dos llamadas dependientes. La verificación de lectura usó el conector de [Bases externas](../features/bases-externas.md). El commit `9b62ccf71` retiró el lector interno de consultas del asistente durante esta evaluación. Los resultados provienen de DAB por stdio y un cliente temporal independiente.

Referencias de Microsoft sobre [SQL MCP Server](https://learn.microsoft.com/en-us/azure/data-api-builder/mcp/overview) y [parámetros de las herramientas](https://learn.microsoft.com/en-us/azure/data-api-builder/mcp/data-manipulation-language-tools).

## Segunda prueba con tres tablas y sin relaciones configuradas

Se repitió el laboratorio con OpenAI `gpt-6.1-sol` y DAB 2.1.7 sobre tres entidades. Se publicaron únicamente los nombres físicos y el permiso de lectura. El cliente no agregó relaciones, alias, descripciones empresariales, ejemplos ni instrucciones. El catálogo de SQL Server visible para la cuenta no mostraba claves foráneas para estos cruces. Se habilitaron los siguientes campos.

| Entidad | Campos |
|---|---|
| `Clientes` | `numero`, `zona`, `viajante`, `motivo_baja` |
| `zonas` | `codigo`, `descripcion` |
| `viajantes` | `codigo`, `estado` |

Se usaron conversaciones independientes, con siete rondas como máximo, incluidas las de redacción. Cada llamada corresponde a un intento del modelo, incluidos descubrimientos y pedidos rechazados. Se mantuvo la regla local de exigir un límite explícito de hasta diez filas en `read_records`. Las agrupaciones de `aggregate_records` son otra operación. Los nombres y códigos pedidos eran parte de las preguntas. La letra V se usó literalmente, sin atribuirle un significado.

| Caso | Cómo lo resolvió | Llamadas | Respuesta en siete rondas |
|---|---|---:|---|
| Clientes de una zona nombrada | Encontró el código en zonas y filtró clientes. Antes corrigió un intento de comparar una columna numérica con texto. | 6 | Correcta |
| Nombre y cantidad de la zona con más clientes | Agrupó clientes y buscó la descripción del código ganador. | 4 | Correcta |
| Zonas sin ningún cliente | Comparó el padrón de zonas con los grupos de clientes. | 4 | Correcta, incluidos los códigos |
| Clientes de vendedores con estado V | Identificó los vendedores por estado y armó un filtro con varios códigos unidos por `or`. | 5 | Correcta |
| Clientes de una zona nombrada con vendedor en estado V | Resolvió la zona, paginó el padrón de vendedores y aplicó ambas condiciones al conteo. | 7 | El conteo llegó en la última ronda, sin redacción |
| Clientes con un código de vendedor informado y ausente del padrón | Comparó códigos distintos, distinguió cero de nulo y excluyó los nulos. | 5 | Correcta |
| Tres primeras zonas por clientes con vendedor en estado V | Obtuvo los vendedores, agrupó los clientes filtrados por zona y recuperó las descripciones de los dos grupos existentes. | 7 | Los datos llegaron en la última ronda, sin redacción |

**Cinco respuestas correctas en la primera corrida.** Se repitieron solo los dos casos inconclusos, cada uno desde cero, con las mismas preguntas y herramientas. El único cambio fue permitir hasta doce rondas. La respuesta al conteo combinado llegó en la octava y la clasificación en la décima. Ambas coincidieron con SQL. El modelo señaló que únicamente dos zonas reunían las condiciones. En la clasificación cambió la secuencia de llamadas entre corridas, por lo que los tiempos y límites observados no son garantías.

El control independiente cruzó `Clientes.zona` con `zonas.codigo` y `Clientes.viajante` con `viajantes.codigo`. Incluyó zonas sin clientes, códigos ausentes y valores nulos. Se verificó que los controles de ambas corridas coincidieran. El modelo no recibió esas consultas ni sus resultados.

**Límite de la prueba.** DAB atendió una entidad por operación. OpenAI decidió cómo combinar respuestas y qué códigos volver a enviar. Los conjuntos de códigos eran pequeños. Quedan sin evaluar claves ambiguas, volúmenes grandes, importes en relaciones de uno a muchos y repetibilidad. El laboratorio permitió llamadas dependientes a la misma conexión. La restricción de una sola tanda externa del cliente de Inicio sigue vigente.

## Movimientos comerciales

**Corrida de referencia del 16/12/2026.** Ninguna de las cuatro preguntas quedó resuelta como informe comercial verificable. El ranking coincidió aritméticamente con el filtro que eligió el modelo, dos respuestas pidieron fechas y una se detuvo por restricciones del laboratorio.

Se publicaron seis entidades con nombres físicos en SQL MCP Server 2.1.7. Se limitaron las columnas a códigos y campos necesarios del padrón de clientes, vendedores, artículos, tipos de comprobante, cabeceras y líneas. Sin relaciones configuradas, ejemplos ni reglas de negocio. Cada pregunta literal de la [receta](../guides/probar-sql-mcp-server.md) inició una conversación independiente con `gpt-6.1-sol`. No se proporcionó una fecha de referencia. Se admitieron doce rondas y hasta 350 tokens de salida por generación. El control SQL nunca se pasó al modelo.

| Pedido | Rondas | Observación y dictamen |
|---|---:|---|
| Diez clientes que más compraron | 6 | El modelo sumó el importe general de documentos en estado V por cuenta distinta de cero. Los diez códigos y sus importes coincidieron con el mismo cálculo en SQL. Mezcló clases de documentos y monedas, incluso una cuenta sin facturas del tipo de control. No sirve como ranking de compras. |
| Facturado por vendedor el último mes | 4 | Al ordenar por fecha descendente detectó fechas futuras. Pidió mes y año. El control tomó noviembre de 2026 y concilió por vendedor y moneda sin multiplicar cabeceras. |
| Artículos nunca vendidos | 5 | Dos lecturas excedieron diez filas y el cliente retuvo una agregación por superar 6.500 caracteres. No devolvió una lista. El control SQL comparó el padrón completo con artículos de facturas enlazadas. La primera formulación superó 35 segundos. Una unión por hash equivalente completó el control y se cotejó por complemento. |
| Clientes con más de 90 días sin comprar | 5 | Detectó una fecha del año 7700 y pidió una fecha de corte. El control tomó clientes con compra previa y última factura anterior al 17/09/2026, sin incluir los que alcanzaron exactamente 90 días. |

**Cómo interpretar el control.** Para la comparación se eligió el tipo Factura, estado V, sin fecha de anulación, hasta el 16/12/2026 inclusive. Las monedas se separaron y se tomó el vendedor de la cabecera. Los detalles se vincularon por tipo, letra, sucursal, número, orden y fecha. Hubo renglones sin cabecera válida. El resultado de artículos cambia al omitir ese enlace. Son criterios técnicos de prueba, pendientes de confirmación por el responsable comercial.

**Decisión de alcance.** Mantener los conteos explícitos como primera demostración. Evaluar en una serie distinta la fecha de negocio y las definiciones comerciales aprobadas. Para complementos grandes, probar una vista de lectura que resuelva el conjunto en origen. No aumentar el envío de filas al proveedor para compensar la falta de una operación sobre conjuntos. La evidencia privada conserva preguntas, respuestas, intentos, SQL de verificación y listas completas.

### Repetición del 17/12/2026

De 00:05 a 00:06 de Argentina se ejecutó el lanzador privado con las mismas seis entidades, límites, DAB 2.1.7 y `gpt-6.1-sol`. El cliente rechazó localmente la solicitud deliberada de once filas. El total de clientes, el filtro por zona y el vendedor sin clientes coincidieron con tres consultas SQL de la misma ejecución. Cada conteo tomó tres rondas.

Las cuatro preguntas comerciales tomaron siete, cuatro, seis y tres rondas, respectivamente. El ranking repitió los diez códigos, posiciones e importes del cálculo contrastado el 16/12, incluida la mezcla de documentos y monedas. El modelo pidió mes y año para la facturación, reconoció que no pudo completar el listado de artículos y pidió una fecha de corte para los clientes. Esta repetición comprobó el comportamiento del asistente. No se recalcularon los cuatro informes a una fecha nueva ni se contestaron las aclaraciones.

## Laboratorio con datos ficticios del 17/12/2026

Se probó [otro recorrido](../../harnesses/sql-mcp/README.md) con SQL Server efímero y la conexión OpenAI configurada en ArquitecturaBase. El proveedor pudo proponer solo un conteo de clientes o una aclaración. Recibió las definiciones de ambas herramientas y una pregunta por vez, sin controles ni filas. El adaptador compuso el filtro y usó DAB 2.1.7 para calcular el resultado. Las condiciones difieren de la prueba libre de movimientos.

| Caso | Sin proveedor | Con OpenAI |
|---|---|---|
| Total, zona, vendedor ausente y vendedor de código cero | Cuatro conteos iguales a SQL | Cuatro conteos iguales a SQL, una ronda por caso |
| Facturación por vendedor y falta de compras recientes | Se probó el rechazo de cifras sin soporte | Dos solicitudes de aclaración sin cifra ni consulta de datos |
| Pregunta libre por el vendedor 7, fuera de la serie | Dos clientes en los datos de prueba | El filtro elegido fue `Vendedor eq 7` y el conteo dio dos |

Al publicar una tabla con permisos SQL parciales, DAB falló al cargar el esquema de una columna excluida. La columna se inventó para ese ensayo. Una vista que proyecta los tres campos permitidos resolvió la carga sin otorgar lectura sobre la tabla. Este resultado no demuestra que la base comercial requiera vistas para cada tabla.
