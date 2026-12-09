# Caching de inteligencia artificial

Los adaptadores usan `RedisCache` con el prefijo de la instalación y una fábrica con scope propio. Las claves lógicas `ai:connection:meta:v1` y `ai:business-info:v1` tienen 300 s de TTL. Sólo sirven a las pantallas de configuración y se descartan después del commit con `CancellationToken.None`. El descarte quita dato y lease, así una fábrica anterior pierde el derecho de publicar. Con Redis caído se lee PostgreSQL sin seguimiento y el guardado confirmado conserva su resultado. Si Redis conserva una entrada cuando falla el descarte, se lee hasta su vencimiento.

`ai:models:saved:{provider}:{revision}:v1` conserva 15 minutos una lista exitosa. La política del caso de uso valida revisión, proveedor y posibilidad de descifrar la credencial vigente antes de leer esa clave. Un miss vuelve a comprobar la revisión y usa la credencial de esa revisión en un scope propio. Ante falla de Redis se consulta al proveedor en vivo o se devuelve el resultado obtenido al llenar. Una revisión nueva vuelve inaccesibles los catálogos anteriores y el TTL los elimina. La prueba y el catálogo con `Replace` van al proveedor por fuera del adaptador.

La proyección de conexión guarda sólo un booleano sobre la credencial. Los catálogos guardan el ID y nombre de cada modelo, y su clave identifica el proveedor y la revisión. Las credenciales en claro o protegidas, sus huellas y las candidatas quedan fuera de Redis. Los permisos, la ejecución, la retención y las fuentes de hechos del asistente conservan lecturas de PostgreSQL.

[Reglas funcionales](../../../../../docs/features/inteligencia-artificial.md) y [pruebas con dos hosts y Redis real](../../../../../tests/ArquitecturaBase.Api.IntegrationTests/Modules/ArtificialIntelligence/AiSettingsCacheTests.cs).
