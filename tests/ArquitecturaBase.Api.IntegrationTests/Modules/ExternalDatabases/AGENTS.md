# Api.IntegrationTests/Modules/ExternalDatabases

Inventario, autorización, persistencia, diagnóstico y consultas de lectura en SQL Server descartable y login contra un servidor TDS falso.

`ExternalSqlGuardTests` cubre la validación de consultas con ScriptDom sin abrir conexiones. El recorrido por metadatos y filas con límites se comprueba en `ExternalDatabaseSqlServerTests` con el login de lectura y datos sintéticos, y también la lectura fija de un módulo: tipos, parámetros, tope, demora, tabla tomada y registros sin datos. `ExternalDataReaderIntegrationTests` la recorre desde la pantalla de la conexión hasta el puerto.

Usá ApiFactory para HTTP y PostgreSQL. El caso de permisos levanta un SQL Server 2022 con Testcontainers en cada corrida de integración, también en el CI, con un certificado fijo en `mssql.conf`. `FakeTdsServer` contesta el login sin Docker, lo enruta a otro puerto si se le pide y expone su certificado para fijarlo. `TestServerCertificates` crea los certificados de prueba. `ExternalDatabaseProbe` arma el conector real con un solo puerto de túnel.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
