# Api.IntegrationTests/Modules/ExternalDatabases

Inventario, autorización, persistencia, prueba descartable de SQL Server y login contra un servidor TDS falso.

Usá ApiFactory para HTTP y PostgreSQL. El caso de permisos levanta un SQL Server 2022 con Testcontainers en cada corrida de integración, también en el CI, con un certificado fijo en `mssql.conf`. `FakeTdsServer` contesta el login con enrutamiento o con un socio de conmutación por error, sin Docker, y expone su certificado para fijarlo. `TestServerCertificates` crea los certificados de prueba. `ExternalDatabaseProbe` arma el conector real con un solo puerto de túnel.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
