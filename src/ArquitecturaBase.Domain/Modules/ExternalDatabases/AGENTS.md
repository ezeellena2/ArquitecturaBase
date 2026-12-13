# Domain/Modules/ExternalDatabases

Modelo, estados de prueba y permisos de Bases externas.

Las reglas de código, host y TLS son puras. Cambiar el destino, el certificado fijo o la credencial invalida la prueba previa, y una prueba exitosa vence a las 24 horas (`IsReadableAt`). Sólo `PinnedServerCertificate` tiene certificado, siempre; otro certificado es otro destino y pide la contraseña.

- [ADR 0041](../../../../docs/decisions/0041-bases-externas-de-solo-lectura-por-tunel.md).
