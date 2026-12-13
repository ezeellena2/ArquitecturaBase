# Caching: proyecciones de WhatsApp

- Los lectores de persistencia comparten `whatsapp:settings:v1` y `whatsapp:assistant-agent:main:v1` durante 300 s. Guardan DTOs en el scope propio de `RedisCache`. Las lecturas dentro de una transacción y los controles de país y retención usan PostgreSQL.
- Cada PUT confirmado descarta dato y lease con `CancellationToken.None`. Ambas filas se crean con su primer PUT. Si Redis no responde, la lectura usa PostgreSQL, el guardado conserva su resultado confirmado y el dato anterior vence con su TTL.
- Consumo guarda sólo respuestas válidas de Meta. La clave `whatsapp:usage:<wabaId>:<HMAC del número>:<mes>:<zona>:<open|closed>:v1` distingue el mes en curso del cerrado. El TTL es de 10 minutos y 6 horas, respectivamente. El respaldo usa Meta y conserva una respuesta que ya llegó si falla su publicación en Redis. Si la espera vence con una lectura en curso, propia o de otro host, responde no disponible sin volver a llamar a Meta.
- El HMAC usa una subclave HKDF independiente de la clave de códigos. Las instantáneas contienen configuración y los datos de consumo agregables. La lectura de destinatarios de Probar y los secretos de Meta quedan en sus fuentes.
- `WhatsAppCacheTests` cubre el hit y el descarte entre dos instancias, el conflicto sin descarte, las fallas de Meta y el respaldo con Redis detenido. Los scripts que bloquean la publicación de una fábrica anterior a un descarte se prueban en `RedisCacheConcurrencyTests`.

Ver la [receta para nuevos usos](../../../../../docs/guides/agregar-cache.md) y las [reglas de WhatsApp](../../../../../docs/features/whatsapp.md).
