# Infrastructure/Modules/ExternalDatabases

Persistencia, política de destino, anillo propio y adaptador SqlClient.

El conector de prueba sólo ejecuta el diagnóstico fijo de permisos. El adaptador de [consultas del asistente](../../../../docs/decisions/0051-consultas-estructuradas-del-asistente.md) verifica las columnas contra los metadatos y parametriza cada valor. Ambos usan la misma política de destino y TLS. Las opciones se validan al habilitar el módulo. La configuración EF permanece al apagarlo.

El diagnóstico recorre el servidor, cada base que el login abre y los servidores vinculados, y acepta sólo los permisos de `IsReadPermission`.

En `PinnedServerCertificate` el conector escribe el certificado guardado en un archivo temporal y lo pasa a `ServerCertificate`, con `TrustServerCertificate=false` y sin `HostNameInCertificate`: si el servidor presenta otro, SqlClient corta antes del login (`ServerCertificateMismatch`). Nunca `TrustServerCertificate=true`: saltea también el certificado fijo. SqlClient sigue el enrutamiento y el socio de conmutación por error que anuncie el servidor sin pasar por la política de destinos: no pidas `ApplicationIntent=ReadOnly` ni recuperación de sesión (`ConnectRetryCount=0`); lo demás lo contiene la red.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
