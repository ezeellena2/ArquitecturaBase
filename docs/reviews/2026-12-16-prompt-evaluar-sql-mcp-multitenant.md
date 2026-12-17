# Evaluación de SQL MCP Server en ArquitecturaBaseMultitenant

Copiá el pedido desde la línea siguiente.

---

Evaluá en ArquitecturaBaseMultitenant si conviene usar SQL MCP Server de Microsoft Data API builder (DAB) para que una persona autorizada consulte en lenguaje natural una base SQL Server externa de su empresa desde el asistente de Inicio. Quiero conectar la base, seleccionar qué tablas y campos se pueden leer y empezar a preguntar sin programar una consulta por pregunta ni escribir instrucciones de negocio. Por ahora limitate a descubrir, listar, contar y filtrar. Dejá afuera métricas, cruces complejos y dashboards.

Hacé una evaluación de solo lectura. Seguí el AGENTS.md de este proyecto. Leé la [prueba de ArquitecturaBase](2026-12-16-prueba-sql-mcp.md), disponible desde el repositorio hermano en `../ArquitecturaBase/docs/reviews/2026-12-16-prueba-sql-mcp.md`. Si no la encontrás, indicá qué evidencia te falta. Contrastala con el código actual de Multitenant, su arquitectura de aislamiento, su ficha MCP y los ADR 0064, 0074 y 0079, incluidas sus enmiendas. Diferenciá el servidor que publica capacidades propias del cliente saliente que consumiría DAB. Comprobá qué está implementado y qué sigue en diseño.

1. Dibujá el recorrido mínimo desde la pregunta hasta SQL Server y la respuesta. Identificá qué haría el modelo, qué haría DAB y qué tendría que agregar Multitenant. Compará DAB con reutilizar una capacidad interna si ya existe. Fundamentá cuál elegirías para empezar.
2. Verificá si el cliente admite los esquemas reales de las herramientas, el descubrimiento y la consulta en el mismo turno, y el transporte previsto. Explicá dónde residirían la conexión, las credenciales y la lista explícita de tablas y campos. Evaluá cómo respetar la red permitida y los límites del turno sin debilitar los controles actuales.
3. Explicá cómo se impone el acceso por organización, empresa y usuario fuera del modelo. Considerá cuentas con varias empresas, cambios de contexto, acceso personal B2C, permisos revocados, caché e historial. Indicá qué datos vería el proveedor de IA.
4. Diseñá una prueba mínima con datos sintéticos de dos organizaciones, dos empresas dentro de una de ellas y totales deliberadamente distintos. Probá conceptualmente «¿Cuántos clientes tenemos?», «¿Cuántos hay en la zona 3?» y «¿Cuántos están activos?» sin explicar códigos. Incluí una columna prohibida, un intento de consultar otra empresa y el caso en que la respuesta correcta es pedir una aclaración. Separá los controles SQL del contexto del modelo.

Entregame una recomendación con evidencia de archivos y líneas, un diagrama breve, riesgos concretos y el mínimo trabajo para una prueba aislada. Distinguí observaciones, supuestos y pendientes. No edites el proyecto, abras tickets, despliegues servicios, uses credenciales reales ni conectes la base del proyecto hermano.
