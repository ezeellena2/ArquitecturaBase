# SQL MCP Server en laboratorio

- Solo datos ficticios. Usá SQL Server efímero, el catálogo local cerrado y un usuario con SELECT acotado. La configuración no admite destinos ni filtros del modelo.
- Probá primero con `./run.ps1 -SelfTest` sin red. Para DAB real usá `./run.ps1 -Fixture` por el [carril](../carril/README.md). Un proveedor externo siempre requiere una opción explícita.
- No persistir credenciales, prompts, filas, respuestas crudas ni cadenas de conexión. Conservar solo el resumen de calificación. No debilitar el cliente MCP de Inicio.
- [Especificación](../../docs/specs/2026-12-16-sql-mcp-server.md) y [plan](../../docs/plans/2026-10-21-casos-del-asistente.md#piloto-sql-mcp-server).
