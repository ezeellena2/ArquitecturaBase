# ADR 0052 · Piloto de SQL MCP Server con fuentes de lectura aprobadas

**Retirada el 17/12/2026.** La API dejó de ejecutar SQL MCP por consulta. Se retiraron la imagen de DAB integrada, el laboratorio y los caminos específicos de Inicio y WhatsApp. La conexión a SQL Server por túnel y [Conexiones MCP](../features/mcp.md) son independientes y se conservan. La implementación anterior se puede consultar en `a0d7ae68c`. El resto del documento registra el diseño histórico.

## Ampliación del 17/12/2026

La publicación de lectura con entidades reemplaza el límite inicial de una tabla al activar explícitamente ese modo. Requiere el permiso independiente `externaldatabases.query`. Los campos viajan al proveedor. El descubrimiento enumera la proyección de DAB sellada por la instalación. Es metadato publicado y no garantiza que la tabla esté disponible. Cada lectura o agregado inicia DAB con la tabla elegida, sin cargar todo el esquema. El cliente valida el vocabulario de filtros, el tamaño y la proyección de salida. Las consultas y los parámetros se resuelven en DAB.

La excepción a la tanda única se limita al mismo recurso local, permiso, revisión y selección de la oferta exclusiva. No se puede continuar en otro servidor remoto ni iniciar una propuesta a partir de esas filas. En WhatsApp el usuario vinculado puede recibir una lectura propia si la instalación la habilita. El catálogo y el transporte reservan una plaza adicional para la propuesta personal. La consulta se ejecuta después de elegir una única propuesta, se comprueban permisos y revisión nuevamente y el canal conserva sus límites.

## Alcance inicial

## Estado

Aceptada para el piloto de desarrollo de Inicio el 17/12/2026. Apagada por defecto. La salida productiva sigue sujeta a la red del [ADR 0041](0041-bases-externas-de-solo-lectura-por-tunel.md).

## Decisión

El [ensayo](../reviews/2026-12-16-prueba-sql-mcp.md) justifica un primer conteo sobre una única tabla aprobada. ExternalDatabases registra una lectura externa en Inicio. La instalación fija la conexión y los metadatos. El modelo puede omitir el filtro o elegir una igualdad de un conjunto cerrado. Quedan fuera SQL libre, operaciones de escritura, listas, importes, relaciones y WhatsApp.

La API crea un proceso de DAB 2.1.7 por lectura en su propia imagen. Se comunica únicamente por los descriptores privados de entrada y salida del hijo. No acepta una dirección de MCP del modelo, no publica un servidor para terceros y no cambia el cliente HTTPS del [ADR 0042](0042-conexiones-mcp-gobernadas-para-el-asistente.md). La autoridad de la sesión viene del proceso padre y su contexto de instalación. El rol simulado por stdio delimita las operaciones de DAB y no autentica terceros. La credencial SQL se abre con el anillo de esa instalación y se entrega en el entorno aislado del hijo. Se valida el destino local del túnel y se fija el certificado en ambas conexiones, incluida la de DAB. Los demás secretos del host no se heredan.

El motor reserva el permiso de conteo y el sello de la publicación y de la revisión de conexión. Se comprueban permiso y vigencia antes y después de la operación. Una llamada exclusiva impide despachar cualquier tanda mixta. El plazo de las herramientas ordinarias se conserva. El límite de la exclusiva es de 25 segundos o el resto del turno, el menor. Solo se informa un entero no negativo, con la fuente y el filtro. La IA recibe ese resultado como evidencia externa sin autoridad.

## Consecuencias

El arranque por consulta tiene un costo y la concurrencia es de una por proceso. El proceso no conserva credenciales para la llamada siguiente. La rotación del usuario SQL y el cambio de destino exigen volver a verificar la conexión. No hay migración ni configuración por empresa en el repositorio. Una revisión de instalación publica el catálogo. La pantalla de edición y la persistencia de borradores siguen pendientes. El [plan](../plans/2026-10-21-casos-del-asistente.md#piloto-sql-mcp-server) separa esta entrega del laboratorio y de una habilitación productiva.

## Alternativas descartadas

- Implementar un generador de SQL propio en este corte duplicaría las operaciones básicas de DAB.
- Exponer el esquema completo al conectar incluiría tablas futuras sin revisión.
- Permitir SQL libre o varias llamadas a cualquier servidor ampliaría el acceso y la salida de datos más allá de lo probado.
