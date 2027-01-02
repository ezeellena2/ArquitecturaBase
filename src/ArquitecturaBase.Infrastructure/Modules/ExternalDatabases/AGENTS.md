# Infrastructure/Modules/ExternalDatabases

Persistencia, política de destino, anillo propio y adaptador SqlClient.

El conector abre una sesión por operación, tanto para el diagnóstico fijo como para las consultas del asistente. Las lecturas de un módulo comparten una por pedido. Las opciones se validan al habilitar el módulo. La configuración EF permanece al apagarlo.

El diagnóstico recorre el servidor, cada base que el login abre y los servidores vinculados, y acepta sólo los permisos de `IsReadPermission`. De `tempdb` mira el nivel de base y lo otorgado a `public` (`TempdbChecks`), sin su catálogo: lista las tablas temporales de todas las sesiones, y leerlo espera a cualquiera creada dentro de una transacción (AB-371).

El asistente requiere una conexión activa con diagnóstico vigente. En cada turno, `SqlClientExternalQuerySession` busca y describe objetos mediante metadatos parametrizados. Antes de ejecutar, `ExternalSqlGuard` valida con ScriptDom un único SELECT sobre los objetos descriptos, con esquema y nombre exactos. No registres texto SQL, filas ni excepciones de SqlClient.

`SqlClientExternalDataSession` corre la consulta fija de un módulo: un solo SELECT (`ExternalSqlGuard.IsOneRead`), en una transacción que nunca se confirma y en un solo viaje al servidor, con todas sus filas o un error. Las consultas del mismo scope, una detrás de otra, comparten la conexión; se cierra al terminar el scope, si una falla o si cambió la revisión. El registro lleva el nombre de la consulta, las filas, la demora y el número de error de SQL Server.

`Caching/ExternalDataCache` guarda lo que leyó un módulo: clave `external-data:{conexión}:{revisión}:{nombre}:vN`, 5 minutos, hasta 256 KiB, comprimido y sellado con `ExternalDatabasesKeyRing` para esa clave. No guarda errores; «Actualizar» descarta y lee; otra revisión es otra clave, así que pausar no necesita descarte. Con Redis caído lee directo, una vez por pedido; si vence la espera de un llenado, responde «no disponible» sin volver a preguntar (`ExternalDataCacheTests`).

En `PinnedServerCertificate` el conector escribe el certificado guardado en un archivo temporal y lo pasa a `ServerCertificate`, con `TrustServerCertificate=false` y sin `HostNameInCertificate`: si el servidor presenta otro, SqlClient corta antes del login (`ServerCertificateMismatch`). Nunca `TrustServerCertificate=true`: saltea también el certificado fijo. SqlClient sigue el enrutamiento y el socio de conmutación por error que anuncie el servidor sin pasar por la política de destinos: no pidas `ApplicationIntent=ReadOnly` ni recuperación de sesión (`ConnectRetryCount=0`); lo demás lo contiene la red.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
